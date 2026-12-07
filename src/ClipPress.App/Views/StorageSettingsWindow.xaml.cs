using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipPress.App.Views;

/// <summary>
/// Modern dialog allowing the user to pick or restore the root destination folder
/// where all future ClipPress captures (classified by day) will be saved.
/// </summary>
public partial class StorageSettingsWindow : Window
{
    private readonly string _defaultDirectory;
    private bool _isUpdatingText;

    public string SelectedDirectory { get; private set; }
    public bool UseDefaultDirectory { get; private set; }

    public StorageSettingsWindow(string currentDirectory, string defaultDirectory)
    {
        InitializeComponent();

        _defaultDirectory = Path.GetFullPath(defaultDirectory);
        SelectedDirectory = string.IsNullOrWhiteSpace(currentDirectory)
            ? _defaultDirectory
            : Path.GetFullPath(currentDirectory);

        _isUpdatingText = true;
        PathTextBox.Text = SelectedDirectory;
        _isUpdatingText = false;

        RefreshPreviewState();
    }

    private void OnPathTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingText)
        {
            return;
        }

        RefreshPreviewState();
    }

    private void RefreshPreviewState()
    {
        string raw = (PathTextBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            SetValidationError("Escribe o selecciona una carpeta válida.");
            return;
        }

        string normalized;
        try
        {
            if (!Path.IsPathRooted(raw))
            {
                SetValidationError("La ruta debe ser una ruta completa (por ejemplo: D:\\MisCapturas).");
                return;
            }

            normalized = Path.GetFullPath(raw);
        }
        catch (Exception ex)
        {
            SetValidationError($"Ruta inválida: {ex.Message}");
            return;
        }

        bool isDefault = string.Equals(
            normalized.TrimEnd('\\'),
            _defaultDirectory.TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase);

        UseDefaultDirectory = isDefault;
        SelectedDirectory = normalized;
        SaveFolderButton.IsEnabled = true;
        RestoreDefaultButton.IsEnabled = !isDefault;

        if (isDefault)
        {
            ModeBadgeText.Text = "Predeterminada";
            ModeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(129, 199, 132));
            ModeBadgeBorder.Background = new SolidColorBrush(Color.FromArgb(36, 102, 187, 106));
            ModeBadgeBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(85, 102, 187, 106));
        }
        else
        {
            ModeBadgeText.Text = "Personalizada";
            ModeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(144, 202, 249));
            ModeBadgeBorder.Background = new SolidColorBrush(Color.FromArgb(40, 66, 165, 245));
            ModeBadgeBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 66, 165, 245));
        }

        string today = DateTime.Now.ToString("yyyy-MM-dd");
        ValidationMessageText.Text = Directory.Exists(normalized)
            ? $"Las capturas nuevas se guardarán en subcarpetas diarias (por ejemplo: {today}\\ClipPress_*.png)."
            : $"La carpeta se creará automáticamente al guardar y organizará tus imágenes por día ({today}).";
        ValidationMessageText.Foreground = new SolidColorBrush(Color.FromRgb(184, 196, 216));
        ExampleDayPathText.Text = $"Ejemplo: ...\\{today}\\ClipPress_*.png";
    }

    private void SetValidationError(string message)
    {
        SaveFolderButton.IsEnabled = false;
        ValidationMessageText.Text = message;
        ValidationMessageText.Foreground = new SolidColorBrush(Color.FromRgb(239, 130, 128));
        ExampleDayPathText.Text = string.Empty;
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Selecciona la carpeta donde ClipPress guardará tus capturas",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };

        string current = (PathTextBox.Text ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
            dialog.SelectedPath = current;
        }
        else if (Directory.Exists(_defaultDirectory))
        {
            dialog.InitialDirectory = _defaultDirectory;
        }

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK
            && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            PathTextBox.Text = dialog.SelectedPath;
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        string path = (PathTextBox.Text ?? string.Empty).Trim();
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(_defaultDirectory))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _defaultDirectory,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            SetValidationError($"No se pudo abrir la carpeta: {ex.Message}");
        }
    }

    private void OnRestoreDefaultClick(object sender, RoutedEventArgs e)
    {
        PathTextBox.Text = _defaultDirectory;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        RefreshPreviewState();
        if (!SaveFolderButton.IsEnabled)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(SelectedDirectory);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            SetValidationError($"No se puede usar esa carpeta: {ex.Message}");
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
    }
}
