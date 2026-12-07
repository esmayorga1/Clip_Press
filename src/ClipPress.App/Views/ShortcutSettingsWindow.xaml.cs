using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ClipPress.Core.Models;

namespace ClipPress.App.Views;

/// <summary>
/// Interactive modal allowing the user to record any custom capture shortcut
/// (defaulting to PrintScreen / Impr Pant).
/// </summary>
public partial class ShortcutSettingsWindow : Window
{
    private HotkeyBinding _pendingBinding;

    public HotkeyBinding SelectedBinding => _pendingBinding.Clone();

    public ShortcutSettingsWindow(HotkeyBinding currentBinding, string registrationStatus)
    {
        InitializeComponent();

        _pendingBinding = (currentBinding ?? HotkeyBinding.DefaultCapture).Clone();
        RegistrationModeText.Text = registrationStatus;
        StatusBadgeText.Text = registrationStatus.Contains("No disponible", StringComparison.OrdinalIgnoreCase)
            ? "Revisar"
            : "Activo";

        UpdatePreview();
        Loaded += (_, _) =>
        {
            RecorderSurface.Focus();
            Keyboard.Focus(RecorderSurface);
        };
    }

    private void OnRecorderSurfaceClick(object sender, MouseButtonEventArgs e)
    {
        RecorderSurface.Focus();
        Keyboard.Focus(RecorderSurface);
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
            return;
        }

        // Ignore lone modifier presses while the user is holding Ctrl/Shift/Alt/Win
        if (key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
        {
            return;
        }

        var mods = Keyboard.Modifiers;
        var candidate = new HotkeyBinding
        {
            VirtualKey = vk,
            Control = (mods & ModifierKeys.Control) != 0,
            Shift = (mods & ModifierKeys.Shift) != 0,
            Alt = (mods & ModifierKeys.Alt) != 0,
            Windows = (mods & ModifierKeys.Windows) != 0
        };

        e.Handled = true;

        if (!candidate.IsValid())
        {
            RecorderHintText.Text = "Usa Impr Pant, F1–F12, Insert o combina con Ctrl / Alt.";
            RecorderHintText.Foreground = new SolidColorBrush(Color.FromRgb(255, 193, 7));
            return;
        }

        _pendingBinding = candidate;
        RecorderHintText.Text = "✓ Atajo listo — pulsa 'Guardar atajo' para aplicarlo";
        RecorderHintText.Foreground = new SolidColorBrush(Color.FromRgb(129, 199, 132));
        UpdatePreview();
    }

    private void OnPresetPrintScreenClick(object sender, RoutedEventArgs e)
    {
        _pendingBinding = HotkeyBinding.DefaultCapture;
        RecorderHintText.Text = "✓ Tecla Impr Pant seleccionada (por defecto)";
        RecorderHintText.Foreground = new SolidColorBrush(Color.FromRgb(129, 199, 132));
        UpdatePreview();
    }

    private void OnPresetCtrlShiftSClick(object sender, RoutedEventArgs e)
    {
        _pendingBinding = new HotkeyBinding
        {
            VirtualKey = HotkeyBinding.VkS,
            Control = true,
            Shift = true
        };
        RecorderHintText.Text = "✓ Combinación Ctrl + Shift + S seleccionada";
        RecorderHintText.Foreground = new SolidColorBrush(Color.FromRgb(129, 199, 132));
        UpdatePreview();
    }

    private void OnPresetF9Click(object sender, RoutedEventArgs e)
    {
        _pendingBinding = new HotkeyBinding
        {
            VirtualKey = 0x78 // VK_F9
        };
        RecorderHintText.Text = "✓ Tecla F9 seleccionada";
        RecorderHintText.Foreground = new SolidColorBrush(Color.FromRgb(129, 199, 132));
        UpdatePreview();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!_pendingBinding.IsValid())
        {
            return;
        }

        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void UpdatePreview()
    {
        RecordedShortcutText.Text = _pendingBinding.ToDisplayLabel();
        SaveShortcutButton.IsEnabled = _pendingBinding.IsValid();
    }
}
