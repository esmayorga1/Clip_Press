using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Win32;
using Microsoft.Win32;

namespace ClipPress.App.Views;

/// <summary>
/// Auto-hide floating top-edge dock inspired by Screenpresso.
/// Rests as a subtle top-center pull handle and slides open smoothly on hover.
/// </summary>
public partial class TopDockWindow : Window
{
    private const double CollapsedOffsetY = -46.0;
    private const double ExpandedOffsetY = 7.0;
    private const double CollapsedTriggerHeight = 12.0;
    private const double ExpandedPanelHeight = 56.0;
    private static readonly TimeSpan CollapseGraceDelay = TimeSpan.FromMilliseconds(260);

    private readonly DispatcherTimer _cursorPollTimer;
    private bool _isExpanded;
    private bool _isSuppressed;
    private DateTime? _cursorLeftAtUtc;
    private DateTime? _peekUntilUtc;

    public event EventHandler? CaptureClicked;
    public event EventHandler? ImportImagesRequested;
    public event EventHandler? HistoryClicked;
    public event EventHandler? ConfigureShortcutRequested;
    public event EventHandler? ConfigureStorageRequested;
    public event EventHandler? CheckUpdatesRequested;
    public event EventHandler? HideDockRequested;
    public event EventHandler? ExitRequested;

    public TopDockWindow()
    {
        InitializeComponent();

        _cursorPollTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(45)
        };
        _cursorPollTimer.Tick += OnCursorPollTick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public void SetShortcutTooltips(string captureShortcut, string historyShortcut)
    {
        CaptureButton.ToolTip = $"Capturar ventana o región ({captureShortcut})";
        HistoryButton.ToolTip = $"Abrir bandeja inferior de capturas ({historyShortcut})";
    }

    public void SetUpdateStatus(AppUpdateInfo? updateInfo)
    {
        if (updateInfo is not null && updateInfo.IsUpdateAvailable)
        {
            UpdateMenuItem.Header = $"Actualizar a v{updateInfo.LatestVersion}...";
            TopUpdateDot.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateMenuItem.Header = "Buscar actualizaciones...";
            TopUpdateDot.Visibility = Visibility.Collapsed;
        }
    }

    public void SuppressWhileCapturing(bool suppress)
    {
        _isSuppressed = suppress;
        if (suppress)
        {
            CollapseImmediate();
            Visibility = Visibility.Hidden;
        }
        else
        {
            Visibility = Visibility.Visible;
            RepositionToPrimaryTopCenter();
        }
    }

    public void SetDockEnabled(bool enabled)
    {
        if (enabled)
        {
            if (!IsVisible && !_isSuppressed)
            {
                Show();
                RepositionToPrimaryTopCenter();
            }

            _cursorPollTimer.Start();
        }
        else
        {
            _cursorPollTimer.Stop();
            CollapseImmediate();
            Hide();
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowStyleHelper.ApplyNonActivatingToolWindowStyle(this);
        RepositionToPrimaryTopCenter();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RepositionToPrimaryTopCenter();
        _cursorPollTimer.Start();
        PeekBriefly(TimeSpan.FromSeconds(2.8));
    }

    public void PeekBriefly(TimeSpan duration)
    {
        if (_isSuppressed || !IsVisible)
        {
            return;
        }

        _peekUntilUtc = DateTime.UtcNow + duration;
        AnimateDock(expand: true);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _cursorPollTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(RepositionToPrimaryTopCenter));
    }

    private void RepositionToPrimaryTopCenter()
    {
        double primaryWidth = SystemParameters.PrimaryScreenWidth;
        Left = TopDockBoundsCalculator.CalculateCenteredLeft(0, primaryWidth, Width);
        Top = 0;
    }

    private void OnCursorPollTick(object? sender, EventArgs e)
    {
        if (_isSuppressed || !IsVisible)
        {
            return;
        }

        if (!WindowStyleHelper.TryGetCursorPosition(out int physX, out int physY))
        {
            return;
        }

        Point cursorDip = ConvertPhysicalToDip(physX, physY);

        bool inZone = TopDockBoundsCalculator.IsCursorInActivationZone(
            cursorX: cursorDip.X,
            cursorY: cursorDip.Y,
            dockLeft: Left,
            dockTop: Top,
            dockWidth: Width,
            collapsedTriggerHeight: CollapsedTriggerHeight,
            expandedHeight: ExpandedPanelHeight,
            isExpanded: _isExpanded);

        bool contextMenuOpen = DockPanel.ContextMenu?.IsOpen == true;
        bool isPeeking = _peekUntilUtc.HasValue && DateTime.UtcNow < _peekUntilUtc.Value;

        if (inZone || contextMenuOpen || isPeeking)
        {
            _cursorLeftAtUtc = null;
            if (!_isExpanded)
            {
                AnimateDock(expand: true);
            }
        }
        else if (_isExpanded)
        {
            _peekUntilUtc = null;
            _cursorLeftAtUtc ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _cursorLeftAtUtc.Value >= CollapseGraceDelay)
            {
                _cursorLeftAtUtc = null;
                AnimateDock(expand: false);
            }
        }
    }

    private Point ConvertPhysicalToDip(int physicalX, int physicalY)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            return source.CompositionTarget.TransformFromDevice.Transform(new Point(physicalX, physicalY));
        }

        return new Point(physicalX, physicalY);
    }

    private void AnimateDock(bool expand)
    {
        _isExpanded = expand;

        var slideAnimation = new DoubleAnimation
        {
            To = expand ? ExpandedOffsetY : CollapsedOffsetY,
            Duration = TimeSpan.FromMilliseconds(expand ? 200 : 190),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        var pillOpacityAnimation = new DoubleAnimation
        {
            To = expand ? 1.0 : 0.0,
            Duration = TimeSpan.FromMilliseconds(expand ? 150 : 130),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        var notchOpacityAnimation = new DoubleAnimation
        {
            To = expand ? 0.0 : 0.9,
            Duration = TimeSpan.FromMilliseconds(expand ? 110 : 180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        DockTranslate.BeginAnimation(TranslateTransform.YProperty, slideAnimation);
        DockPanel.BeginAnimation(OpacityProperty, pillOpacityAnimation);
        RestingNotch.BeginAnimation(OpacityProperty, notchOpacityAnimation);
    }

    private void CollapseImmediate()
    {
        _isExpanded = false;
        _cursorLeftAtUtc = null;
        DockTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        DockPanel.BeginAnimation(OpacityProperty, null);
        RestingNotch.BeginAnimation(OpacityProperty, null);
        DockTranslate.Y = CollapsedOffsetY;
        DockPanel.Opacity = 0.0;
        RestingNotch.Opacity = 0.9;
    }

    private void OnCaptureButtonClick(object sender, RoutedEventArgs e)
    {
        CollapseImmediate();
        CaptureClicked?.Invoke(this, EventArgs.Empty);
    }

    private void OnHistoryButtonClick(object sender, RoutedEventArgs e)
    {
        HistoryClicked?.Invoke(this, EventArgs.Empty);
    }

    private void OnCaptureMenuClick(object sender, RoutedEventArgs e)
    {
        CollapseImmediate();
        CaptureClicked?.Invoke(this, EventArgs.Empty);
    }

    private void OnHistoryMenuClick(object sender, RoutedEventArgs e)
    {
        HistoryClicked?.Invoke(this, EventArgs.Empty);
    }

    private void OnImportImagesMenuClick(object sender, RoutedEventArgs e)
    {
        ImportImagesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnConfigureShortcutMenuClick(object sender, RoutedEventArgs e)
    {
        ConfigureShortcutRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnConfigureStorageMenuClick(object sender, RoutedEventArgs e)
    {
        ConfigureStorageRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCheckUpdatesMenuClick(object sender, RoutedEventArgs e)
    {
        CheckUpdatesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnHideDockMenuClick(object sender, RoutedEventArgs e)
    {
        HideDockRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnExitMenuClick(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}
