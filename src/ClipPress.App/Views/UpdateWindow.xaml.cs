using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;

namespace ClipPress.App.Views;

/// <summary>
/// Modern Fluent dialog for checking GitHub Releases, viewing release notes,
/// and triggering one-click automatic download, SHA-256 verification, and restart.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly IAppUpdateService _updateService;
    private AppUpdateInfo? _latestInfo;
    private CancellationTokenSource? _activeCts;
    private bool _isBusy;

    public bool UpdateLaunched { get; private set; }
    public AppUpdateInfo? LatestCheckedInfo => _latestInfo;

    public UpdateWindow(IAppUpdateService updateService, AppUpdateInfo? initialInfo = null)
    {
        InitializeComponent();

        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _latestInfo = initialInfo;

        CurrentVersionText.Text = $"v{_updateService.CurrentVersion}";
        InstallPathText.Text = _updateService.InstallDirectory;
        InstallPathText.ToolTip = _updateService.InstallDirectory;

        Loaded += OnLoaded;
        Closing += OnWindowClosing;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_latestInfo is not null)
        {
            ApplyUpdateInfoUi(_latestInfo);
            return;
        }

        await RunCheckAsync();
    }

    private async void OnCheckAgainClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        await RunCheckAsync();
    }

    private async Task RunCheckAsync()
    {
        SetBusyState(true, isDownloading: false);
        SetBadge("Comprobando...", Color.FromRgb(144, 202, 249), Color.FromArgb(36, 66, 165, 245), Color.FromArgb(85, 66, 165, 245));
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressStageText.Text = $"Consultando github.com/{_updateService.RepositoryOwner}/{_updateService.RepositoryName}...";
        ProgressPercentText.Text = string.Empty;
        DownloadProgressBar.IsIndeterminate = true;
        InstallUpdateButton.IsEnabled = false;

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync(_activeCts.Token);
            if (!result.Success || result.UpdateInfo is null)
            {
                _latestInfo = null;
                LatestVersionText.Text = "—";
                LatestVersionText.Foreground = new SolidColorBrush(Color.FromRgb(149, 160, 179));
                PackageMetaText.Text = "—";
                PublishedDateText.Text = string.Empty;
                ReleaseNotesText.Text = result.Message;
                SubtitleText.Text = result.Message;
                SetBadge("Sin resultados", Color.FromRgb(239, 154, 154), Color.FromArgb(36, 229, 57, 53), Color.FromArgb(85, 229, 57, 53));
                return;
            }

            _latestInfo = result.UpdateInfo;
            ApplyUpdateInfoUi(_latestInfo);
        }
        finally
        {
            DownloadProgressBar.IsIndeterminate = false;
            ProgressPanel.Visibility = Visibility.Collapsed;
            SetBusyState(false, isDownloading: false);
        }
    }

    private void ApplyUpdateInfoUi(AppUpdateInfo info)
    {
        LatestVersionText.Text = string.IsNullOrWhiteSpace(info.LatestVersion) ? "—" : $"v{info.LatestVersion}";
        PackageMetaText.Text = info.AssetSizeBytes.HasValue
            ? FormatBytes(info.AssetSizeBytes.Value)
            : (string.IsNullOrWhiteSpace(info.AssetName) ? "Sin ZIP x64" : "ZIP x64");

        PublishedDateText.Text = info.PublishedAtUtc.HasValue
            ? info.PublishedAtUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture)
            : string.Empty;

        if (info.IsUpdateAvailable)
        {
            LatestVersionText.Foreground = new SolidColorBrush(Color.FromRgb(102, 217, 138));
            SetBadge(
                $"v{info.LatestVersion} disponible",
                Color.FromRgb(102, 217, 138),
                Color.FromArgb(38, 74, 222, 128),
                Color.FromArgb(95, 74, 222, 128));

            SubtitleText.Text = info.CanAutoInstall
                ? "Hay una nueva versión lista. Pulsa «Actualizar ahora» para descargar, verificar y reiniciar ClipPress automáticamente."
                : "Se detectó una nueva versión en GitHub, pero el release no adjunta un paquete ZIP Windows x64 descargable.";

            ReleaseNotesText.Text = string.IsNullOrWhiteSpace(info.ReleaseNotes)
                ? $"Nueva versión {info.ReleaseName} lista para instalar."
                : info.ReleaseNotes.Trim();

            InstallUpdateButton.IsEnabled = info.CanAutoInstall;
        }
        else
        {
            LatestVersionText.Foreground = new SolidColorBrush(Color.FromRgb(144, 202, 249));
            SetBadge(
                "Al día",
                Color.FromRgb(129, 199, 132),
                Color.FromArgb(36, 102, 187, 106),
                Color.FromArgb(85, 102, 187, 106));

            SubtitleText.Text = $"Ya estás usando la versión más reciente de ClipPress (v{_updateService.CurrentVersion}).";
            ReleaseNotesText.Text = string.IsNullOrWhiteSpace(info.ReleaseNotes)
                ? "No hay actualizaciones pendientes en este momento."
                : info.ReleaseNotes.Trim();

            InstallUpdateButton.IsEnabled = false;
        }
    }

    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _latestInfo is null || !_latestInfo.CanAutoInstall)
        {
            return;
        }

        SetBusyState(true, isDownloading: true);
        SetBadge("Actualizando...", Color.FromRgb(255, 213, 79), Color.FromArgb(38, 255, 193, 7), Color.FromArgb(95, 255, 193, 7));
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadProgressBar.IsIndeterminate = false;
        DownloadProgressBar.Value = 0;
        ProgressStageText.Text = "Iniciando descarga...";
        ProgressPercentText.Text = "0%";

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        var progress = new Progress<UpdateDownloadProgress>(snapshot =>
        {
            ProgressStageText.Text = snapshot.Stage;
            if (snapshot.Percentage.HasValue)
            {
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = snapshot.Percentage.Value;

                ProgressPercentText.Text = snapshot.TotalBytes.HasValue && snapshot.TotalBytes.Value > 1024
                    ? $"{FormatBytes(snapshot.BytesDownloaded)} / {FormatBytes(snapshot.TotalBytes.Value)} ({snapshot.Percentage.Value:0}%)"
                    : $"{snapshot.Percentage.Value:0}%";
            }
            else
            {
                DownloadProgressBar.IsIndeterminate = true;
                ProgressPercentText.Text = snapshot.BytesDownloaded > 0
                    ? FormatBytes(snapshot.BytesDownloaded)
                    : string.Empty;
            }
        });

        try
        {
            UpdateApplyResult result = await _updateService.DownloadAndLaunchUpdateAsync(
                _latestInfo,
                progress,
                _activeCts.Token);

            if (result.Success)
            {
                UpdateLaunched = true;
                ProgressStageText.Text = result.Message;
                ProgressPercentText.Text = "100%";
                DownloadProgressBar.Value = 100;
                DialogResult = true;
                Close();
                return;
            }

            SetBadge("Error", Color.FromRgb(239, 154, 154), Color.FromArgb(36, 229, 57, 53), Color.FromArgb(85, 229, 57, 53));
            SubtitleText.Text = result.Message;
            ProgressPanel.Visibility = Visibility.Collapsed;
            SetBusyState(false, isDownloading: false);
            InstallUpdateButton.IsEnabled = _latestInfo?.CanAutoInstall == true;
        }
        catch (Exception ex)
        {
            SetBadge("Error", Color.FromRgb(239, 154, 154), Color.FromArgb(36, 229, 57, 53), Color.FromArgb(85, 229, 57, 53));
            SubtitleText.Text = $"No se pudo completar la actualización: {ex.Message}";
            ProgressPanel.Visibility = Visibility.Collapsed;
            SetBusyState(false, isDownloading: false);
            InstallUpdateButton.IsEnabled = _latestInfo?.CanAutoInstall == true;
        }
    }

    private void OnOpenGitHubClick(object sender, RoutedEventArgs e)
    {
        string url = !string.IsNullOrWhiteSpace(_latestInfo?.ReleasePageUrl)
            ? _latestInfo.ReleasePageUrl
            : $"https://github.com/{_updateService.RepositoryOwner}/{_updateService.RepositoryName}/releases";

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SubtitleText.Text = $"No se pudo abrir el navegador: {ex.Message}";
        }
    }

    private void OnCloseOrCancelClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            _activeCts?.Cancel();
            ProgressStageText.Text = "Cancelando...";
            return;
        }

        DialogResult = false;
        Close();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isBusy && !UpdateLaunched)
        {
            _activeCts?.Cancel();
        }

        _activeCts?.Dispose();
        _activeCts = null;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_isBusy)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
    }

    private void SetBusyState(bool busy, bool isDownloading)
    {
        _isBusy = busy;
        CheckAgainButton.IsEnabled = !busy;
        InstallUpdateButton.IsEnabled = !busy && _latestInfo?.CanAutoInstall == true;
        CloseOrCancelButton.Content = busy && isDownloading ? "Cancelar" : "Cerrar";
    }

    private void SetBadge(string text, Color foreground, Color background, Color border)
    {
        StatusBadgeText.Text = text;
        StatusBadgeText.Foreground = new SolidColorBrush(foreground);
        StatusBadgeBorder.Background = new SolidColorBrush(background);
        StatusBadgeBorder.BorderBrush = new SolidColorBrush(border);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.1} MB";
    }
}
