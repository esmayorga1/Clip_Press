using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Clipboard;
using ClipPress.Infrastructure.Storage;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace ClipPress.App.Views;

/// <summary>
/// Compact modern 3×3 corner popup tray allowing instant visual scanning, sharp previews,
/// one-click Copy/Edit hover actions, non-destructive re-editing, group selection,
/// dual-format Ctrl+C copying, and drag-and-drop to folders/Drive.
/// </summary>
public partial class HistoryDockWindow : Window
{
    private const double DefaultTrayWidth = 660;
    private const double DefaultTrayHeight = 556;
    private const string InternalDragFormat = "ClipPress.InternalDrag";
    private const string DefaultHintText = "Arrastra imágenes aquí o Ctrl+V  •  Hover: Copiar / Editar  •  Ctrl+C: copiar";

    private static readonly SolidColorBrush CardRestingBg = CreateFrozenBrush(Color.FromRgb(22, 27, 38));
    private static readonly SolidColorBrush CardHoverBg = CreateFrozenBrush(Color.FromRgb(30, 37, 52));
    private static readonly SolidColorBrush CardSelectedBg = CreateFrozenBrush(Color.FromRgb(46, 28, 34));
    private static readonly SolidColorBrush CardRestingBorder = CreateFrozenBrush(Color.FromArgb(30, 255, 255, 255));
    private static readonly SolidColorBrush CardHoverBorder = CreateFrozenBrush(Color.FromArgb(75, 255, 255, 255));
    private static readonly SolidColorBrush CardSelectedBorder = CreateFrozenBrush(Color.FromRgb(229, 57, 53));
    private static readonly SolidColorBrush PreviewSurfaceBg = CreateFrozenBrush(Color.FromRgb(12, 16, 24));
    private static readonly SolidColorBrush PreviewInnerBorder = CreateFrozenBrush(Color.FromArgb(24, 255, 255, 255));
    private static readonly SolidColorBrush TextPrimaryBrush = CreateFrozenBrush(Color.FromRgb(242, 245, 250));
    private static readonly SolidColorBrush TextMutedBrush = CreateFrozenBrush(Color.FromRgb(149, 160, 179));
    private static readonly SolidColorBrush FeedbackOkBrush = CreateFrozenBrush(Color.FromRgb(102, 217, 138));
    private static readonly SolidColorBrush FeedbackErrorBrush = CreateFrozenBrush(Color.FromRgb(239, 83, 80));
    private static readonly SolidColorBrush HoverPillBg = CreateFrozenBrush(Color.FromArgb(228, 17, 21, 31));
    private static readonly SolidColorBrush HoverPillBorder = CreateFrozenBrush(Color.FromArgb(52, 255, 255, 255));
    private static readonly SolidColorBrush QuickCopyBg = CreateFrozenBrush(Color.FromRgb(229, 57, 53));
    private static readonly SolidColorBrush QuickCopyHoverBg = CreateFrozenBrush(Color.FromRgb(255, 82, 82));
    private static readonly SolidColorBrush QuickEditBg = CreateFrozenBrush(Color.FromArgb(40, 255, 255, 255));
    private static readonly SolidColorBrush QuickEditHoverBg = CreateFrozenBrush(Color.FromArgb(72, 255, 255, 255));
    private static readonly SolidColorBrush BadgeRedBg = CreateFrozenBrush(Color.FromArgb(230, 229, 57, 53));

    private static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

    private readonly ICaptureRepository _repository;
    private readonly SmartClipboardService _clipboardService;
    private readonly IImageImportService _imageImportService;
    private readonly DispatcherTimer _feedbackResetTimer;

    private readonly List<CaptureItem> _items = new();
    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CardVisualRefs> _cardVisuals = new(StringComparer.Ordinal);

    private bool _hasCustomPosition;
    private int _lastClickedIndex = -1;
    private Point _dragOrigin;
    private bool _dragArmed;
    private bool _isDraggingOut;
    private bool _isImporting;
    private string? _dragCandidateId;
    private string? _deferredSingleSelectId;
    private int _deferredSingleSelectIndex = -1;

    public event EventHandler? CaptureRequested;
    public event EventHandler<CaptureItem>? EditCaptureRequested;
    public event EventHandler? ConfigureStorageRequested;
    public event EventHandler? CheckUpdatesRequested;

    public HistoryDockWindow(
        ICaptureRepository repository,
        SmartClipboardService clipboardService,
        IImageImportService? imageImportService = null)
    {
        InitializeComponent();

        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _imageImportService = imageImportService ?? new ImageImportService(_repository);

        _feedbackResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _feedbackResetTimer.Tick += (_, _) =>
        {
            _feedbackResetTimer.Stop();
            ResetFeedbackText();
        };

        Loaded += (_, _) => PositionAtBottomRightCorner();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        Closed += (_, _) => SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }

    public async Task ToggleAsync()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        if (!_hasCustomPosition)
        {
            PositionAtBottomRightCorner();
        }

        Show();
        Activate();
        await RefreshCapturesAsync();
    }

    public void SetCaptureShortcutLabel(string captureShortcut)
    {
        if (string.IsNullOrWhiteSpace(captureShortcut))
        {
            return;
        }

        NewCaptureButton.ToolTip = $"Nueva captura ({captureShortcut})";
        EmptyStateHintText.Text = $"Pulsa + Capturar ({captureShortcut}), arrastra imágenes aquí o pega con Ctrl+V.";
    }

    public void SetUpdateStatus(AppUpdateInfo? updateInfo, string currentVersion)
    {
        if (updateInfo is not null && updateInfo.IsUpdateAvailable)
        {
            UpdateButton.Style = (Style)FindResource("UpdateReadyButtonStyle");
            UpdateButtonText.Text = $"v{updateInfo.LatestVersion}";
            UpdateBadgeDot.Visibility = Visibility.Visible;
            UpdateButton.ToolTip = $"Nueva versión disponible (v{updateInfo.LatestVersion}). Haz clic para actualizar automáticamente.";
        }
        else
        {
            UpdateButton.Style = (Style)FindResource("SecondaryDockButtonStyle");
            UpdateButtonText.Text = "Actualizar";
            UpdateBadgeDot.Visibility = Visibility.Collapsed;
            UpdateButton.ToolTip = $"Buscar e instalar actualizaciones (versión instalada: v{currentVersion})";
        }
    }

    public async Task ShowAndRefreshAsync(string? highlightCaptureId = null, string? feedbackMessage = null)
    {
        if (!_hasCustomPosition)
        {
            PositionAtBottomRightCorner();
        }

        if (!IsVisible)
        {
            Show();
        }

        Activate();
        await RefreshCapturesAsync(highlightCaptureId);

        if (!string.IsNullOrWhiteSpace(highlightCaptureId))
        {
            ThumbScrollViewer.ScrollToTop();
        }

        if (!string.IsNullOrWhiteSpace(feedbackMessage))
        {
            ShowFeedback(feedbackMessage);
        }
    }

    public async Task RefreshCapturesAsync(string? selectOnlyId = null)
    {
        var loaded = await _repository.ListCapturesAsync();
        _items.Clear();
        _items.AddRange(loaded);

        if (!string.IsNullOrWhiteSpace(selectOnlyId) && _items.Any(i => i.Id == selectOnlyId))
        {
            _selectedIds.Clear();
            _selectedIds.Add(selectOnlyId);
        }
        else
        {
            var validIds = new HashSet<string>(_items.Select(i => i.Id), StringComparer.Ordinal);
            _selectedIds.RemoveWhere(id => !validIds.Contains(id));
        }

        RebuildCaptureCards();
        UpdateSelectionUi();
    }

    private void PositionAtBottomRightCorner()
    {
        Rect workArea = SystemParameters.WorkArea;
        Width = Math.Min(DefaultTrayWidth, Math.Max(460, workArea.Width - 24));
        Height = Math.Min(DefaultTrayHeight, Math.Max(360, workArea.Height - 24));
        Left = workArea.Right - Width - 8;
        Top = workArea.Bottom - Height - 6;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _hasCustomPosition = false;
        _ = Dispatcher.BeginInvoke(new Action(PositionAtBottomRightCorner));
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            _hasCustomPosition = true;
            DragMove();
        }
    }

    private void RebuildCaptureCards()
    {
        CapturesGridPanel.Children.Clear();
        _cardVisuals.Clear();

        EmptyStatePanel.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            int index = i;
            var card = BuildCaptureCard(item, index, out var refs);
            _cardVisuals[item.Id] = refs;
            CapturesGridPanel.Children.Add(card);
        }
    }

    private Border BuildCaptureCard(CaptureItem item, int index, out CardVisualRefs refs)
    {
        string title = string.IsNullOrWhiteSpace(item.SourceWindowTitle)
            ? item.ExportFileName
            : item.SourceWindowTitle;
        string localTime = item.CreatedAtUtc.ToLocalTime().ToString("HH:mm");
        string localDate = item.CreatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

        var cardBorder = new Border
        {
            Height = 132,
            Margin = new Thickness(4),
            CornerRadius = new CornerRadius(10),
            Background = CardRestingBg,
            BorderThickness = new Thickness(1.5),
            BorderBrush = CardRestingBorder,
            Cursor = Cursors.Hand,
            Tag = item.Id,
            ToolTip = $"{title}\n{item.Width}×{item.Height} px  •  {localDate}"
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(27) });

        // Crisp high-DPI preview area
        var thumbHost = new Grid
        {
            Margin = new Thickness(5, 5, 5, 2),
            ClipToBounds = true
        };

        var thumbBg = new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = PreviewSurfaceBg,
            BorderBrush = PreviewInnerBorder,
            BorderThickness = new Thickness(1),
            ClipToBounds = true
        };

        var thumbImg = new Image
        {
            Stretch = Stretch.Uniform,
            Source = LoadSharpThumbnailSafe(item),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        RenderOptions.SetBitmapScalingMode(thumbImg, BitmapScalingMode.Fant);
        thumbBg.Child = thumbImg;
        thumbHost.Children.Add(thumbBg);

        // Clean top-left group checkbox (shown on hover or when selected)
        var checkBox = new CheckBox
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(5, 5, 0, 0),
            IsChecked = _selectedIds.Contains(item.Id),
            Focusable = false,
            ToolTip = "Incluir en selección grupal",
            Opacity = _selectedIds.Contains(item.Id) ? 1.0 : 0.0
        };
        checkBox.Click += (_, e) =>
        {
            if (checkBox.IsChecked == true)
            {
                _selectedIds.Add(item.Id);
            }
            else
            {
                _selectedIds.Remove(item.Id);
            }

            _lastClickedIndex = index;
            UpdateSelectionUi();
            e.Handled = true;
        };
        thumbHost.Children.Add(checkBox);

        // Annotation counter badge
        if (item.AnnotationCount > 0)
        {
            var annBadge = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 5, 5, 0),
                Background = BadgeRedBg,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = $"✎ {item.AnnotationCount}",
                    Foreground = Brushes.White,
                    FontFamily = UiFont,
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold
                }
            };
            thumbHost.Children.Add(annBadge);
        }

        // Hover quick-action pill (1-click Copy or Edit directly on any card)
        var hoverActionsBar = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 5, 5),
            Background = HoverPillBg,
            BorderBrush = HoverPillBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3),
            Visibility = Visibility.Collapsed
        };

        var hoverStack = new StackPanel { Orientation = Orientation.Horizontal };

        var quickCopyBtn = BuildQuickCardActionButton(
            "Copiar",
            QuickCopyBg,
            QuickCopyHoverBg,
            "Copiar esta captura ahora (Word / Carpeta / Drive)",
            () => CopySingleItemDirect(item));

        var quickEditBtn = BuildQuickCardActionButton(
            "Editar",
            QuickEditBg,
            QuickEditHoverBg,
            "Abrir en Editor Studio",
            () => EditCaptureRequested?.Invoke(this, item));
        quickEditBtn.Margin = new Thickness(3, 0, 0, 0);

        hoverStack.Children.Add(quickCopyBtn);
        hoverStack.Children.Add(quickEditBtn);
        hoverActionsBar.Child = hoverStack;
        thumbHost.Children.Add(hoverActionsBar);

        Grid.SetRow(thumbHost, 0);
        grid.Children.Add(thumbHost);

        // Clean single-line footer: Title on left, HH:mm timestamp on right
        var footer = new DockPanel
        {
            Margin = new Thickness(7, 0, 7, 3),
            VerticalAlignment = VerticalAlignment.Center,
            LastChildFill = true
        };

        var timeBlock = new TextBlock
        {
            Text = localTime,
            Foreground = TextMutedBrush,
            FontFamily = MonoFont,
            FontSize = 9.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        DockPanel.SetDock(timeBlock, Dock.Right);
        footer.Children.Add(timeBlock);

        footer.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = TextPrimaryBrush,
            FontFamily = UiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        Grid.SetRow(footer, 1);
        grid.Children.Add(footer);

        cardBorder.Child = grid;

        var localRefs = new CardVisualRefs(cardBorder, checkBox, hoverActionsBar);

        cardBorder.MouseEnter += (_, _) =>
        {
            bool isSelected = _selectedIds.Contains(item.Id);
            hoverActionsBar.Visibility = Visibility.Visible;
            checkBox.Opacity = 1.0;
            if (!isSelected)
            {
                cardBorder.Background = CardHoverBg;
                cardBorder.BorderBrush = CardHoverBorder;
            }
        };

        cardBorder.MouseLeave += (_, _) =>
        {
            bool isSelected = _selectedIds.Contains(item.Id);
            hoverActionsBar.Visibility = Visibility.Collapsed;
            checkBox.Opacity = isSelected ? 1.0 : 0.0;
            cardBorder.Background = isSelected ? CardSelectedBg : CardRestingBg;
            cardBorder.BorderBrush = isSelected ? CardSelectedBorder : CardRestingBorder;
        };

        cardBorder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount >= 2)
            {
                _dragArmed = false;
                _deferredSingleSelectId = null;
                EditCaptureRequested?.Invoke(this, item);
                e.Handled = true;
                return;
            }

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

            // Preserve multi-selection when pressing on an already-selected card so the user
            // can drag all selected captures together to OneDrive, Google Drive, or a folder.
            if (!ctrl && !shift && _selectedIds.Count > 1 && _selectedIds.Contains(item.Id))
            {
                _deferredSingleSelectId = item.Id;
                _deferredSingleSelectIndex = index;
            }
            else
            {
                _deferredSingleSelectId = null;
                HandleCardSelectionClick(item.Id, index);
            }

            _dragOrigin = e.GetPosition(this);
            _dragArmed = true;
            _dragCandidateId = item.Id;
        };

        cardBorder.MouseMove += (_, e) =>
        {
            if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            Point current = e.GetPosition(this);
            if (Math.Abs(current.X - _dragOrigin.X) >= SystemParameters.MinimumHorizontalDragDistance + 3
                || Math.Abs(current.Y - _dragOrigin.Y) >= SystemParameters.MinimumVerticalDragDistance + 3)
            {
                _dragArmed = false;
                _deferredSingleSelectId = null;
                StartDragDropForSelection(_dragCandidateId);
            }
        };

        cardBorder.MouseLeftButtonUp += (_, _) =>
        {
            _dragArmed = false;
            if (_deferredSingleSelectId == item.Id)
            {
                _deferredSingleSelectId = null;
                HandleCardSelectionClick(item.Id, _deferredSingleSelectIndex);
            }
        };
        cardBorder.ContextMenu = BuildCardContextMenu(item);

        refs = localRefs;
        return cardBorder;
    }

    private static Border BuildQuickCardActionButton(
        string label,
        Brush normalBg,
        Brush hoverBg,
        string tooltip,
        Action onClick)
    {
        var btn = new Border
        {
            Background = normalBg,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2.5, 7, 2.5),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Child = new TextBlock
            {
                Text = label,
                Foreground = Brushes.White,
                FontFamily = UiFont,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        btn.MouseEnter += (_, _) => btn.Background = hoverBg;
        btn.MouseLeave += (_, _) => btn.Background = normalBg;
        btn.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };

        return btn;
    }

    private void CopySingleItemDirect(CaptureItem item)
    {
        _selectedIds.Clear();
        _selectedIds.Add(item.Id);
        UpdateSelectionUi();
        CopySelectedToClipboard();
    }

    private ContextMenu BuildCardContextMenu(CaptureItem item)
    {
        var menu = new ContextMenu();

        var copyItem = new MenuItem { Header = "Copiar (Ctrl+C) — Word / Carpeta / Drive" };
        copyItem.Click += (_, _) =>
        {
            if (!_selectedIds.Contains(item.Id))
            {
                _selectedIds.Clear();
                _selectedIds.Add(item.Id);
                UpdateSelectionUi();
            }

            CopySelectedToClipboard();
        };

        var editItem = new MenuItem { Header = "Editar anotaciones..." };
        editItem.Click += (_, _) => EditCaptureRequested?.Invoke(this, item);

        var openDayFolderItem = new MenuItem { Header = "Mostrar en carpeta del día" };
        openDayFolderItem.Click += (_, _) => OpenCaptureInExplorer(item);

        var deleteItem = new MenuItem { Header = "Eliminar" };
        deleteItem.Click += async (_, _) =>
        {
            if (!_selectedIds.Contains(item.Id))
            {
                _selectedIds.Clear();
                _selectedIds.Add(item.Id);
                UpdateSelectionUi();
            }

            await DeleteSelectedAsync();
        };

        menu.Items.Add(copyItem);
        menu.Items.Add(editItem);
        menu.Items.Add(openDayFolderItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(deleteItem);
        return menu;
    }

    private void OpenCaptureInExplorer(CaptureItem? item)
    {
        try
        {
            if (item is not null && !string.IsNullOrWhiteSpace(item.RenderedImagePath) && File.Exists(item.RenderedImagePath))
            {
                Process.Start("explorer.exe", $"/select,\"{item.RenderedImagePath}\"");
            }
            else if (Directory.Exists(_repository.RootDirectory))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _repository.RootDirectory,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"No se pudo abrir la carpeta: {ex.Message}", isError: true);
        }
    }

    private void HandleCardSelectionClick(string captureId, int index)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (shift && _lastClickedIndex >= 0 && _lastClickedIndex < _items.Count)
        {
            int start = Math.Min(_lastClickedIndex, index);
            int end = Math.Max(_lastClickedIndex, index);
            if (!ctrl)
            {
                _selectedIds.Clear();
            }

            for (int i = start; i <= end; i++)
            {
                _selectedIds.Add(_items[i].Id);
            }
        }
        else if (ctrl)
        {
            if (!_selectedIds.Add(captureId))
            {
                _selectedIds.Remove(captureId);
            }

            _lastClickedIndex = index;
        }
        else
        {
            _selectedIds.Clear();
            _selectedIds.Add(captureId);
            _lastClickedIndex = index;
        }

        UpdateSelectionUi();
    }

    private void StartDragDropForSelection(string? fallbackId)
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0 && !string.IsNullOrWhiteSpace(fallbackId))
        {
            var single = _items.FirstOrDefault(i => i.Id == fallbackId);
            if (single is not null)
            {
                selected = new List<CaptureItem> { single };
            }
        }

        if (selected.Count == 0)
        {
            return;
        }

        try
        {
            var dataObject = _clipboardService.BuildGroupDataObject(selected);
            dataObject.SetData(InternalDragFormat, true);
            string dragLabel = selected.Count == 1
                ? "Arrastrando 1 archivo..."
                : $"Arrastrando {selected.Count} archivos a carpeta / OneDrive / Drive...";
            ShowFeedback(dragLabel);

            _isDraggingOut = true;
            DragDropEffects result;
            try
            {
                result = DragDrop.DoDragDrop(this, dataObject, DragDropEffects.Copy);
            }
            finally
            {
                _isDraggingOut = false;
            }

            if (result != DragDropEffects.None)
            {
                ShowFeedback(selected.Count == 1
                    ? "✓ 1 archivo enviado"
                    : $"✓ {selected.Count} archivos enviados");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"No se pudo arrastrar: {ex.Message}", isError: true);
        }
    }

    private void UpdateSelectionUi()
    {
        foreach (var item in _items)
        {
            if (!_cardVisuals.TryGetValue(item.Id, out var refs))
            {
                continue;
            }

            bool isSelected = _selectedIds.Contains(item.Id);
            bool isHovered = refs.CardBorder.IsMouseOver;

            refs.CheckBox.IsChecked = isSelected;
            refs.CheckBox.Opacity = (isSelected || isHovered) ? 1.0 : 0.0;

            if (isSelected)
            {
                refs.CardBorder.BorderBrush = CardSelectedBorder;
                refs.CardBorder.Background = CardSelectedBg;
            }
            else if (isHovered)
            {
                refs.CardBorder.BorderBrush = CardHoverBorder;
                refs.CardBorder.Background = CardHoverBg;
            }
            else
            {
                refs.CardBorder.BorderBrush = CardRestingBorder;
                refs.CardBorder.Background = CardRestingBg;
            }
        }

        int total = _items.Count;
        int sel = _selectedIds.Count;

        CountBadgeText.Text = sel > 0 ? $"{sel} / {total}" : total.ToString();

        CopyButton.IsEnabled = sel > 0;
        CopyButton.Content = sel > 1 ? $"Copiar ({sel})" : "Copiar";

        EditButton.IsEnabled = sel == 1;
        DeleteButton.IsEnabled = sel > 0;
        SelectAllButton.IsEnabled = total > 0;
        SelectAllButton.Content = (total > 0 && sel == total) ? "Ning." : "Todo";

        if (!_feedbackResetTimer.IsEnabled)
        {
            FeedbackStatusText.Text = sel > 1
                ? $"{sel} seleccionadas — arrastra cualquiera a OneDrive / carpeta o pulsa Ctrl+C"
                : DefaultHintText;
            FeedbackStatusText.Foreground = TextMutedBrush;
        }
    }

    private List<CaptureItem> GetSelectedItems() =>
        _items.Where(i => _selectedIds.Contains(i.Id)).ToList();

    private void CopySelectedToClipboard()
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0)
        {
            return;
        }

        try
        {
            if (selected.Count == 1)
            {
                _clipboardService.CopySingleCapture(selected[0]);
                ShowFeedback("✓ Copiada — Ctrl+V en Word, carpeta o Drive");
            }
            else
            {
                _clipboardService.CopyMultipleCaptures(selected);
                ShowFeedback($"✓ {selected.Count} copiadas — Ctrl+V en carpeta o Drive");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"Error al copiar: {ex.Message}", isError: true);
        }
    }

    private async Task DeleteSelectedAsync()
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0)
        {
            return;
        }

        if (selected.Count > 1)
        {
            var confirm = MessageBox.Show(
                this,
                $"¿Eliminar las {selected.Count} capturas seleccionadas?",
                "ClipPress — Eliminar",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        int deleted = 0;
        foreach (var item in selected)
        {
            if (await _repository.DeleteCaptureAsync(item.Id))
            {
                deleted++;
            }
        }

        _selectedIds.Clear();
        await RefreshCapturesAsync();
        ShowFeedback(deleted == 1 ? "Captura eliminada." : $"{deleted} capturas eliminadas.");
    }

    private void ShowFeedback(string message, bool isError = false)
    {
        FeedbackStatusText.Text = message;
        FeedbackStatusText.Foreground = isError ? FeedbackErrorBrush : FeedbackOkBrush;
        _feedbackResetTimer.Stop();
        _feedbackResetTimer.Start();
    }

    private void ResetFeedbackText()
    {
        FeedbackStatusText.Text = DefaultHintText;
        FeedbackStatusText.Foreground = TextMutedBrush;
    }

    private void OnNewCaptureClick(object sender, RoutedEventArgs e)
    {
        Hide();
        CaptureRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0)
        {
            return;
        }

        if (_selectedIds.Count == _items.Count)
        {
            _selectedIds.Clear();
        }
        else
        {
            foreach (var item in _items)
            {
                _selectedIds.Add(item.Id);
            }
        }

        UpdateSelectionUi();
    }

    private void OnEditSelectedClick(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedItems();
        if (selected.Count == 1)
        {
            EditCaptureRequested?.Invoke(this, selected[0]);
        }
    }

    private void OnCopySelectedClick(object sender, RoutedEventArgs e) => CopySelectedToClipboard();

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        var firstSelected = GetSelectedItems().FirstOrDefault();
        OpenCaptureInExplorer(firstSelected);
    }

    private void OnChangeFolderClick(object sender, RoutedEventArgs e) =>
        ConfigureStorageRequested?.Invoke(this, EventArgs.Empty);

    private async void OnImportImagesClick(object sender, RoutedEventArgs e) =>
        await PromptAndImportImagesAsync();

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e) =>
        CheckUpdatesRequested?.Invoke(this, EventArgs.Empty);

    public async Task<int> PromptAndImportImagesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Agregar imágenes a ClipPress",
            Filter = ImageImportRules.FileDialogFilter,
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(IsVisible ? this : null) != true || dialog.FileNames.Length == 0)
        {
            return 0;
        }

        return await ImportExternalFilesAsync(dialog.FileNames);
    }

    private void OnWindowDragEnter(object sender, DragEventArgs e) => HandleExternalDragPreview(e);

    private void OnWindowDragOver(object sender, DragEventArgs e) => HandleExternalDragPreview(e);

    private void OnWindowDragLeave(object sender, DragEventArgs e)
    {
        Point pos = e.GetPosition(this);
        if (pos.X <= 2 || pos.Y <= 2 || pos.X >= ActualWidth - 2 || pos.Y >= ActualHeight - 2)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnWindowDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;

        if (_isDraggingOut || e.Data.GetDataPresent(InternalDragFormat))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Handled = true;

        if (e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] droppedFiles)
        {
            var validImages = ImageImportRules.FilterSupportedImagePaths(droppedFiles);
            if (validImages.Count == 0)
            {
                ShowFeedback("Formato no soportado. Arrastra imágenes PNG, JPG, BMP, GIF, TIFF o WEBP.", isError: true);
                return;
            }

            await ImportExternalFilesAsync(validImages);
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.Bitmap)
            && e.Data.GetData(DataFormats.Bitmap) is BitmapSource droppedBitmap)
        {
            await ImportBitmapSourceAsync(droppedBitmap, "Imagen arrastrada");
        }
    }

    private void HandleExternalDragPreview(DragEventArgs e)
    {
        if (_isDraggingOut || e.Data.GetDataPresent(InternalDragFormat))
        {
            e.Effects = DragDropEffects.None;
            DropOverlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] droppedFiles)
        {
            var validImages = ImageImportRules.FilterSupportedImagePaths(droppedFiles);
            if (validImages.Count > 0)
            {
                DropOverlayTitleText.Text = validImages.Count == 1
                    ? "Suelta la imagen aquí"
                    : $"Suelta las {validImages.Count} imágenes aquí";
                DropOverlay.Visibility = Visibility.Visible;
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                return;
            }
        }
        else if (e.Data.GetDataPresent(DataFormats.Bitmap))
        {
            DropOverlayTitleText.Text = "Suelta la imagen aquí";
            DropOverlay.Visibility = Visibility.Visible;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            return;
        }

        DropOverlay.Visibility = Visibility.Collapsed;
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private async Task<int> ImportExternalFilesAsync(IEnumerable<string> filePaths)
    {
        if (_isImporting)
        {
            return 0;
        }

        var validPaths = ImageImportRules.FilterSupportedImagePaths(filePaths);
        if (validPaths.Count == 0)
        {
            ShowFeedback("No se encontraron imágenes compatibles (PNG, JPG, BMP, GIF, TIFF, WEBP).", isError: true);
            return 0;
        }

        _isImporting = true;
        try
        {
            ShowFeedback(validPaths.Count == 1
                ? "Importando imagen..."
                : $"Importando {validPaths.Count} imágenes...");

            var imported = await _imageImportService.ImportFromFilesAsync(validPaths);
            if (imported.Count == 0)
            {
                ShowFeedback("No se pudo importar ninguna imagen.", isError: true);
                return 0;
            }

            string latestId = imported[^1].Id;
            string message = imported.Count == 1
                ? "✓ Imagen agregada — doble clic o Editar para anotar"
                : $"✓ {imported.Count} imágenes agregadas — listas para editar";

            if (!IsVisible)
            {
                await ShowAndRefreshAsync(latestId, message);
            }
            else
            {
                await RefreshCapturesAsync(latestId);
                ThumbScrollViewer.ScrollToTop();
                ShowFeedback(message);
            }

            if (imported.Count > 1)
            {
                _selectedIds.Clear();
                foreach (var item in imported)
                {
                    _selectedIds.Add(item.Id);
                }
                UpdateSelectionUi();
            }

            return imported.Count;
        }
        catch (Exception ex)
        {
            ShowFeedback($"Error al importar: {ex.Message}", isError: true);
            return 0;
        }
        finally
        {
            _isImporting = false;
        }
    }

    private async Task ImportBitmapSourceAsync(BitmapSource bitmapSource, string title)
    {
        if (_isImporting)
        {
            return;
        }

        _isImporting = true;
        try
        {
            ShowFeedback("Importando imagen...");
            byte[] pngBytes = EncodeBitmapSourceToPng(bitmapSource);
            var imported = await _imageImportService.ImportFromBytesAsync(pngBytes, title);

            string message = "✓ Imagen pegada — doble clic o Editar para anotar";
            if (!IsVisible)
            {
                await ShowAndRefreshAsync(imported.Id, message);
            }
            else
            {
                await RefreshCapturesAsync(imported.Id);
                ThumbScrollViewer.ScrollToTop();
                ShowFeedback(message);
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"No se pudo pegar la imagen: {ex.Message}", isError: true);
        }
        finally
        {
            _isImporting = false;
        }
    }

    private async Task PasteFromClipboardAsync()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var dropped = Clipboard.GetFileDropList();
                var paths = dropped.Cast<string>().ToList();
                var validImages = ImageImportRules.FilterSupportedImagePaths(paths);
                if (validImages.Count > 0)
                {
                    await ImportExternalFilesAsync(validImages);
                    return;
                }
            }

            if (Clipboard.ContainsImage())
            {
                BitmapSource? image = Clipboard.GetImage();
                if (image is not null)
                {
                    await ImportBitmapSourceAsync(image, "Imagen pegada");
                    return;
                }
            }

            ShowFeedback("El portapapeles no contiene una imagen compatible.", isError: true);
        }
        catch (Exception ex)
        {
            ShowFeedback($"No se pudo leer el portapapeles: {ex.Message}", isError: true);
        }
    }

    private static byte[] EncodeBitmapSourceToPng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private async void OnDeleteSelectedClick(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private void OnHideClick(object sender, RoutedEventArgs e) => Hide();

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        if (ctrl && e.Key == Key.C)
        {
            CopySelectedToClipboard();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.V)
        {
            _ = PasteFromClipboardAsync();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.A)
        {
            foreach (var item in _items)
            {
                _selectedIds.Add(item.Id);
            }

            UpdateSelectionUi();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            var selected = GetSelectedItems();
            if (selected.Count == 1)
            {
                EditCaptureRequested?.Invoke(this, selected[0]);
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Delete)
        {
            _ = DeleteSelectedAsync();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_selectedIds.Count > 0)
            {
                _selectedIds.Clear();
                UpdateSelectionUi();
            }
            else
            {
                Hide();
            }

            e.Handled = true;
        }
    }

    /// <summary>
    /// Decodes a high-DPI sharp thumbnail directly from the full-resolution rendered PNG
    /// (falling back to thumb.png only if missing) so screenshots stay crystal-clear on HiDPI displays.
    /// </summary>
    private static BitmapImage? LoadSharpThumbnailSafe(CaptureItem item)
    {
        string path = !string.IsNullOrWhiteSpace(item.RenderedImagePath) && File.Exists(item.RenderedImagePath)
            ? item.RenderedImagePath
            : item.ThumbnailPath;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;

            // Decode at ~2.5× card preview resolution for crisp text/UI readability at 100%-200% DPI.
            if (item.Height > item.Width && item.Height > 360)
            {
                img.DecodePixelHeight = 360;
            }
            else if (item.Width > 540 || item.Width <= 0)
            {
                img.DecodePixelWidth = 540;
            }

            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed record CardVisualRefs(Border CardBorder, CheckBox CheckBox, Border HoverActionsBar);
}
