using System;
using System.Collections.Generic;
using System.Globalization;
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
/// Non-destructive vector annotation editor supporting Arrows, Colored/Filled Rectangles,
/// Editable Text with custom font sizes, Sequential Step Numbers (1, 2, 3...), and Non-Destructive Crop.
/// </summary>
public partial class EditorWindow : Window
{
    private enum EditorTool
    {
        Select,
        Arrow,
        Rectangle,
        Text,
        StepNumber,
        Crop
    }

    private enum DragMode
    {
        None,
        DrawingNew,
        DrawingCrop,
        MovingSelection,
        ArrowStartHandle,
        ArrowEndHandle,
        RectTopLeft,
        RectTopRight,
        RectBottomLeft,
        RectBottomRight
    }

    private enum SizeMetricKind
    {
        StrokeThickness,
        FontSize,
        StepRadius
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

    private static readonly (string Key, string Label, string Tooltip)[] FillOptions =
    {
        ("none", "Sin fondo", "Cuadro hueco (sin fondo — por defecto)"),
        ("white", "Blanco", "Fondo blanco sólido (ideal para tapar texto)"),
        ("black", "Negro", "Fondo negro sólido (ideal para ocultar datos)"),
        ("gray", "Gris", "Fondo gris claro sólido"),
        ("tint", "Suave", "Relleno translúcido del mismo color"),
        ("solid", "Sólido", "Relleno 100% opaco del mismo color")
    };

    private const double HandleRadius = 6.5;

    private CaptureItem _capture;
    private readonly ICaptureRepository _repository;
    private readonly IAnnotationRenderer _renderer;
    private readonly Action<CaptureItem>? _copyToClipboardAction;

    private AnnotationDocument _document = new();
    private readonly UndoRedoStack<AnnotationDocument> _undoRedo = new(60);

    private EditorTool _activeTool = EditorTool.Select;
    private string _activeColorHex = "#FFE53935";
    private double _activeStrokeThickness = 4.0;
    private double _activeFontSize = 20.0;
    private double _activeStepRadius = 18.0;
    private string _activeFillMode = "none";

    private Guid? _selectedId;
    private DragMode _dragMode = DragMode.None;
    private Point _dragStartPoint;
    private Point _lastDragPoint;
    private AnnotationItem? _draftItem;
    private PixelRect _draftCropRect = PixelRect.Empty;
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
    private bool _updatingSizeTextBox;
    private bool _isSpacePanMode;
    private bool _isPanning;
    private Point _panStartPoint;
    private double _panStartHOffset;
    private double _panStartVOffset;
    private int _imageWidth;
    private int _imageHeight;

    private readonly Dictionary<string, Border> _swatchBorders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Border> _fillBorders = new(StringComparer.OrdinalIgnoreCase);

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
        BuildFillSwatches();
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

            HeaderCaptureTitleText.Text = string.IsNullOrWhiteSpace(_capture.SourceWindowTitle)
                ? _capture.ExportFileName
                : _capture.SourceWindowTitle;

            _hasUnsavedChanges = false;
            _undoRedo.Clear();

            ApplyCropViewport();
            RedrawAll();
            UpdateToolbarState();
            SyncPropertyControlsFromContext();

            var activeDims = GetActiveDisplayBounds();
            if (activeDims.Width > 960 || activeDims.Height > 580)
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
        CropOverlayCanvas.Width = _imageWidth;
        CropOverlayCanvas.Height = _imageHeight;
        InlineEditorCanvas.Width = _imageWidth;
        InlineEditorCanvas.Height = _imageHeight;

        CropViewportHost.Width = _imageWidth;
        CropViewportHost.Height = _imageHeight;
    }

    private void BuildColorSwatches()
    {
        ColorPalettePanel.Children.Clear();
        _swatchBorders.Clear();

        foreach (var (name, hex) in PaletteColors)
        {
            var outer = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Margin = new Thickness(0, 0, 0, 8),
                Padding = new Thickness(2.5),
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = name,
                Tag = hex,
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(13),
                    Background = ToWpfBrush(hex),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)),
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

    private void BuildFillSwatches()
    {
        FillSwatchesPanel.Children.Clear();
        _fillBorders.Clear();

        foreach (var (key, label, tooltip) in FillOptions)
        {
            var preview = CreateFillPreviewIcon(key);

            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            content.Children.Add(preview);
            content.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromRgb(228, 233, 242)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            });

            var pill = new Border
            {
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(2.5),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderThickness = new Thickness(1.2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Tag = key,
                Child = content
            };

            string capturedKey = key;
            pill.MouseLeftButtonDown += (_, e) =>
            {
                SelectFillMode(capturedKey);
                e.Handled = true;
            };

            _fillBorders[key] = pill;
            FillSwatchesPanel.Children.Add(pill);
        }

        HighlightActiveFillSwatch();
    }

    private UIElement CreateFillPreviewIcon(string key)
    {
        var box = new Border
        {
            Width = 12,
            Height = 12,
            CornerRadius = new CornerRadius(3),
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            BorderThickness = new Thickness(1)
        };

        switch (key)
        {
            case "none":
                box.Background = Brushes.Transparent;
                box.Child = new Line
                {
                    X1 = 1,
                    Y1 = 10,
                    X2 = 10,
                    Y2 = 1,
                    Stroke = new SolidColorBrush(Color.FromRgb(229, 57, 53)),
                    StrokeThickness = 1.5
                };
                break;
            case "white":
                box.Background = Brushes.White;
                break;
            case "black":
                box.Background = new SolidColorBrush(Color.FromRgb(23, 26, 33));
                break;
            case "gray":
                box.Background = new SolidColorBrush(Color.FromRgb(229, 233, 240));
                break;
            case "tint":
                box.Background = new SolidColorBrush(Color.FromArgb(95, 229, 57, 53));
                break;
            case "solid":
                box.Background = new SolidColorBrush(Color.FromRgb(229, 57, 53));
                break;
        }

        return box;
    }

    private void SelectFillMode(string fillKey)
    {
        _activeFillMode = fillKey;
        HighlightActiveFillSwatch();

        var selected = GetSelectedItem();
        if (selected is RectangleAnnotation rect)
        {
            PushUndoSnapshot();
            rect.FillColorHex = ResolveFillHexForMode(fillKey, rect.StrokeColorHex);
            MarkDirty();
            RedrawAll();
        }
    }

    private void HighlightActiveFillSwatch()
    {
        foreach (var pair in _fillBorders)
        {
            bool active = string.Equals(pair.Key, _activeFillMode, StringComparison.OrdinalIgnoreCase);
            pair.Value.BorderBrush = active
                ? new SolidColorBrush(Color.FromRgb(229, 57, 53))
                : new SolidColorBrush(Color.FromArgb(35, 255, 255, 255));
            pair.Value.Background = active
                ? new SolidColorBrush(Color.FromArgb(56, 229, 57, 53))
                : new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
        }
    }

    private string ResolveFillHexForMode(string mode, string strokeHex)
    {
        var (_, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(strokeHex);
        return mode switch
        {
            "white" => "#FFFFFFFF",
            "black" => "#FF171A21",
            "gray" => "#FFE5E9F0",
            "tint" => $"#40{r:X2}{g:X2}{b:X2}",
            "solid" => $"#FF{r:X2}{g:X2}{b:X2}",
            _ => "#00000000"
        };
    }

    private static string DetectFillModeFromHex(string? fillHex, string strokeHex)
    {
        var (a, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(fillHex, 0, 0, 0, 0);
        if (a == 0) return "none";
        if (a == 255 && r == 255 && g == 255 && b == 255) return "white";
        if (a == 255 && r <= 35 && g <= 35 && b <= 40) return "black";
        if (a == 255 && r >= 220 && g >= 225 && b >= 232) return "gray";
        if (a < 200) return "tint";

        var (_, sr, sg, sb) = AnnotationGeometryHelper.ParseArgbHex(strokeHex);
        if (r == sr && g == sg && b == sb) return "solid";
        return "solid";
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

            case RectangleAnnotation rect:
                rect.StrokeColorHex = hex;
                if (_activeFillMode is "tint" or "solid")
                {
                    rect.FillColorHex = ResolveFillHexForMode(_activeFillMode, hex);
                }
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

        var match = PaletteColors.FirstOrDefault(c => string.Equals(c.Hex, _activeColorHex, StringComparison.OrdinalIgnoreCase));
        ActiveColorNameText.Text = string.IsNullOrWhiteSpace(match.Name) ? _activeColorHex : match.Name;
    }

    private SizeMetricKind GetActiveSizeMetricKind()
    {
        if (IsInlineTextOpen)
        {
            return SizeMetricKind.FontSize;
        }

        var selected = GetSelectedItem();
        if (selected is TextAnnotation) return SizeMetricKind.FontSize;
        if (selected is StepNumberAnnotation) return SizeMetricKind.StepRadius;
        if (selected is ArrowAnnotation or RectangleAnnotation) return SizeMetricKind.StrokeThickness;

        return _activeTool switch
        {
            EditorTool.Text => SizeMetricKind.FontSize,
            EditorTool.StepNumber => SizeMetricKind.StepRadius,
            _ => SizeMetricKind.StrokeThickness
        };
    }

    private (double Min, double Max, double Step, double Current) GetSizeBoundsForMetric(SizeMetricKind kind)
    {
        var selected = GetSelectedItem();
        return kind switch
        {
            SizeMetricKind.FontSize => (
                8.0,
                96.0,
                2.0,
                selected is TextAnnotation t ? t.FontSize : _activeFontSize),

            SizeMetricKind.StepRadius => (
                10.0,
                48.0,
                2.0,
                selected is StepNumberAnnotation s ? s.Radius : _activeStepRadius),

            _ => (
                1.0,
                24.0,
                1.0,
                selected is ArrowAnnotation a ? a.StrokeThickness
                    : selected is RectangleAnnotation r ? r.StrokeThickness
                    : _activeStrokeThickness)
        };
    }

    private void SyncPropertyControlsFromContext()
    {
        var selected = GetSelectedItem();
        bool inCropMode = _activeTool == EditorTool.Crop;

        InspectorContextBadgeText.Text = inCropMode
            ? "Recorte"
            : selected switch
            {
                ArrowAnnotation => "Flecha",
                RectangleAnnotation => "Cuadro",
                TextAnnotation => "Texto",
                StepNumberAnnotation => "Paso",
                _ => _activeTool switch
                {
                    EditorTool.Arrow => "Flecha",
                    EditorTool.Rectangle => "Cuadro",
                    EditorTool.Text => "Texto",
                    EditorTool.StepNumber => "Pasos 1..N",
                    _ => "Selección"
                }
            };

        ColorSectionCard.Visibility = inCropMode ? Visibility.Collapsed : Visibility.Visible;
        SizeSectionCard.Visibility = inCropMode ? Visibility.Collapsed : Visibility.Visible;

        bool showBoxFill = !inCropMode && (_activeTool == EditorTool.Rectangle || selected is RectangleAnnotation);
        BoxFillPanel.Visibility = showBoxFill ? Visibility.Visible : Visibility.Collapsed;

        var kind = GetActiveSizeMetricKind();
        SizeMetricLabel.Text = kind switch
        {
            SizeMetricKind.FontSize => "TAMAÑO DE LETRA",
            SizeMetricKind.StepRadius => "RADIO DE PASO",
            _ => "GROSOR DE LÍNEA"
        };

        SizeRangeHintText.Text = kind switch
        {
            SizeMetricKind.FontSize => "8–96 px",
            SizeMetricKind.StepRadius => "10–48 px",
            _ => "1–24 px"
        };

        var (_, _, _, current) = GetSizeBoundsForMetric(kind);
        _updatingSizeTextBox = true;
        try
        {
            CustomSizeTextBox.Text = Math.Round(current, 1).ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingSizeTextBox = false;
        }

        RebuildSizePresetChips(kind, current);

        if (selected is not null)
        {
            string itemColor = selected is StepNumberAnnotation s ? s.FillColorHex : selected.StrokeColorHex;
            if (!string.IsNullOrWhiteSpace(itemColor))
            {
                _activeColorHex = itemColor;
                HighlightActiveColorSwatch();
            }
        }

        if (selected is RectangleAnnotation rect)
        {
            _activeFillMode = DetectFillModeFromHex(rect.FillColorHex, rect.StrokeColorHex);
            HighlightActiveFillSwatch();
        }
    }

    private void RebuildSizePresetChips(SizeMetricKind kind, double currentValue)
    {
        double[] presets = kind switch
        {
            SizeMetricKind.FontSize => new[] { 14.0, 20.0, 28.0, 42.0 },
            SizeMetricKind.StepRadius => new[] { 14.0, 18.0, 24.0, 32.0 },
            _ => new[] { 2.0, 4.0, 8.0, 12.0 }
        };

        SizePresetsPanel.Children.Clear();
        foreach (double preset in presets)
        {
            bool isActive = Math.Abs(currentValue - preset) < 0.25;
            var chip = new Border
            {
                Margin = new Thickness(2.5, 0, 2.5, 0),
                Padding = new Thickness(0, 4.5, 0, 4.5),
                CornerRadius = new CornerRadius(7),
                Cursor = Cursors.Hand,
                Background = isActive
                    ? new SolidColorBrush(Color.FromArgb(62, 229, 57, 53))
                    : new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                BorderBrush = isActive
                    ? new SolidColorBrush(Color.FromRgb(229, 57, 53))
                    : new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = $"{preset:0}",
                    Foreground = isActive ? Brushes.White : new SolidColorBrush(Color.FromRgb(185, 194, 210)),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };

            double captured = preset;
            chip.MouseLeftButtonDown += (_, e) =>
            {
                ApplyCustomSizeValue(captured);
                e.Handled = true;
            };

            SizePresetsPanel.Children.Add(chip);
        }
    }

    private void ApplyCustomSizeValue(double requestedValue)
    {
        var kind = GetActiveSizeMetricKind();
        var (min, max, _, _) = GetSizeBoundsForMetric(kind);
        double clamped = Math.Clamp(Math.Round(requestedValue, 1), min, max);

        switch (kind)
        {
            case SizeMetricKind.FontSize:
                _activeFontSize = clamped;
                if (IsInlineTextOpen)
                {
                    InlineTextBox.FontSize = clamped;
                    if (_editingTextAnnotation is not null)
                    {
                        _editingTextAnnotation.FontSize = clamped;
                    }
                }
                else if (GetSelectedItem() is TextAnnotation selectedText)
                {
                    PushUndoSnapshot();
                    selectedText.FontSize = clamped;
                    MarkDirty();
                    RedrawAll();
                }
                break;

            case SizeMetricKind.StepRadius:
                _activeStepRadius = clamped;
                if (GetSelectedItem() is StepNumberAnnotation selectedStep)
                {
                    PushUndoSnapshot();
                    selectedStep.Radius = clamped;
                    MarkDirty();
                    RedrawAll();
                }
                break;

            default:
                _activeStrokeThickness = clamped;
                if (GetSelectedItem() is ArrowAnnotation selectedArrow)
                {
                    PushUndoSnapshot();
                    selectedArrow.StrokeThickness = clamped;
                    MarkDirty();
                    RedrawAll();
                }
                else if (GetSelectedItem() is RectangleAnnotation selectedRect)
                {
                    PushUndoSnapshot();
                    selectedRect.StrokeThickness = clamped;
                    MarkDirty();
                    RedrawAll();
                }
                break;
        }

        SyncPropertyControlsFromContext();
    }

    private void OnDecreaseSizeClick(object sender, RoutedEventArgs e)
    {
        var kind = GetActiveSizeMetricKind();
        var (_, _, step, current) = GetSizeBoundsForMetric(kind);
        ApplyCustomSizeValue(current - step);
    }

    private void OnIncreaseSizeClick(object sender, RoutedEventArgs e)
    {
        var kind = GetActiveSizeMetricKind();
        var (_, _, step, current) = GetSizeBoundsForMetric(kind);
        ApplyCustomSizeValue(current + step);
    }

    private void OnCustomSizeTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitCustomSizeTextBox();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SyncPropertyControlsFromContext();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void OnCustomSizeTextBoxLostFocus(object sender, RoutedEventArgs e)
    {
        CommitCustomSizeTextBox();
    }

    private void CommitCustomSizeTextBox()
    {
        if (_updatingSizeTextBox)
        {
            return;
        }

        string raw = (CustomSizeTextBox.Text ?? string.Empty).Trim().Replace(',', '.');
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            ApplyCustomSizeValue(parsed);
        }
        else
        {
            SyncPropertyControlsFromContext();
        }
    }

    private void OnToolSelected(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag)
        {
            return;
        }

        var nextTool = tag switch
        {
            "Arrow" => EditorTool.Arrow,
            "Rectangle" => EditorTool.Rectangle,
            "Text" => EditorTool.Text,
            "StepNumber" => EditorTool.StepNumber,
            "Crop" => EditorTool.Crop,
            _ => EditorTool.Select
        };

        SwitchActiveTool(nextTool);
    }

    private void SetActiveToolProgrammatically(EditorTool tool)
    {
        SelectToolButton.IsChecked = tool == EditorTool.Select;
        ArrowToolButton.IsChecked = tool == EditorTool.Arrow;
        RectangleToolButton.IsChecked = tool == EditorTool.Rectangle;
        TextToolButton.IsChecked = tool == EditorTool.Text;
        StepToolButton.IsChecked = tool == EditorTool.StepNumber;
        CropToolButton.IsChecked = tool == EditorTool.Crop;
        SwitchActiveTool(tool);
    }

    private void SwitchActiveTool(EditorTool tool)
    {
        CommitInlineTextIfOpen();
        bool wasCrop = _activeTool == EditorTool.Crop;
        _activeTool = tool;

        AnnotationCanvas.Cursor = _activeTool switch
        {
            EditorTool.Select => Cursors.Arrow,
            EditorTool.Text => Cursors.IBeam,
            _ => Cursors.Cross
        };

        if (_activeTool == EditorTool.Crop)
        {
            _selectedId = null;
            _draftCropRect = _document.CropRect ?? new PixelRect(0, 0, _imageWidth, _imageHeight);
            ApplyCropViewport();
            UpdateCropVisuals();
            UpdateToolbarState();
            SyncPropertyControlsFromContext();
            return;
        }

        if (wasCrop)
        {
            CropOverlayCanvas.Visibility = Visibility.Collapsed;
            ApplyCropViewport();
        }

        UpdateToolbarState();
        SyncPropertyControlsFromContext();
    }

    private void OnCanvasMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (CustomSizeTextBox.IsKeyboardFocusWithin)
        {
            CommitCustomSizeTextBox();
            Keyboard.ClearFocus();
        }

        if (IsInlineTextOpen)
        {
            CommitInlineTextIfOpen();
            e.Handled = true;
            return;
        }

        Point pt = ClampToCanvas(e.GetPosition(AnnotationCanvas));

        if (_activeTool == EditorTool.Crop)
        {
            _dragMode = DragMode.DrawingCrop;
            _dragStartPoint = pt;
            _lastDragPoint = pt;
            _draftCropRect = new PixelRect((int)Math.Round(pt.X), (int)Math.Round(pt.Y), 1, 1);
            AnnotationCanvas.CaptureMouse();
            UpdateCropVisuals();
            e.Handled = true;
            return;
        }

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
                radius: _activeStepRadius);

            _selectedId = step.Id;
            MarkDirty();
            RedrawAll();
            UpdateToolbarState();
            SyncPropertyControlsFromContext();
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
                StrokeThickness = _activeStrokeThickness,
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
                StrokeThickness = _activeStrokeThickness,
                FillColorHex = ResolveFillHexForMode(_activeFillMode, _activeColorHex),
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

        var hit = AnnotationGeometryHelper.HitTestTopmost(_document, pt.X, pt.Y, tolerance: 10.0 / Math.Max(0.4, _zoom));
        if (hit is null)
        {
            _selectedId = null;
            RedrawSelectionOverlay();
            UpdateToolbarState();
            SyncPropertyControlsFromContext();
            return;
        }

        _selectedId = hit.Id;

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
        SyncPropertyControlsFromContext();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            return;
        }

        Point pt = ClampToCanvas(e.GetPosition(AnnotationCanvas));

        if (_dragMode == DragMode.DrawingCrop)
        {
            var full = new PixelRect(0, 0, _imageWidth, _imageHeight);
            _draftCropRect = PixelRect.FromPoints(
                (int)Math.Round(_dragStartPoint.X),
                (int)Math.Round(_dragStartPoint.Y),
                (int)Math.Round(pt.X),
                (int)Math.Round(pt.Y)).Intersect(full);
            UpdateCropVisuals();
            return;
        }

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

        if (_dragMode == DragMode.DrawingCrop)
        {
            _dragMode = DragMode.None;
            UpdateCropVisuals();
            UpdateToolbarState();
            return;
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
        SyncPropertyControlsFromContext();
    }

    private void UpdateCropVisuals()
    {
        if (_activeTool != EditorTool.Crop)
        {
            CropOverlayCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        CropOverlayCanvas.Visibility = Visibility.Visible;
        var fullGeometry = new RectangleGeometry(new Rect(0, 0, _imageWidth, _imageHeight));

        if (_draftCropRect.IsEmpty || _draftCropRect.Width < 4 || _draftCropRect.Height < 4)
        {
            CropDimScrimPath.Data = fullGeometry;
            CropSelectionBorder.Visibility = Visibility.Collapsed;
            CropPreviewSizeText.Text = "Arrastra sobre la imagen para recortar";
            ApplyCropButton.IsEnabled = false;
            return;
        }

        var cropWpfRect = new Rect(_draftCropRect.X, _draftCropRect.Y, _draftCropRect.Width, _draftCropRect.Height);
        CropDimScrimPath.Data = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            fullGeometry,
            new RectangleGeometry(cropWpfRect));

        Canvas.SetLeft(CropSelectionBorder, cropWpfRect.Left);
        Canvas.SetTop(CropSelectionBorder, cropWpfRect.Top);
        CropSelectionBorder.Width = cropWpfRect.Width;
        CropSelectionBorder.Height = cropWpfRect.Height;
        CropSelectionBorder.Visibility = Visibility.Visible;

        CropPreviewSizeText.Text = $"Recorte: {_draftCropRect.Width} × {_draftCropRect.Height} px";
        ApplyCropButton.IsEnabled = _draftCropRect.Width >= 12 && _draftCropRect.Height >= 12;
    }

    private void ApplyCropViewport()
    {
        if (_activeTool == EditorTool.Crop || !_document.CropRect.HasValue || _document.CropRect.Value.IsEmpty)
        {
            CropViewportHost.Width = _imageWidth;
            CropViewportHost.Height = _imageHeight;
            Canvas.SetLeft(CanvasStage, 0);
            Canvas.SetTop(CanvasStage, 0);
        }
        else
        {
            var full = new PixelRect(0, 0, _imageWidth, _imageHeight);
            var crop = _document.CropRect.Value.Intersect(full);
            if (crop.IsEmpty)
            {
                CropViewportHost.Width = _imageWidth;
                CropViewportHost.Height = _imageHeight;
                Canvas.SetLeft(CanvasStage, 0);
                Canvas.SetTop(CanvasStage, 0);
            }
            else
            {
                CropViewportHost.Width = crop.Width;
                CropViewportHost.Height = crop.Height;
                Canvas.SetLeft(CanvasStage, -crop.X);
                Canvas.SetTop(CanvasStage, -crop.Y);
            }
        }

        UpdateDimensionsStatusText();
    }

    private PixelRect GetActiveDisplayBounds()
    {
        if (_activeTool != EditorTool.Crop && _document.CropRect.HasValue && !_document.CropRect.Value.IsEmpty)
        {
            var clipped = _document.CropRect.Value.Intersect(new PixelRect(0, 0, _imageWidth, _imageHeight));
            if (!clipped.IsEmpty)
            {
                return clipped;
            }
        }

        return new PixelRect(0, 0, _imageWidth, _imageHeight);
    }

    private void UpdateDimensionsStatusText()
    {
        if (_document.CropRect.HasValue && !_document.CropRect.Value.IsEmpty)
        {
            var c = _document.CropRect.Value.Intersect(new PixelRect(0, 0, _imageWidth, _imageHeight));
            StatusDimensionsText.Text = $"{c.Width} × {c.Height} px (Recortado de {_imageWidth} × {_imageHeight})";
        }
        else
        {
            StatusDimensionsText.Text = $"{_imageWidth} × {_imageHeight} px";
        }
    }

    private void OnApplyCropClick(object sender, RoutedEventArgs e) => CommitDraftCrop();
    private void OnCancelCropClick(object sender, RoutedEventArgs e) => SetActiveToolProgrammatically(EditorTool.Select);

    private void OnResetCropClick(object sender, RoutedEventArgs e)
    {
        if (!_document.CropRect.HasValue)
        {
            return;
        }

        PushUndoSnapshot();
        _document.CropRect = null;
        MarkDirty();
        SetActiveToolProgrammatically(EditorTool.Select);
        ApplyCropViewport();
        RedrawAll();
        UpdateToolbarState();
        InitializeOptimalZoom();
    }

    private void CommitDraftCrop()
    {
        if (_activeTool != EditorTool.Crop || _draftCropRect.Width < 12 || _draftCropRect.Height < 12)
        {
            return;
        }

        var full = new PixelRect(0, 0, _imageWidth, _imageHeight);
        var cleanCrop = _draftCropRect.Intersect(full);
        if (cleanCrop.Width < 12 || cleanCrop.Height < 12)
        {
            return;
        }

        PushUndoSnapshot();
        _document.CropRect = (cleanCrop.X == 0 && cleanCrop.Y == 0 && cleanCrop.Width == _imageWidth && cleanCrop.Height == _imageHeight)
            ? null
            : cleanCrop;

        MarkDirty();
        SetActiveToolProgrammatically(EditorTool.Select);
        ApplyCropViewport();
        RedrawAll();
        UpdateToolbarState();
        InitializeOptimalZoom();
    }

    private static void ResizeRectCorner(RectangleAnnotation rect, double newX, double newY, bool adjustLeft, bool adjustTop)
    {
        const double minSize = 10.0;
        double left = rect.X;
        double top = rect.Y;
        double right = rect.X + rect.Width;
        double bottom = rect.Y + rect.Height;

        if (adjustLeft) left = Math.Min(newX, right - minSize);
        else right = Math.Max(newX, left + minSize);

        if (adjustTop) top = Math.Min(newY, bottom - minSize);
        else bottom = Math.Max(newY, top + minSize);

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
            _activeFontSize = existing.FontSize;
            InlineTextBox.Foreground = ToWpfBrush(existing.StrokeColorHex);
            InlineTextBox.Background = ToWpfBrush(existing.BackgroundColorHex, "#CC171A21");
            targetX = existing.X;
            targetY = existing.Y;
        }
        else
        {
            InlineTextBox.Text = string.Empty;
            InlineTextBox.FontSize = _activeFontSize;
            InlineTextBox.Foreground = ToWpfBrush(_activeColorHex);
            InlineTextBox.Background = ToWpfBrush(IsDarkColor(_activeColorHex) ? "#E0FFFFFF" : "#CC171A21");
            targetX = Math.Clamp(position.X, 4, Math.Max(4, _imageWidth - 180));
            targetY = Math.Clamp(position.Y, 4, Math.Max(4, _imageHeight - 44));
        }

        Canvas.SetLeft(InlineTextContainer, targetX);
        Canvas.SetTop(InlineTextContainer, targetY);
        InlineTextContainer.Visibility = Visibility.Visible;
        RedrawAll();
        SyncPropertyControlsFromContext();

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

    private void OnInlineTextConfirmClick(object sender, RoutedEventArgs e) => CommitInlineTextIfOpen();
    private void OnInlineTextCancelClick(object sender, RoutedEventArgs e) => CancelInlineTextEdit();

    private void OnInlineTextBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Do not close inline text if user clicked the custom font size textbox!
        if (ReferenceEquals(e.NewFocus, CustomSizeTextBox))
        {
            return;
        }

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
                        FontSize = _activeFontSize,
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
                    _editingTextAnnotation.FontSize = _activeFontSize;
                    MarkDirty();
                }
            }

            _editingTextAnnotation = null;
            _isNewInlineText = false;
            RedrawAll();
            UpdateToolbarState();
            SyncPropertyControlsFromContext();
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
        SyncPropertyControlsFromContext();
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
                return DragMode.ArrowStartHandle;
            if (AnnotationGeometryHelper.Distance(pt.X, pt.Y, arrow.EndX, arrow.EndY) <= hitRadius)
                return DragMode.ArrowEndHandle;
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
        ApplyCropViewport();
        RedrawAll();
        UpdateToolbarState();
        SyncPropertyControlsFromContext();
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
        ApplyCropViewport();
        RedrawAll();
        UpdateToolbarState();
        SyncPropertyControlsFromContext();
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
            SyncPropertyControlsFromContext();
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

    private void OnCloseEditorClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async Task<bool> SaveNonDestructiveAsync(bool copyAfterSave)
    {
        CommitCustomSizeTextBox();
        CommitInlineTextIfOpen();
        if (_activeTool == EditorTool.Crop && _draftCropRect.Width >= 12 && _draftCropRect.Height >= 12)
        {
            CommitDraftCrop();
        }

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
            StatusSaveDot.Fill = new SolidColorBrush(Color.FromRgb(102, 187, 106));
            StatusSaveStateText.Text = copyAfterSave
                ? "Guardado y copiado"
                : "Guardado";
            StatusSaveStateText.Foreground = new SolidColorBrush(Color.FromRgb(129, 199, 132));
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

        if (IsInlineTextOpen || CustomSizeTextBox.IsKeyboardFocusWithin)
        {
            return;
        }

        if (_activeTool == EditorTool.Crop)
        {
            if (e.Key == Key.Enter)
            {
                CommitDraftCrop();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                SetActiveToolProgrammatically(EditorTool.Select);
                e.Handled = true;
                return;
            }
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
                case Key.C:
                    SetActiveToolProgrammatically(EditorTool.Crop);
                    e.Handled = true;
                    break;
                case Key.Escape:
                    _selectedId = null;
                    SetActiveToolProgrammatically(EditorTool.Select);
                    RedrawSelectionOverlay();
                    UpdateToolbarState();
                    SyncPropertyControlsFromContext();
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

        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        Point cursorInViewport = e.GetPosition(CanvasScrollViewer);
        Point cursorInHost = e.GetPosition(CropViewportHost);
        SetZoom(_zoom * factor, exitFitMode: true, anchorImagePoint: cursorInHost, anchorViewportPoint: cursorInViewport);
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
        var active = GetActiveDisplayBounds();
        if (active.Width <= 0 || active.Height <= 0)
        {
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double nativeDipW = active.Width / Math.Max(0.5, dpi.DpiScaleX);
        double nativeDipH = active.Height / Math.Max(0.5, dpi.DpiScaleY);

        double availW = Math.Max(200, CanvasScrollViewer.ViewportWidth - 48);
        double availH = Math.Max(160, CanvasScrollViewer.ViewportHeight - 48);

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
        var active = GetActiveDisplayBounds();
        if (active.Width <= 0 || active.Height <= 0)
        {
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double nativeDipW = active.Width / Math.Max(0.5, dpi.DpiScaleX);
        double nativeDipH = active.Height / Math.Max(0.5, dpi.DpiScaleY);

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

        if (Math.Abs(_zoom - 1.0) < 0.03)
        {
            _zoom = 1.0;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double effectiveScaleX = _zoom / Math.Max(0.5, dpi.DpiScaleX);
        double effectiveScaleY = _zoom / Math.Max(0.5, dpi.DpiScaleY);

        StageZoomTransform.ScaleX = effectiveScaleX;
        StageZoomTransform.ScaleY = effectiveScaleY;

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

    private void PushUndoSnapshot() => _undoRedo.PushUndoState(_document.Clone());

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

        bool inCropMode = _activeTool == EditorTool.Crop;
        bool hasSavedCrop = _document.CropRect.HasValue && !_document.CropRect.Value.IsEmpty;

        CropActionPanel.Visibility = (inCropMode || hasSavedCrop) ? Visibility.Visible : Visibility.Collapsed;
        ApplyCropButton.Visibility = inCropMode ? Visibility.Visible : Visibility.Collapsed;
        CancelCropButton.Visibility = inCropMode ? Visibility.Visible : Visibility.Collapsed;
        CropPreviewSizeText.Visibility = inCropMode ? Visibility.Visible : Visibility.Collapsed;
        ResetCropButton.Visibility = hasSavedCrop ? Visibility.Visible : Visibility.Collapsed;

        UpdateDimensionsStatusText();

        if (_hasUnsavedChanges)
        {
            StatusSaveDot.Fill = new SolidColorBrush(Color.FromRgb(255, 193, 7));
            StatusSaveStateText.Text = "Sin guardar";
            StatusSaveStateText.Foreground = new SolidColorBrush(Color.FromRgb(255, 213, 79));
        }
        else if (string.IsNullOrWhiteSpace(StatusSaveStateText.Text) || StatusSaveStateText.Text.Contains("Sin guardar"))
        {
            StatusSaveDot.Fill = new SolidColorBrush(Color.FromRgb(102, 187, 106));
            StatusSaveStateText.Text = "Guardado";
            StatusSaveStateText.Foreground = new SolidColorBrush(Color.FromRgb(129, 199, 132));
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
        return (0.299 * r + 0.587 * g + 0.114 * b) > 185;
    }

    private static bool IsDarkColor(string hex)
    {
        var (_, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(hex);
        return (0.299 * r + 0.587 * g + 0.114 * b) < 65;
    }
}
