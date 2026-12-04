using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Infrastructure.Clipboard;
using Microsoft.Win32;

namespace ClipPress.App.Views;

/// <summary>
/// Bottom persistent capture history dock allowing instant recovery, non-destructive re-editing,
/// individual or group selection, dual-format Ctrl+C copying, and drag-and-drop to folders/Drive.
/// </summary>
public partial class HistoryDockWindow : Window
{
    private const string DefaultHintText =
        "Clic: seleccionar   •   Checkbox / Ctrl+Clic: selección grupal   •   Doble clic: editar   •   Ctrl+C: copiar para Word, carpeta o Drive";

    private readonly ICaptureRepository _repository;
    private readonly SmartClipboardService _clipboardService;
    private readonly DispatcherTimer _feedbackResetTimer;

    private readonly List<CaptureItem> _items = new();
    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CardVisualRefs> _cardVisuals = new(StringComparer.Ordinal);

    private int _lastClickedIndex = -1;
    private Point _dragOrigin;
    private bool _dragArmed;
    private string? _dragCandidateId;

    public event EventHandler? CaptureRequested;
    public event EventHandler<CaptureItem>? EditCaptureRequested;

    public HistoryDockWindow(ICaptureRepository repository, SmartClipboardService clipboardService)
    {
        InitializeComponent();

        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));

        _feedbackResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _feedbackResetTimer.Tick += (_, _) =>
        {
            _feedbackResetTimer.Stop();
            ResetFeedbackText();
        };

        Loaded += (_, _) => PositionAtBottomCenter();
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

        PositionAtBottomCenter();
        Show();
        Activate();
        await RefreshCapturesAsync();
    }

    public async Task ShowAndRefreshAsync(string? highlightCaptureId = null)
    {
        PositionAtBottomCenter();
        if (!IsVisible)
        {
            Show();
        }

        Activate();
        await RefreshCapturesAsync(highlightCaptureId);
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
            // Keep existing selection only for captures that still exist
            var validIds = new HashSet<string>(_items.Select(i => i.Id), StringComparer.Ordinal);
            _selectedIds.RemoveWhere(id => !validIds.Contains(id));
        }

        RebuildCaptureCards();
        UpdateSelectionUi();
    }

    private void PositionAtBottomCenter()
    {
        Rect workArea = SystemParameters.WorkArea;
        double targetWidth = Math.Clamp(workArea.Width * 0.84, 720, 1460);
        Width = Math.Min(targetWidth, workArea.Width - 16);
        Left = workArea.Left + (workArea.Width - Width) / 2.0;
        Top = workArea.Bottom - Height;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _ = Dispatcher.BeginInvoke(new Action(PositionAtBottomCenter));
    }

    private void RebuildCaptureCards()
    {
        CapturesStripPanel.Children.Clear();
        _cardVisuals.Clear();

        EmptyStatePanel.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            int index = i;
            var card = BuildCaptureCard(item, index, out var refs);
            _cardVisuals[item.Id] = refs;
            CapturesStripPanel.Children.Add(card);
        }
    }

    private Border BuildCaptureCard(CaptureItem item, int index, out CardVisualRefs refs)
    {
        var cardBorder = new Border
        {
            Width = 172,
            Height = 148,
            Margin = new Thickness(5, 4, 5, 4),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(32, 37, 47)),
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
            Cursor = Cursors.Hand,
            Tag = item.Id
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });

        // Thumbnail preview area
        var thumbHost = new Grid
        {
            Margin = new Thickness(5, 5, 5, 3),
            ClipToBounds = true
        };

        var thumbBg = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromRgb(18, 21, 27)),
            ClipToBounds = true
        };

        var thumbImg = new Image
        {
            Stretch = Stretch.Uniform,
            Source = LoadImageSafe(File.Exists(item.ThumbnailPath) ? item.ThumbnailPath : item.RenderedImagePath),
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(thumbImg, BitmapScalingMode.HighQuality);
        thumbBg.Child = thumbImg;
        thumbHost.Children.Add(thumbBg);

        // Top-left selection checkbox (easy one-handed multi-select!)
        var checkBox = new CheckBox
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(5, 5, 0, 0),
            IsChecked = _selectedIds.Contains(item.Id),
            Focusable = false,
            ToolTip = "Incluir en selección grupal"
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

        // Top-right annotation count badge (when capture has editable layers)
        if (item.AnnotationCount > 0)
        {
            var annBadge = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 5, 5, 0),
                Background = new SolidColorBrush(Color.FromArgb(220, 229, 57, 53)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = $"✎ {item.AnnotationCount}",
                    Foreground = Brushes.White,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 10,
                    FontWeight = FontWeights.Bold
                }
            };
            thumbHost.Children.Add(annBadge);
        }

        Grid.SetRow(thumbHost, 0);
        grid.Children.Add(thumbHost);

        // Metadata footer
        var footer = new StackPanel
        {
            Margin = new Thickness(8, 2, 8, 4),
            VerticalAlignment = VerticalAlignment.Center
        };

        string title = string.IsNullOrWhiteSpace(item.SourceWindowTitle)
            ? item.ExportFileName
            : item.SourceWindowTitle;

        footer.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = new SolidColorBrush(Color.FromRgb(240, 243, 248)),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        string localTime = item.CreatedAtUtc.ToLocalTime().ToString("dd/MM HH:mm");
        footer.Children.Add(new TextBlock
        {
            Text = $"{localTime}  •  {item.Width}×{item.Height}",
            Foreground = new SolidColorBrush(Color.FromRgb(154, 164, 181)),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10
        });

        Grid.SetRow(footer, 1);
        grid.Children.Add(footer);

        cardBorder.Child = grid;

        // Interactions: click, Ctrl+Click, Shift+Click, Double-Click, Drag-Drop
        cardBorder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount >= 2)
            {
                _dragArmed = false;
                EditCaptureRequested?.Invoke(this, item);
                e.Handled = true;
                return;
            }

            HandleCardSelectionClick(item.Id, index);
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
            if (Math.Abs(current.X - _dragOrigin.X) >= SystemParameters.MinimumHorizontalDragDistance + 4
                || Math.Abs(current.Y - _dragOrigin.Y) >= SystemParameters.MinimumVerticalDragDistance + 4)
            {
                _dragArmed = false;
                StartDragDropForSelection(_dragCandidateId);
            }
        };

        cardBorder.MouseLeftButtonUp += (_, _) => _dragArmed = false;

        cardBorder.ContextMenu = BuildCardContextMenu(item);

        refs = new CardVisualRefs(cardBorder, checkBox);
        return cardBorder;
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
        menu.Items.Add(new Separator());
        menu.Items.Add(deleteItem);
        return menu;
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
            DragDrop.DoDragDrop(this, dataObject, DragDropEffects.Copy);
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
            refs.CheckBox.IsChecked = isSelected;
            refs.CardBorder.BorderBrush = isSelected
                ? new SolidColorBrush(Color.FromRgb(229, 57, 53))
                : new SolidColorBrush(Color.FromArgb(35, 255, 255, 255));
            refs.CardBorder.Background = isSelected
                ? new SolidColorBrush(Color.FromRgb(47, 34, 38))
                : new SolidColorBrush(Color.FromRgb(32, 37, 47));
        }

        int total = _items.Count;
        int sel = _selectedIds.Count;

        CountBadgeText.Text = sel > 0
            ? $"{sel} de {total} selec."
            : (total == 1 ? "1 captura" : $"{total} capturas");

        CopyButton.IsEnabled = sel > 0;
        CopyButton.Content = sel > 1
            ? $"Copiar grupo ({sel})"
            : "Copiar (Ctrl+C)";

        EditButton.IsEnabled = sel == 1;
        DeleteButton.IsEnabled = sel > 0;
        SelectAllButton.IsEnabled = total > 0;
        SelectAllButton.Content = (total > 0 && sel == total) ? "Deselec." : "Sel. todo";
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
                ShowFeedback(
                    "✓ 1 captura copiada — Pega con Ctrl+V en Word (imagen) o en Drive / carpeta (archivo .png)");
            }
            else
            {
                _clipboardService.CopyMultipleCaptures(selected);
                ShowFeedback(
                    $"✓ {selected.Count} capturas copiadas como grupo — Pega con Ctrl+V en Google Drive o cualquier carpeta");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"Error al copiar al portapapeles: {ex.Message}", isError: true);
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
                $"¿Eliminar las {selected.Count} capturas seleccionadas de la bandeja?",
                "ClipPress — Eliminar capturas",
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
        FeedbackStatusText.Foreground = isError
            ? new SolidColorBrush(Color.FromRgb(239, 83, 80))
            : new SolidColorBrush(Color.FromRgb(102, 187, 106));
        _feedbackResetTimer.Stop();
        _feedbackResetTimer.Start();
    }

    private void ResetFeedbackText()
    {
        FeedbackStatusText.Text = DefaultHintText;
        FeedbackStatusText.Foreground = new SolidColorBrush(Color.FromRgb(166, 175, 191));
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

    private async void OnDeleteSelectedClick(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private void OnHideClick(object sender, RoutedEventArgs e) => Hide();

    private void OnStripPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        double targetOffset = ThumbScrollViewer.HorizontalOffset - (e.Delta * 0.75);
        ThumbScrollViewer.ScrollToHorizontalOffset(Math.Max(0, targetOffset));
        e.Handled = true;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        if (ctrl && e.Key == Key.C)
        {
            CopySelectedToClipboard();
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

    private static BitmapImage? LoadImageSafe(string path)
    {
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

    private sealed record CardVisualRefs(Border CardBorder, CheckBox CheckBox);
}
