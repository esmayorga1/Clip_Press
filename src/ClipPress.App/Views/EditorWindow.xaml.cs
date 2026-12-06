using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.App.Views;

/// <summary>
/// Non-destructive vector annotation editor supporting Arrows, Colored Rectangles,
/// Editable Text, and Sequential Step Numbers (1, 2, 3...) — fully re-editable after saving.
/// </summary>
public partial class EditorWindow : Window
{
    private enum EditorTool
    {
        Select,
        Arrow,
        Rectangle,
        Text,
        StepNumber
    }

    private enum DragMode
    {
        None,
        DrawingNew,
        MovingSelection,
        ArrowStartHandle,
        ArrowEndHandle,
        RectTopLeft,
        RectTopRight,
        RectBottomLeft,
        RectBottomRight
    }

    private enum SizePreset
    {
        Small,
        Medium,
        Large
    }

    private static readonly (string Name, string Hex)[] PaletteColors =
    {
        ("Rojo", "#FFE53935"),
        ("Azul", "#FF1E88E5"),
        ("Verde", "#FF43A047"),
        ("Amarillo", "#FFFBC02D"),
        ("Naranja", "#FFFB8C00"),
        ("Morado", "#FF8E24AA"),
        ("Blanco", "#FFFFFFFF"),
        ("Negro", "#FF212121")
    };

    private const double HandleRadius = 6.5;

    private CaptureItem _capture;
    private readonly ICaptureRepository _repository;
    private readonly IAnnotationRenderer _renderer;
    private readonly Action<CaptureItem>? _copyToClipboardAction;

    private AnnotationDocument _document = new();
    private readonly UndoRedoStack<AnnotationDocument> _undoRedo = new(60);

    private EditorTool _activeTool = EditorTool.Select;
    private SizePreset _activeSize = SizePreset.Medium;
    private string _activeColorHex = "#FFE53935";

    private Guid? _selectedId;
    private DragMode _dragMode = DragMode.None;
    private Point _dragStartPoint;
    private Point _lastDragPoint;
    private AnnotationItem? _draftItem;
    private AnnotationDocument? _preDragUndoSnapshot;
    private bool _dragMutated;

    private TextAnnotation? _editingTextAnnotation;
    private bool _isNewInlineText;
    private bool _committingInlineText;
    private DateTime _inlineEditOpenedAtUtc;

    private bool IsInlineTextOpen => InlineTextContainer.Visibility == Visibility.Visible;

    private bool _hasUnsavedChanges;
    private double _zoom = 1.0;
    private bool _isFitMode;
    private bool _updatingZoomSlider;
    private bool _isSpacePanMode;
    private bool _isPanning;
    private Point _panStartPoint;
    private double _panStartHOffset;
    private double _panStartVOffset;
    private int _imageWidth;
    private int _imageHeight;

    private readonly Dictionary<string, Border> _swatchBorders = new(StringComparer.OrdinalIgnoreCase);

    public event EventHandler<CaptureItem>? CaptureSaved;

    public EditorWindow(
        CaptureItem capture,
        ICaptureRepository repository,
        IAnnotationRenderer renderer,
        Action<CaptureItem>? copyToClipboardAction = null)
    {
        InitializeComponent();

        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _copyToClipboardAction = copyToClipboardAction;

        BuildColorSwatches();
        Loaded += OnLoadedAsync;
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            LoadBaseImageIntoMemory(_capture.OriginalImagePath);
            _document = await _repository.LoadAnnotationsAsync(_capture.Id);
            if (_document.CanvasWidth <= 0) _document.CanvasWidth = _imageWidth;
            if (_document.CanvasHeight <= 0) _document.CanvasHeight = _imageHeight;

            Title = string.IsNullOrWhiteSpace(_capture.SourceWindowTitle)
                ? $"ClipPress — Editor ({_capture.ExportFileName})"
                : $"ClipPress — {_capture.SourceWindowTitle}";

            StatusDimensionsText.Text = $"{_imageWidth} × {_imageHeight} px";
            _hasUnsavedChanges = false;
            _undoRedo.Clear();

            RedrawAll();
            UpdateToolbarState();

            if (_imageWidth > 960 || _imageHeight > 580)
            {
                WindowState = WindowState.Maximized;
            }

            _ = Dispatcher.BeginInvoke(new Action(InitializeOptimalZoom), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"No se pudo abrir la captura para edición:\n{ex.Message}",
                "ClipPress — Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
    }

    private void LoadBaseImageIntoMemory(string imagePath)
    {
        byte[] bytes = File.ReadAllBytes(imagePath);
        using var ms = new MemoryStream(bytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = ms;
        bitmap.EndInit();
        bitmap.Freeze();

        _imageWidth = bitmap.PixelWidth;
        _imageHeight = bitmap.PixelHeight;

        BaseCaptureImage.Source = bitmap;
        BaseCaptureImage.Width = _imageWidth;
        BaseCaptureImage.Height = _imageHeight;

        CanvasStage.Width = _imageWidth;
        CanvasStage.Height = _imageHeight;
        AnnotationCanvas.Width = _imageWidth;
        AnnotationCanvas.Height = _imageHeight;
        SelectionOverlayCanvas.Width = _imageWidth;
        SelectionOverlayCanvas.Height = _imageHeight;
        InlineEditorCanvas.Width = _imageWidth;
        InlineEditorCanvas.Height = _imageHeight;
    }

    private void BuildColorSwatches()
    {
        ColorPalettePanel.Children.Clear();
        _swatchBorders.Clear();

        foreach (var (name, hex) in PaletteColors)
        {
            var outer = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Margin = new Thickness(0, 0, 5, 0),
                Padding = new Thickness(2),
                Cursor = Cursors.Hand,
                ToolTip = name,
                Tag = hex,
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Background = ToWpfBrush(hex),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                    BorderThickness = new Thickness(1)
                }
            };

            outer.MouseLeftButtonDown += (_, e) =>
            {
                SelectColor(hex);
                e.Handled = true;
            };

            _swatchBorders[hex] = outer;
            ColorPalettePanel.Children.Add(outer);
        }

        HighlightActiveColorSwatch();
    }

    private void SelectColor(string hex)
    {
        _activeColorHex = hex;
        HighlightActiveColorSwatch();

        if (IsInlineTextOpen)
        {
            InlineTextBox.Foreground = ToWpfBrush(hex);
            InlineTextBox.Background = ToWpfBrush(IsDarkColor(hex) ? "#E0FFFFFF" : "#CC171A21");
            if (_editingTextAnnotation is not null)
            {
                _editingTextAnnotation.StrokeColorHex = hex;
                _editingTextAnnotation.BackgroundColorHex = IsDarkColor(hex) ? "#E0FFFFFF" : "#CC171A21";
            }

            return;
        }

        var selected = GetSelectedItem();
        if (selected is not null)
        {
            PushUndoSnapshot();
            ApplyColorToItem(selected, hex);
            MarkDirty();
            RedrawAll();
        }
    }

    private void ApplyColorToItem(AnnotationItem item, string hex)
    {
        switch (item)
        {
            case StepNumberAnnotation step:
                step.FillColorHex = hex;
                step.TextColorHex = IsLightColor(hex) ? "#FF171A21" : "#FFFFFFFF";
                break;

            case TextAnnotation text:
                text.StrokeColorHex = hex;
                text.BackgroundColorHex = IsDarkColor(hex) ? "#E0FFFFFF" : "#CC171A21";
                break;

            default:
                item.StrokeColorHex = hex;
                break;
        }
    }

    private void HighlightActiveColorSwatch()
    {
        foreach (var pair in _swatchBorders)
        {
            bool active = string.Equals(pair.Key, _activeColorHex, StringComparison.OrdinalIgnoreCase);
            pair.Value.BorderBrush = active ? Brushes.White : Brushes.Transparent;
        }
    }

    private void OnToolSelected(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag)
        {
            return;
        }

        CommitInlineTextIfOpen();

        _activeTool = tag switch
        {
            "Arrow" => EditorTool.Arrow,
            "Rectangle" => EditorTool.Rectangle,
            "Text" => EditorTool.Text,
            "StepNumber" => EditorTool.StepNumber,
            _ => EditorTool.Select
        };

        AnnotationCanvas.Cursor = _activeTool switch
        {
            EditorTool.Select => Cursors.Arrow,
            EditorTool.Text => Cursors.IBeam,
            _ => Cursors.Cross
        };
    }

    private void SetActiveToolProgrammatically(EditorTool tool)
    {
        CommitInlineTextIfOpen();
        _activeTool = tool;
        SelectToolButton.IsChecked = tool == EditorTool.Select;
        ArrowToolButton.IsChecked = tool == EditorTool.Arrow;
        RectangleToolButton.IsChecked = tool == EditorTool.Rectangle;
        TextToolButton.IsChecked = tool == EditorTool.Text;
        StepToolButton.IsChecked = tool == EditorTool.StepNumber;

        AnnotationCanvas.Cursor = tool switch
        {
            EditorTool.Select => Cursors.Arrow,
            EditorTool.Text => Cursors.IBeam,
            _ => Cursors.Cross
        };
    }

    private void OnSizeSelected(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag)
        {
            return;
        }

        _activeSize = tag switch
        {
            "Small" => SizePreset.Small,
            "Large" => SizePreset.Large,
            _ => SizePreset.Medium
        };

        if (IsInlineTextOpen)
        {
            InlineTextBox.FontSize = GetTextFontSize();
            if (_editingTextAnnotation is not null)
            {
                _editingTextAnnotation.FontSize = GetTextFontSize();
            }

            return;
        }

        var selected = GetSelectedItem();
        if (selected is not null)
        {
            PushUndoSnapshot();
            switch (selected)
            {
                case ArrowAnnotation arrow:
                    arrow.StrokeThickness = GetStrokeThickness();
                    break;
                case RectangleAnnotation rect:
                    rect.StrokeThickness = GetStrokeThickness();
                    break;
                case TextAnnotation text:
                    text.FontSize = GetTextFontSize();
                    break;
                case StepNumberAnnotation step:
                    step.Radius = GetStepRadius();
                    break;
            }

            MarkDirty();
            RedrawAll();
        }
    }

    private double GetStrokeThickness() => _activeSize switch
    {
        SizePreset.Small => 2.5,
        SizePreset.Large => 6.0,
        _ => 4.0
    };

    private double GetTextFontSize() => _activeSize switch
    {
        SizePreset.Small => 15.0,
        SizePreset.Large => 28.0,
        _ => 20.0
    };

    private double GetStepRadius() => _activeSize switch
    {
        SizePreset.Small => 14.0,
        SizePreset.Large => 23.0,
        _ => 18.0
    };

    private void OnCanvasMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInlineTextOpen)
        {
            CommitInlineTextIfOpen();
            e.Handled = true;
            return;
        }

        Point pt = ClampToCanvas(e.GetPosition(AnnotationCanvas));

        if (_activeTool == EditorTool.Select)
        {
            HandleSelectMouseDown(pt, e.ClickCount, e);
            return;
        }

        if (_activeTool == EditorTool.StepNumber)
        {
            PushUndoSnapshot();
            var step = StepNumberManager.CreateNext(
                _document,
                pt.X,
                pt.Y,
                fillColorHex: _activeColorHex,
                textColorHex: IsLightColor(_activeColorHex) ? "#FF171A21" : "#FFFFFFFF",
                radius: GetStepRadius());

            _selectedId = step.Id;
            MarkDirty();
            RedrawAll();
            UpdateToolbarState();
            e.Handled = true;
            return;
        }

        if (_activeTool == EditorTool.Text)
        {
            e.Handled = true;
            BeginInlineTextEdit(existing: null, position: pt);
            return;
        }

        if (_activeTool == EditorTool.Arrow)
        {
            _dragMode = DragMode.DrawingNew;
            _dragStartPoint = pt;
            _lastDragPoint = pt;
            _draftItem = new ArrowAnnotation
            {
                StartX = pt.X,
                StartY = pt.Y,
                EndX = pt.X,
                EndY = pt.Y,
                StrokeColorHex = _activeColorHex,
                StrokeThickness = GetStrokeThickness(),
                ZIndex = _document.NextZIndex()
            };
            _selectedId = null;
            AnnotationCanvas.CaptureMouse();
            RedrawAll();
            return;
        }

        if (_activeTool == EditorTool.Rectangle)
        {
            _dragMode = DragMode.DrawingNew;
            _dragStartPoint = pt;
            _lastDragPoint = pt;
            _draftItem = new RectangleAnnotation
            {
                X = pt.X,
                Y = pt.Y,
                Width = 1,
                Height = 1,
                StrokeColorHex = _activeColorHex,
                StrokeThickness = GetStrokeThickness(),
                FillColorHex = "#00000000",
                CornerRadius = 3.0,
                ZIndex = _document.NextZIndex()
            };
            _selectedId = null;
            AnnotationCanvas.CaptureMouse();
            RedrawAll();
        }
    }

    private void HandleSelectMouseDown(Point pt, int clickCount, MouseButtonEventArgs e)
    {
        // 1. Check resize / endpoint handles of currently selected item first.
        var currentSelected = GetSelectedItem();
        if (currentSelected is not null)
        {
            DragMode handleHit = HitTestHandles(currentSelected, pt);
            if (handleHit != DragMode.None)
            {
                _dragMode = handleHit;
                _dragStartPoint = pt;
                _lastDragPoint = pt;
                _preDragUndoSnapshot = _document.Clone();
                _dragMutated = false;
                AnnotationCanvas.CaptureMouse();
                return;
            }
        }

        // 2. Hit-test annotations from topmost ZIndex downward.
        var hit = AnnotationGeometryHelper.HitTestTopmost(_document, pt.X, pt.Y, tolerance: 10.0 / Math.Max(0.4, _zoom));
        if (hit is null)
        {
            _selectedId = null;
            RedrawSelectionOverlay();
            UpdateToolbarState();
            return;
        }

        _selectedId = hit.Id;

        // Double-click on Text re-opens inline editing directly on canvas!
        if (clickCount >= 2 && hit is TextAnnotation textAnn)
        {
            e.Handled = true;
            BeginInlineTextEdit(textAnn, new Point(textAnn.X, textAnn.Y));
            return;
        }

        _dragMode = DragMode.MovingSelection;
        _dragStartPoint = pt;
        _lastDragPoint = pt;
        _preDragUndoSnapshot = _document.Clone();
        _dragMutated = false;
        AnnotationCanvas.CaptureMouse();

        RedrawSelectionOverlay();
        UpdateToolbarState();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            return;
        }

        Point pt = ClampToCanvas(e.GetPosition(AnnotationCanvas));

        if (_dragMode == DragMode.DrawingNew && _draftItem is not null)
        {
            if (_draftItem is ArrowAnnotation arrow)
            {
                arrow.EndX = pt.X;
                arrow.EndY = pt.Y;
            }
            else if (_draftItem is RectangleAnnotation rect)
            {
                rect.X = Math.Min(_dragStartPoint.X, pt.X);
                rect.Y = Math.Min(_dragStartPoint.Y, pt.Y);
                rect.Width = Math.Abs(pt.X - _dragStartPoint.X);
                rect.Height = Math.Abs(pt.Y - _dragStartPoint.Y);
            }

            RedrawAll();
            return;
        }

        var selected = GetSelectedItem();
        if (selected is null)
        {
            return;
        }

        double dx = pt.X - _lastDragPoint.X;
        double dy = pt.Y - _lastDragPoint.Y;
        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01)
        {
            return;
        }

        _dragMutated = true;

        switch (_dragMode)
        {
            case DragMode.MovingSelection:
                selected.Offset(dx, dy);
                break;

            case DragMode.ArrowStartHandle when selected is ArrowAnnotation arrow:
                arrow.StartX = pt.X;
                arrow.StartY = pt.Y;
                break;

            case DragMode.ArrowEndHandle when selected is ArrowAnnotation arrow:
                arrow.EndX = pt.X;
                arrow.EndY = pt.Y;
                break;

            case DragMode.RectTopLeft when selected is RectangleAnnotation rect:
                ResizeRectCorner(rect, pt.X, pt.Y, adjustLeft: true, adjustTop: true);
                break;

            case DragMode.RectTopRight when selected is RectangleAnnotation rect:
                ResizeRectCorner(rect, pt.X, pt.Y, adjustLeft: false, adjustTop: true);
                break;

            case DragMode.RectBottomLeft when selected is RectangleAnnotation rect:
                ResizeRectCorner(rect, pt.X, pt.Y, adjustLeft: true, adjustTop: false);
                break;

            case DragMode.RectBottomRight when selected is RectangleAnnotation rect:
                ResizeRectCorner(rect, pt.X, pt.Y, adjustLeft: false, adjustTop: false);
                break;
        }

        _lastDragPoint = pt;
        RedrawAll();
    }

    private void OnCanvasMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            return;
        }

        if (AnnotationCanvas.IsMouseCaptured)
        {
            AnnotationCanvas.ReleaseMouseCapture();
        }

        if (_dragMode == DragMode.DrawingNew && _draftItem is not null)
        {
            bool valid = _draftItem switch
            {
                ArrowAnnotation a => AnnotationGeometryHelper.Distance(a.StartX, a.StartY, a.EndX, a.EndY) >= 8.0,
                RectangleAnnotation r => r.Width >= 6.0 && r.Height >= 6.0,
                _ => false
            };

            if (valid)
            {
                PushUndoSnapshot();
                _document.Items.Add(_draftItem);
                _selectedId = _draftItem.Id;
                MarkDirty();
            }

            _draftItem = null;
        }
        else if (_dragMutated && _preDragUndoSnapshot is not null)
        {
            _undoRedo.PushUndoState(_preDragUndoSnapshot);
            MarkDirty();
        }

        _dragMode = DragMode.None;
        _preDragUndoSnapshot = null;
        _dragMutated = false;

        RedrawAll();
        UpdateToolbarState();
    }

    private static void ResizeRectCorner(RectangleAnnotation rect, double newX, double newY, bool adjustLeft, bool adjustTop)
    {
        const double minSize = 10.0;
        double left = rect.X;
        double top = rect.Y;
        double right = rect.X + rect.Width;
        double bottom = rect.Y + rect.Height;

        if (adjustLeft)
        {
            left = Math.Min(newX, right - minSize);
        }
        else
        {
            right = Math.Max(newX, left + minSize);
        }

        if (adjustTop)
        {
            top = Math.Min(newY, bottom - minSize);
        }
        else
        {
            bottom = Math.Max(newY, top + minSize);
        }

        rect.X = left;
        rect.Y = top;
        rect.Width = right - left;
        rect.Height = bottom - top;
    }

    private void BeginInlineTextEdit(TextAnnotation? existing, Point position)
    {
        _editingTextAnnotation = existing;
        _isNewInlineText = existing is null;
        _inlineEditOpenedAtUtc = DateTime.UtcNow;

        double targetX;
        double targetY;

        if (existing is not null)
        {
            InlineTextBox.Text = existing.Text;
            InlineTextBox.FontSize = existing.FontSize;
            InlineTextBox.Foreground = ToWpfBrush(existing.StrokeColorHex);
            InlineTextBox.Background = ToWpfBrush(existing.BackgroundColorHex, "#CC171A21");
            targetX = existing.X;
            targetY = existing.Y;
        }
        else
        {
            InlineTextBox.Text = string.Empty;
            InlineTextBox.FontSize = GetTextFontSize();
            InlineTextBox.Foreground = ToWpfBrush(_activeColorHex);
            InlineTextBox.Background = ToWpfBrush(IsDarkColor(_activeColorHex) ? "#E0FFFFFF" : "#CC171A21");
            targetX = Math.Clamp(position.X, 4, Math.Max(4, _imageWidth - 180));
            targetY = Math.Clamp(position.Y, 4, Math.Max(4, _imageHeight - 44));
        }

        Canvas.SetLeft(InlineTextContainer, targetX);
        Canvas.SetTop(InlineTextContainer, targetY);
        InlineTextContainer.Visibility = Visibility.Visible;
        RedrawAll();

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsInlineTextOpen)
            {
                InlineTextBox.Focus();
                Keyboard.Focus(InlineTextBox);
                InlineTextBox.SelectAll();
            }
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnInlineTextBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (e.Key == Key.Escape)
        {
            CancelInlineTextEdit();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.S)
        {
            CommitInlineTextIfOpen();
            _ = SaveNonDestructiveAsync(copyAfterSave: false);
            e.Handled = true;
            return;
        }

        if (ctrl && shift && e.Key == Key.C)
        {
            CommitInlineTextIfOpen();
            _ = SaveNonDestructiveAsync(copyAfterSave: true);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && !shift)
        {
            CommitInlineTextIfOpen();
            e.Handled = true;
        }
    }

    private void OnInlineTextConfirmClick(object sender, RoutedEventArgs e)
    {
        CommitInlineTextIfOpen();
    }

    private void OnInlineTextCancelClick(object sender, RoutedEventArgs e)
    {
        CancelInlineTextEdit();
    }

    private void OnInlineTextBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Ignore stray focus bounces right when opening the inline editor from a canvas click.
        if ((DateTime.UtcNow - _inlineEditOpenedAtUtc).TotalMilliseconds < 180)
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsInlineTextOpen)
                {
                    InlineTextBox.Focus();
                    Keyboard.Focus(InlineTextBox);
                }
            }), System.Windows.Threading.DispatcherPriority.Input);
            return;
        }

        CommitInlineTextIfOpen();
    }

    private void CommitInlineTextIfOpen()
    {
        if (_committingInlineText || !IsInlineTextOpen)
        {
            return;
        }

        _committingInlineText = true;
        try
        {
            string value = (InlineTextBox.Text ?? string.Empty).Trim();
            double x = Canvas.GetLeft(InlineTextContainer);
            double y = Canvas.GetTop(InlineTextContainer);

            InlineTextContainer.Visibility = Visibility.Collapsed;

            if (_isNewInlineText)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    PushUndoSnapshot();
                    var created = new TextAnnotation
                    {
                        X = x,
                        Y = y,
                        Text = value,
                        FontSize = GetTextFontSize(),
                        FontFamily = "Segoe UI",
                        IsBold = true,
                        StrokeColorHex = _activeColorHex,
                        BackgroundColorHex = IsDarkColor(_activeColorHex) ? "#E0FFFFFF" : "#CC171A21",
                        ZIndex = _document.NextZIndex()
                    };
                    _document.Items.Add(created);
                    _selectedId = created.Id;
                    MarkDirty();
                }
            }
            else if (_editingTextAnnotation is not null)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    PushUndoSnapshot();
                    StepNumberManager.RemoveAnnotation(_document, _editingTextAnnotation.Id, renumberSteps: false);
                    _selectedId = null;
                    MarkDirty();
                }
                else
                {
                    PushUndoSnapshot();
                    _editingTextAnnotation.Text = value;
                    MarkDirty();
                }
            }

            _editingTextAnnotation = null;
            _isNewInlineText = false;
            RedrawAll();
            UpdateToolbarState();
        }
        finally
        {
            _committingInlineText = false;
        }
    }

    private void CancelInlineTextEdit()
    {
        InlineTextContainer.Visibility = Visibility.Collapsed;
        _editingTextAnnotation = null;
        _isNewInlineText = false;
        RedrawAll();
    }

    private void RedrawAll()
    {
        AnnotationCanvas.Children.Clear();

        foreach (var item in _document.Items.OrderBy(i => i.ZIndex))
        {
            if (ReferenceEquals(item, _editingTextAnnotation) && IsInlineTextOpen)
            {
                continue;
            }

            AddAnnotationVisual(AnnotationCanvas, item);
        }

        if (_draftItem is not null)
        {
            AddAnnotationVisual(AnnotationCanvas, _draftItem);
        }

        RedrawSelectionOverlay();
    }

    private static void AddAnnotationVisual(Canvas canvas, AnnotationItem item)
    {
        switch (item)
        {
            case ArrowAnnotation arrow:
                DrawArrowVisual(canvas, arrow);
                break;
            case RectangleAnnotation rect:
                DrawRectangleVisual(canvas, rect);
                break;
            case TextAnnotation text:
                DrawTextVisual(canvas, text);
                break;
            case StepNumberAnnotation step:
                DrawStepVisual(canvas, step);
                break;
        }
    }

    private static void DrawArrowVisual(Canvas canvas, ArrowAnnotation arrow)
    {
        var geom = AnnotationGeometryHelper.ComputeArrowGeometry(arrow);
        var brush = ToWpfBrush(arrow.StrokeColorHex);
        var shadow = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1.5, Opacity = 0.45, Color = Colors.Black };

        var line = new Line
        {
            X1 = arrow.StartX,
            Y1 = arrow.StartY,
            X2 = geom.ShaftEnd.X,
            Y2 = geom.ShaftEnd.Y,
            Stroke = brush,
            StrokeThickness = arrow.StrokeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
            Effect = shadow
        };

        var head = new Polygon
        {
            Fill = brush,
            Points = new PointCollection
            {
                new Point(geom.Tip.X, geom.Tip.Y),
                new Point(geom.LeftWing.X, geom.LeftWing.Y),
                new Point(geom.RightWing.X, geom.RightWing.Y)
            },
            IsHitTestVisible = false,
            Effect = shadow
        };

        canvas.Children.Add(line);
        canvas.Children.Add(head);
    }

    private static void DrawRectangleVisual(Canvas canvas, RectangleAnnotation rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var border = new Border
        {
            Width = rect.Width,
            Height = rect.Height,
            BorderBrush = ToWpfBrush(rect.StrokeColorHex),
            BorderThickness = new Thickness(rect.StrokeThickness),
            Background = ToWpfBrush(rect.FillColorHex, "#00000000"),
            CornerRadius = new CornerRadius(rect.CornerRadius),
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1.5, Opacity = 0.35, Color = Colors.Black }
        };

        Canvas.SetLeft(border, rect.X);
        Canvas.SetTop(border, rect.Y);
        canvas.Children.Add(border);
    }

    private static void DrawTextVisual(Canvas canvas, TextAnnotation text)
    {
        if (string.IsNullOrWhiteSpace(text.Text))
        {
            return;
        }

        var tb = new TextBlock
        {
            Text = text.Text,
            FontFamily = new FontFamily(string.IsNullOrWhiteSpace(text.FontFamily) ? "Segoe UI" : text.FontFamily),
            FontSize = text.FontSize,
            FontWeight = text.IsBold ? FontWeights.Bold : FontWeights.Normal,
            Foreground = ToWpfBrush(text.StrokeColorHex, "#FFFFFFFF"),
            IsHitTestVisible = false
        };

        var pill = new Border
        {
            Background = ToWpfBrush(text.BackgroundColorHex, "#CC171A21"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5, 8, 5),
            Child = tb,
            IsHitTestVisible = false
        };

        Canvas.SetLeft(pill, text.X);
        Canvas.SetTop(pill, text.Y);
        canvas.Children.Add(pill);
    }

    private static void DrawStepVisual(Canvas canvas, StepNumberAnnotation step)
    {
        double d = step.Radius * 2.0;
        string label = step.Number.ToString();
        double fontSize = label.Length >= 2 ? step.Radius * 0.92 : step.Radius * 1.12;

        var badge = new Border
        {
            Width = d,
            Height = d,
            CornerRadius = new CornerRadius(step.Radius),
            Background = ToWpfBrush(step.FillColorHex),
            BorderBrush = ToWpfBrush(step.StrokeColorHex, "#FFFFFFFF"),
            BorderThickness = new Thickness(Math.Max(1.5, step.StrokeThickness)),
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 2, Opacity = 0.48, Color = Colors.Black },
            Child = new TextBlock
            {
                Text = label,
                Foreground = ToWpfBrush(step.TextColorHex, "#FFFFFFFF"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = fontSize,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        Canvas.SetLeft(badge, step.CenterX - step.Radius);
        Canvas.SetTop(badge, step.CenterY - step.Radius);
        canvas.Children.Add(badge);
    }

    private void RedrawSelectionOverlay()
    {
        SelectionOverlayCanvas.Children.Clear();

        var selected = GetSelectedItem();
        if (selected is null)
        {
            return;
        }

        switch (selected)
        {
            case ArrowAnnotation arrow:
                AddHandleDot(arrow.StartX, arrow.StartY);
                AddHandleDot(arrow.EndX, arrow.EndY);
                break;

            case RectangleAnnotation rect:
                AddSelectionBox(rect.X - 3, rect.Y - 3, rect.Width + 6, rect.Height + 6);
                AddHandleDot(rect.X, rect.Y);
                AddHandleDot(rect.X + rect.Width, rect.Y);
                AddHandleDot(rect.X, rect.Y + rect.Height);
                AddHandleDot(rect.X + rect.Width, rect.Y + rect.Height);
                break;

            case StepNumberAnnotation step:
                AddSelectionBox(
                    step.CenterX - step.Radius - 5,
                    step.CenterY - step.Radius - 5,
                    (step.Radius + 5) * 2,
                    (step.Radius + 5) * 2);
                break;

            case TextAnnotation text:
                string[] lines = (text.Text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
                int maxChars = Math.Max(3, lines.Max(l => l.Length));
                double w = Math.Max(48.0, maxChars * text.FontSize * 0.62 + 18.0);
                double h = Math.Max(28.0, lines.Length * text.FontSize * 1.38 + 12.0);
                AddSelectionBox(text.X - 3, text.Y - 3, w + 6, h + 6);
                break;
        }
    }

    private void AddSelectionBox(double x, double y, double w, double h)
    {
        var rect = new Rectangle
        {
            Width = Math.Max(2, w),
            Height = Math.Max(2, h),
            Stroke = Brushes.White,
            StrokeThickness = 1.4,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        SelectionOverlayCanvas.Children.Add(rect);
    }

    private void AddHandleDot(double cx, double cy)
    {
        double size = HandleRadius * 2.0;
        var ellipse = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = Brushes.White,
            Stroke = new SolidColorBrush(Color.FromRgb(229, 57, 53)),
            StrokeThickness = 2,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(ellipse, cx - HandleRadius);
        Canvas.SetTop(ellipse, cy - HandleRadius);
        SelectionOverlayCanvas.Children.Add(ellipse);
    }

    private DragMode HitTestHandles(AnnotationItem item, Point pt)
    {
        double hitRadius = Math.Max(10.0, HandleRadius + 4.0) / Math.Max(0.4, _zoom);

        if (item is ArrowAnnotation arrow)
        {
            if (AnnotationGeometryHelper.Distance(pt.X, pt.Y, arrow.StartX, arrow.StartY) <= hitRadius)
            {
                return DragMode.ArrowStartHandle;
            }

            if (AnnotationGeometryHelper.Distance(pt.X, pt.Y, arrow.EndX, arrow.EndY) <= hitRadius)
            {
                return DragMode.ArrowEndHandle;
            }
        }
        else if (item is RectangleAnnotation rect)
        {
            if (AnnotationGeometryHelper.Distance(pt.X, pt.Y, rect.X, rect.Y) <= hitRadius)
                return DragMode.RectTopLeft;
            if (AnnotationGeometryHelper.Distance(pt.X, pt.Y, rect.X + rect.Width, rect.Y) <= hitRadius)
                return DragMode.RectTopRight;
            if (AnnotationGeometryHelper.Distance(pt.X, pt.Y, rect.X, rect.Y + rect.Height) <= hitRadius)
                return DragMode.RectBottomLeft;
            if (AnnotationGeometryHelper.Distance(pt.X, pt.Y, rect.X + rect.Width, rect.Y + rect.Height) <= hitRadius)
                return DragMode.RectBottomRight;
        }

        return DragMode.None;
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => PerformUndo();
    private void OnRedoClick(object sender, RoutedEventArgs e) => PerformRedo();
    private void OnDeleteSelectedClick(object sender, RoutedEventArgs e) => DeleteSelectedAnnotation();

    private void PerformUndo()
    {
        CommitInlineTextIfOpen();
        if (!_undoRedo.CanUndo)
        {
            return;
        }

        _document = _undoRedo.Undo(_document.Clone());
        if (_selectedId.HasValue && _document.Items.All(i => i.Id != _selectedId.Value))
        {
            _selectedId = null;
        }

        MarkDirty();
        RedrawAll();
        UpdateToolbarState();
    }

    private void PerformRedo()
    {
        CommitInlineTextIfOpen();
        if (!_undoRedo.CanRedo)
        {
            return;
        }

        _document = _undoRedo.Redo(_document.Clone());
        if (_selectedId.HasValue && _document.Items.All(i => i.Id != _selectedId.Value))
        {
            _selectedId = null;
        }

        MarkDirty();
        RedrawAll();
        UpdateToolbarState();
    }

    private void DeleteSelectedAnnotation()
    {
        CommitInlineTextIfOpen();
        if (!_selectedId.HasValue)
        {
            return;
        }

        PushUndoSnapshot();
        if (StepNumberManager.RemoveAnnotation(_document, _selectedId.Value, renumberSteps: true))
        {
            _selectedId = null;
            MarkDirty();
            RedrawAll();
            UpdateToolbarState();
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        await SaveNonDestructiveAsync(copyAfterSave: false);
    }

    private async void OnSaveAndCopyClick(object sender, RoutedEventArgs e)
    {
        await SaveNonDestructiveAsync(copyAfterSave: true);
    }

    private async Task<bool> SaveNonDestructiveAsync(bool copyAfterSave)
    {
        CommitInlineTextIfOpen();

        try
        {
            SaveButton.IsEnabled = false;
            SaveAndCopyButton.IsEnabled = false;

            byte[] renderedPng = await Task.Run(() => _renderer.RenderToPng(_capture.OriginalImagePath, _document));
            byte[] thumbPng = await Task.Run(() => _renderer.CreateThumbnailPng(renderedPng));

            _capture = await _repository.SaveAnnotationsAsync(
                _capture.Id,
                _document,
                renderedPng,
                thumbPng);

            _hasUnsavedChanges = false;
            UpdateToolbarState();

            if (copyAfterSave)
            {
                _copyToClipboardAction?.Invoke(_capture);
            }

            CaptureSaved?.Invoke(this, _capture);
            StatusSaveStateText.Text = copyAfterSave
                ? "Guardado y copiado al portapapeles"
                : "Guardado (re-editable posteriormente)";
            StatusSaveStateText.Foreground = new SolidColorBrush(Color.FromRgb(102, 187, 106));
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Error al guardar la edición:\n{ex.Message}",
                "ClipPress — Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
        finally
        {
            SaveButton.IsEnabled = true;
            SaveAndCopyButton.IsEnabled = true;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (ctrl && e.Key == Key.S)
        {
            CommitInlineTextIfOpen();
            _ = SaveNonDestructiveAsync(copyAfterSave: false);
            e.Handled = true;
            return;
        }

        if (ctrl && shift && e.Key == Key.C)
        {
            CommitInlineTextIfOpen();
            _ = SaveNonDestructiveAsync(copyAfterSave: true);
            e.Handled = true;
            return;
        }

        if (IsInlineTextOpen)
        {
            return;
        }

        if (ctrl && e.Key == Key.Z)
        {
            PerformUndo();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.Y)
        {
            PerformRedo();
            e.Handled = true;
            return;
        }

        if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add))
        {
            SetZoom(_zoom * 1.18, exitFitMode: true);
            e.Handled = true;
            return;
        }

        if (ctrl && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
        {
            SetZoom(_zoom / 1.18, exitFitMode: true);
            e.Handled = true;
            return;
        }

        if (ctrl && (e.Key == Key.D0 || e.Key == Key.NumPad0))
        {
            SetZoom(1.0, exitFitMode: true);
            e.Handled = true;
            return;
        }

        if (ctrl && (e.Key == Key.D1 || e.Key == Key.NumPad1))
        {
            ZoomToFit();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && !_isSpacePanMode)
        {
            _isSpacePanMode = true;
            CanvasScrollViewer.Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete || e.Key == Key.Back)
        {
            if (_selectedId.HasValue)
            {
                DeleteSelectedAnnotation();
                e.Handled = true;
            }
            return;
        }

        if (!ctrl)
        {
            switch (e.Key)
            {
                case Key.V:
                    SetActiveToolProgrammatically(EditorTool.Select);
                    e.Handled = true;
                    break;
                case Key.A:
                    SetActiveToolProgrammatically(EditorTool.Arrow);
                    e.Handled = true;
                    break;
                case Key.R:
                    SetActiveToolProgrammatically(EditorTool.Rectangle);
                    e.Handled = true;
                    break;
                case Key.T:
                    SetActiveToolProgrammatically(EditorTool.Text);
                    e.Handled = true;
                    break;
                case Key.N:
                    SetActiveToolProgrammatically(EditorTool.StepNumber);
                    e.Handled = true;
                    break;
                case Key.Escape:
                    _selectedId = null;
                    SetActiveToolProgrammatically(EditorTool.Select);
                    RedrawSelectionOverlay();
                    UpdateToolbarState();
                    e.Handled = true;
                    break;
            }
        }
    }

    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _isSpacePanMode)
        {
            _isSpacePanMode = false;
            if (!_isPanning)
            {
                CanvasScrollViewer.Cursor = Cursors.Arrow;
            }
        }
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isFitMode && _imageWidth > 0 && _imageHeight > 0)
        {
            _ = Dispatcher.BeginInvoke(new Action(ZoomToFit), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void OnViewportPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle
            || (e.ChangedButton == MouseButton.Left && _isSpacePanMode))
        {
            _isPanning = true;
            _panStartPoint = e.GetPosition(CanvasScrollViewer);
            _panStartHOffset = CanvasScrollViewer.HorizontalOffset;
            _panStartVOffset = CanvasScrollViewer.VerticalOffset;
            CanvasScrollViewer.Cursor = Cursors.SizeAll;
            CanvasScrollViewer.CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnViewportPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        Point current = e.GetPosition(CanvasScrollViewer);
        double dx = current.X - _panStartPoint.X;
        double dy = current.Y - _panStartPoint.Y;
        CanvasScrollViewer.ScrollToHorizontalOffset(_panStartHOffset - dx);
        CanvasScrollViewer.ScrollToVerticalOffset(_panStartVOffset - dy);
        e.Handled = true;
    }

    private void OnViewportPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPanning && (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Left))
        {
            _isPanning = false;
            if (CanvasScrollViewer.IsMouseCaptured)
            {
                CanvasScrollViewer.ReleaseMouseCapture();
            }

            CanvasScrollViewer.Cursor = _isSpacePanMode ? Cursors.Hand : Cursors.Arrow;
            e.Handled = true;
        }
    }

    private void OnViewportPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

        if (shift)
        {
            CanvasScrollViewer.ScrollToHorizontalOffset(CanvasScrollViewer.HorizontalOffset - e.Delta * 0.75);
            e.Handled = true;
            return;
        }

        if (alt)
        {
            CanvasScrollViewer.ScrollToVerticalOffset(CanvasScrollViewer.VerticalOffset - e.Delta * 0.75);
            e.Handled = true;
            return;
        }

        // Direct smooth zoom toward cursor (works with plain mouse wheel OR Ctrl + wheel!)
        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        Point cursorInViewport = e.GetPosition(CanvasScrollViewer);
        Point cursorInImage = e.GetPosition(CanvasStage);
        SetZoom(_zoom * factor, exitFitMode: true, anchorImagePoint: cursorInImage, anchorViewportPoint: cursorInViewport);
        e.Handled = true;
    }

    private void OnZoomInClick(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.18, exitFitMode: true);
    private void OnZoomOutClick(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.18, exitFitMode: true);
    private void OnZoomFitClick(object sender, RoutedEventArgs e) => ZoomToFit();
    private void OnZoomActualClick(object sender, RoutedEventArgs e) => SetZoom(1.0, exitFitMode: true);

    private void OnZoomSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingZoomSlider || !IsLoaded)
        {
            return;
        }

        SetZoom(e.NewValue / 100.0, exitFitMode: true);
    }

    private void InitializeOptimalZoom()
    {
        if (_imageWidth <= 0 || _imageHeight <= 0)
        {
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double nativeDipW = _imageWidth / Math.Max(0.5, dpi.DpiScaleX);
        double nativeDipH = _imageHeight / Math.Max(0.5, dpi.DpiScaleY);

        double availW = Math.Max(200, CanvasScrollViewer.ViewportWidth - 48);
        double availH = Math.Max(160, CanvasScrollViewer.ViewportHeight - 48);

        // Prefer razor-sharp 100% (1:1 physical pixels) whenever the capture fits in the viewport!
        if (nativeDipW <= availW && nativeDipH <= availH)
        {
            SetZoom(1.0, exitFitMode: true);
        }
        else
        {
            ZoomToFit();
        }
    }

    private void ZoomToFit()
    {
        if (_imageWidth <= 0 || _imageHeight <= 0)
        {
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double nativeDipW = _imageWidth / Math.Max(0.5, dpi.DpiScaleX);
        double nativeDipH = _imageHeight / Math.Max(0.5, dpi.DpiScaleY);

        double availW = Math.Max(200, CanvasScrollViewer.ViewportWidth - 48);
        double availH = Math.Max(160, CanvasScrollViewer.ViewportHeight - 48);

        double fit = Math.Min(1.0, Math.Min(availW / nativeDipW, availH / nativeDipH));
        _isFitMode = true;
        SetZoom(fit, exitFitMode: false);
    }

    private void SetZoom(
        double zoom,
        bool exitFitMode = true,
        Point? anchorImagePoint = null,
        Point? anchorViewportPoint = null)
    {
        if (exitFitMode)
        {
            _isFitMode = false;
        }

        _zoom = Math.Clamp(zoom, 0.2, 5.0);

        // Snap cleanly to exact 100% when passing near 1.0 for guaranteed razor-sharp 1:1 pixels
        if (Math.Abs(_zoom - 1.0) < 0.03)
        {
            _zoom = 1.0;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double effectiveScaleX = _zoom / Math.Max(0.5, dpi.DpiScaleX);
        double effectiveScaleY = _zoom / Math.Max(0.5, dpi.DpiScaleY);

        StageZoomTransform.ScaleX = effectiveScaleX;
        StageZoomTransform.ScaleY = effectiveScaleY;

        // Crisp 1:1 pixel sharpness at 100% and zoomed-in magnification; smooth anti-aliasing when zoomed out
        var scalingMode = (_zoom >= 0.995 && _zoom <= 1.005) || _zoom >= 1.5
            ? BitmapScalingMode.NearestNeighbor
            : BitmapScalingMode.HighQuality;
        RenderOptions.SetBitmapScalingMode(BaseCaptureImage, scalingMode);

        double percent = Math.Round(_zoom * 100.0);
        StatusZoomText.Text = $"{percent}%";

        _updatingZoomSlider = true;
        try
        {
            ZoomSlider.Value = Math.Clamp(percent, ZoomSlider.Minimum, ZoomSlider.Maximum);
        }
        finally
        {
            _updatingZoomSlider = false;
        }

        if (anchorImagePoint.HasValue && anchorViewportPoint.HasValue)
        {
            CanvasScrollViewer.UpdateLayout();
            double targetH = anchorImagePoint.Value.X * effectiveScaleX - anchorViewportPoint.Value.X + 24.0;
            double targetV = anchorImagePoint.Value.Y * effectiveScaleY - anchorViewportPoint.Value.Y + 24.0;
            CanvasScrollViewer.ScrollToHorizontalOffset(Math.Max(0, targetH));
            CanvasScrollViewer.ScrollToVerticalOffset(Math.Max(0, targetV));
        }
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        CommitInlineTextIfOpen();
        if (!_hasUnsavedChanges)
        {
            return;
        }

        var result = MessageBox.Show(
            this,
            "Tienes anotaciones sin guardar. ¿Deseas guardarlas antes de cerrar?",
            "ClipPress — Cambios sin guardar",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Cancel)
        {
            e.Cancel = true;
        }
        else if (result == MessageBoxResult.Yes)
        {
            e.Cancel = true;
            _ = SaveAndCloseAsync();
        }
    }

    private async Task SaveAndCloseAsync()
    {
        if (await SaveNonDestructiveAsync(copyAfterSave: false))
        {
            Close();
        }
    }

    private void PushUndoSnapshot()
    {
        _undoRedo.PushUndoState(_document.Clone());
    }

    private void MarkDirty()
    {
        _hasUnsavedChanges = true;
        UpdateToolbarState();
    }

    private void UpdateToolbarState()
    {
        UndoButton.IsEnabled = _undoRedo.CanUndo;
        RedoButton.IsEnabled = _undoRedo.CanRedo;
        DeleteButton.IsEnabled = _selectedId.HasValue;

        int nextStep = StepNumberManager.GetNextNumber(_document);
        NextStepPreviewText.Text = nextStep.ToString();

        int count = _document.Items.Count;
        StatusCountText.Text = count == 1
            ? "1 anotación editable"
            : $"{count} anotaciones editables";

        if (_hasUnsavedChanges)
        {
            StatusSaveStateText.Text = "Cambios sin guardar •";
            StatusSaveStateText.Foreground = new SolidColorBrush(Color.FromRgb(255, 193, 7));
        }
        else if (string.IsNullOrWhiteSpace(StatusSaveStateText.Text) || StatusSaveStateText.Text.Contains("sin guardar"))
        {
            StatusSaveStateText.Text = "Guardado (re-editable posteriormente)";
            StatusSaveStateText.Foreground = new SolidColorBrush(Color.FromRgb(102, 187, 106));
        }
    }

    private AnnotationItem? GetSelectedItem() =>
        _selectedId.HasValue ? _document.Items.FirstOrDefault(i => i.Id == _selectedId.Value) : null;

    private Point ClampToCanvas(Point pt) =>
        new(Math.Clamp(pt.X, 0, Math.Max(1, _imageWidth)),
            Math.Clamp(pt.Y, 0, Math.Max(1, _imageHeight)));

    private static SolidColorBrush ToWpfBrush(string? hex, string fallbackHex = "#FFE53935")
    {
        var (fa, fr, fg, fb) = AnnotationGeometryHelper.ParseArgbHex(fallbackHex);
        var (a, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(hex, fa, fr, fg, fb);
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static bool IsLightColor(string hex)
    {
        var (_, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(hex);
        double luminance = 0.299 * r + 0.587 * g + 0.114 * b;
        return luminance > 185;
    }

    private static bool IsDarkColor(string hex)
    {
        var (_, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(hex);
        double luminance = 0.299 * r + 0.587 * g + 0.114 * b;
        return luminance < 65;
    }
}
