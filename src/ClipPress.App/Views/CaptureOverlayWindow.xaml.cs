using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Capture;
using ClipPress.Infrastructure.Win32;

namespace ClipPress.App.Views;

/// <summary>
/// Full virtual-desktop frozen overlay providing Screenpresso-style intelligent window detection
/// (single-click capture) and seamless transition into free-region drag selection.
/// </summary>
public partial class CaptureOverlayWindow : Window
{
    private const double DragThresholdDip = 5.0;

    private readonly FrozenScreenSnapshot _snapshot;
    private readonly IReadOnlyList<DetectedWindowInfo> _windowSnapshot;

    private bool _isPointerDown;
    private bool _isDraggingRegion;
    private Point _dragStartDip;
    private int _dragStartPhysX;
    private int _dragStartPhysY;

    private DetectedWindowInfo? _hoveredTarget;
    private PixelRect _activePhysSelection = PixelRect.Empty;

    public PixelRect SelectedRegion { get; private set; } = PixelRect.Empty;
    public string SelectedWindowTitle { get; private set; } = string.Empty;

    public CaptureOverlayWindow(
        FrozenScreenSnapshot snapshot,
        IReadOnlyList<DetectedWindowInfo> windowSnapshot)
    {
        InitializeComponent();

        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _windowSnapshot = windowSnapshot ?? throw new ArgumentNullException(nameof(windowSnapshot));

        FrozenScreenImage.Source = _snapshot.CreateWpfBitmapSource();

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        KeyDown += OnOverlayKeyDown;
        KeyUp += OnOverlayKeyUp;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        if (helper.Handle != IntPtr.Zero)
        {
            var vb = _snapshot.VirtualBounds;
            NativeMethods.SetWindowPos(
                helper.Handle,
                NativeMethods.HWND_TOPMOST,
                vb.X,
                vb.Y,
                vb.Width,
                vb.Height,
                NativeMethods.SWP_SHOWWINDOW);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Activate();
        Focus();
        UpdateDimScrim(Rect.Empty);

        // Immediately highlight whatever window is currently under the cursor.
        if (WindowStyleHelper.TryGetCursorPosition(out int physX, out int physY))
        {
            Point dipPt = PhysicalToCanvasDip(physX, physY);
            UpdateCrosshair(dipPt);
            UpdateHoveredWindowTarget(physX, physY);
        }
    }

    private void OnOverlayKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelCapture();
            e.Handled = true;
            return;
        }

        if ((e.Key == Key.LeftAlt || e.Key == Key.RightAlt || e.Key == Key.System) && !_isDraggingRegion)
        {
            RefreshCurrentHoverTarget();
        }
    }

    private void OnOverlayKeyUp(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.LeftAlt || e.Key == Key.RightAlt || e.Key == Key.System) && !_isDraggingRegion)
        {
            RefreshCurrentHoverTarget();
        }
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        Point currentDip = e.GetPosition(OverlayCanvas);
        UpdateCrosshair(currentDip);
        CanvasDipToPhysical(currentDip, out int physX, out int physY);

        if (_isPointerDown)
        {
            double dx = currentDip.X - _dragStartDip.X;
            double dy = currentDip.Y - _dragStartDip.Y;
            if (!_isDraggingRegion && (Math.Abs(dx) >= DragThresholdDip || Math.Abs(dy) >= DragThresholdDip))
            {
                _isDraggingRegion = true;
            }

            if (_isDraggingRegion)
            {
                var region = PixelRect.FromPoints(_dragStartPhysX, _dragStartPhysY, physX, physY)
                    .Intersect(_snapshot.VirtualBounds);
                _activePhysSelection = region;
                ApplyHighlightVisual(region, "Región libre");
                return;
            }
        }

        UpdateHoveredWindowTarget(physX, physY);
    }

    private void OnCanvasMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isPointerDown = true;
        _isDraggingRegion = false;
        _dragStartDip = e.GetPosition(OverlayCanvas);
        CanvasDipToPhysical(_dragStartDip, out _dragStartPhysX, out _dragStartPhysY);
        OverlayCanvas.CaptureMouse();
    }

    private void OnCanvasMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerDown)
        {
            return;
        }

        _isPointerDown = false;
        if (OverlayCanvas.IsMouseCaptured)
        {
            OverlayCanvas.ReleaseMouseCapture();
        }

        if (_isDraggingRegion)
        {
            Point endDip = e.GetPosition(OverlayCanvas);
            CanvasDipToPhysical(endDip, out int endPhysX, out int endPhysY);
            var region = PixelRect.FromPoints(_dragStartPhysX, _dragStartPhysY, endPhysX, endPhysY)
                .Intersect(_snapshot.VirtualBounds);

            if (region.Width >= 4 && region.Height >= 4)
            {
                CommitCapture(region, "Región libre");
                return;
            }

            // Tiny accidental drag: cancel drag and return to hover detection
            _isDraggingRegion = false;
            UpdateHoveredWindowTarget(endPhysX, endPhysY);
            return;
        }

        // Single click: capture the detected window or sub-panel under cursor!
        if (_hoveredTarget is not null && !_hoveredTarget.Bounds.IsEmpty)
        {
            CommitCapture(_hoveredTarget.Bounds, _hoveredTarget.Title);
        }
        else if (!_activePhysSelection.IsEmpty)
        {
            CommitCapture(_activePhysSelection, "Captura");
        }
    }

    private void OnCanvasMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        CancelCapture();
    }

    private void RefreshCurrentHoverTarget()
    {
        if (WindowStyleHelper.TryGetCursorPosition(out int physX, out int physY))
        {
            UpdateHoveredWindowTarget(physX, physY);
        }
    }

    private void UpdateHoveredWindowTarget(int physX, int physY)
    {
        bool preferChild = (Keyboard.Modifiers & ModifierKeys.Alt) == 0;
        var target = WindowTargetResolver.FindBestTarget(_windowSnapshot, physX, physY, preferChild);
        _hoveredTarget = target;

        if (target is not null && !target.Bounds.IsEmpty)
        {
            _activePhysSelection = target.Bounds;
            ApplyHighlightVisual(target.Bounds, target.Title);
        }
        else
        {
            _activePhysSelection = PixelRect.Empty;
            HighlightBorder.Visibility = Visibility.Collapsed;
            InfoBadge.Visibility = Visibility.Collapsed;
            UpdateDimScrim(Rect.Empty);
        }
    }

    private void ApplyHighlightVisual(PixelRect physRect, string title)
    {
        if (physRect.IsEmpty || OverlayCanvas.ActualWidth <= 0 || OverlayCanvas.ActualHeight <= 0)
        {
            HighlightBorder.Visibility = Visibility.Collapsed;
            InfoBadge.Visibility = Visibility.Collapsed;
            UpdateDimScrim(Rect.Empty);
            return;
        }

        Rect dipRect = PhysicalRectToCanvasDip(physRect);

        Canvas.SetLeft(HighlightBorder, dipRect.Left);
        Canvas.SetTop(HighlightBorder, dipRect.Top);
        HighlightBorder.Width = Math.Max(1, dipRect.Width);
        HighlightBorder.Height = Math.Max(1, dipRect.Height);
        HighlightBorder.Visibility = Visibility.Visible;

        UpdateDimScrim(dipRect);

        BadgeTitleText.Text = string.IsNullOrWhiteSpace(title) ? "Ventana" : title;
        BadgeSizeText.Text = $"{physRect.Width} × {physRect.Height} px";
        InfoBadge.Visibility = Visibility.Visible;
        InfoBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        double badgeW = InfoBadge.DesiredSize.Width;
        double badgeH = InfoBadge.DesiredSize.Height;

        double badgeX = Math.Clamp(dipRect.Left + 8, 8, Math.Max(8, OverlayCanvas.ActualWidth - badgeW - 8));
        double badgeY = dipRect.Top - badgeH - 8;
        if (badgeY < 8)
        {
            badgeY = Math.Min(dipRect.Top + 10, Math.Max(8, OverlayCanvas.ActualHeight - badgeH - 8));
        }

        Canvas.SetLeft(InfoBadge, badgeX);
        Canvas.SetTop(InfoBadge, badgeY);
    }

    private void UpdateCrosshair(Point dipPt)
    {
        if (OverlayCanvas.ActualWidth <= 0 || OverlayCanvas.ActualHeight <= 0)
        {
            return;
        }

        HorizontalGuide.X1 = 0;
        HorizontalGuide.X2 = OverlayCanvas.ActualWidth;
        HorizontalGuide.Y1 = dipPt.Y;
        HorizontalGuide.Y2 = dipPt.Y;
        HorizontalGuide.Visibility = Visibility.Visible;

        VerticalGuide.X1 = dipPt.X;
        VerticalGuide.X2 = dipPt.X;
        VerticalGuide.Y1 = 0;
        VerticalGuide.Y2 = OverlayCanvas.ActualHeight;
        VerticalGuide.Visibility = Visibility.Visible;
    }

    private void UpdateDimScrim(Rect cutoutDip)
    {
        double w = OverlayCanvas.ActualWidth;
        double h = OverlayCanvas.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var fullGeometry = new RectangleGeometry(new Rect(0, 0, w, h));
        if (cutoutDip.IsEmpty || cutoutDip.Width <= 0 || cutoutDip.Height <= 0)
        {
            DimScrimPath.Data = fullGeometry;
            return;
        }

        var cutoutGeometry = new RectangleGeometry(cutoutDip);
        DimScrimPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, fullGeometry, cutoutGeometry);
    }

    private void CanvasDipToPhysical(Point dipPt, out int physX, out int physY)
    {
        var vb = _snapshot.VirtualBounds;
        double cw = Math.Max(1.0, OverlayCanvas.ActualWidth);
        double ch = Math.Max(1.0, OverlayCanvas.ActualHeight);

        physX = vb.X + (int)Math.Round(dipPt.X * (vb.Width / cw));
        physY = vb.Y + (int)Math.Round(dipPt.Y * (vb.Height / ch));
    }

    private Point PhysicalToCanvasDip(int physX, int physY)
    {
        var vb = _snapshot.VirtualBounds;
        double cw = Math.Max(1.0, OverlayCanvas.ActualWidth);
        double ch = Math.Max(1.0, OverlayCanvas.ActualHeight);

        double x = (physX - vb.X) * (cw / Math.Max(1, vb.Width));
        double y = (physY - vb.Y) * (ch / Math.Max(1, vb.Height));
        return new Point(x, y);
    }

    private Rect PhysicalRectToCanvasDip(PixelRect physRect)
    {
        var vb = _snapshot.VirtualBounds;
        double cw = Math.Max(1.0, OverlayCanvas.ActualWidth);
        double ch = Math.Max(1.0, OverlayCanvas.ActualHeight);

        double scaleX = cw / Math.Max(1, vb.Width);
        double scaleY = ch / Math.Max(1, vb.Height);

        return new Rect(
            (physRect.X - vb.X) * scaleX,
            (physRect.Y - vb.Y) * scaleY,
            physRect.Width * scaleX,
            physRect.Height * scaleY);
    }

    private void CommitCapture(PixelRect region, string title)
    {
        SelectedRegion = region;
        SelectedWindowTitle = title;
        DialogResult = true;
        Close();
    }

    private void CancelCapture()
    {
        SelectedRegion = PixelRect.Empty;
        SelectedWindowTitle = string.Empty;
        DialogResult = false;
        Close();
    }
}
