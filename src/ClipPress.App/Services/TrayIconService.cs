using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ClipPress.Core.Models;
using ClipPress.Infrastructure.Win32;

namespace ClipPress.App.Services;

/// <summary>
/// Manages the Windows system tray icon, context menu, and non-intrusive balloon notifications.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private readonly ToolStripMenuItem _captureItem;
    private readonly ToolStripMenuItem _editLastItem;
    private readonly ToolStripMenuItem _historyItem;
    private readonly ToolStripMenuItem _toggleTopDockItem;
    private readonly ToolStripMenuItem _checkUpdatesItem;
    private bool _disposed;

    public event EventHandler? CaptureRequested;
    public event EventHandler? ImportImagesRequested;
    public event EventHandler? EditLastCaptureRequested;
    public event EventHandler? HistoryRequested;
    public event EventHandler? OpenFolderRequested;
    public event EventHandler? ConfigureStorageRequested;
    public event EventHandler? ConfigureShortcutRequested;
    public event EventHandler? CheckUpdatesRequested;
    public event EventHandler<bool>? TopDockVisibilityChanged;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _trayIcon = CreateAppIcon();

        _captureItem = new ToolStripMenuItem("Capturar pantalla");
        _captureItem.Click += (_, _) => CaptureRequested?.Invoke(this, EventArgs.Empty);

        var importImagesItem = new ToolStripMenuItem("Importar imágenes para editar...");
        importImagesItem.Click += (_, _) => ImportImagesRequested?.Invoke(this, EventArgs.Empty);

        _editLastItem = new ToolStripMenuItem("Editar última captura");
        _editLastItem.Click += (_, _) => EditLastCaptureRequested?.Invoke(this, EventArgs.Empty);

        _historyItem = new ToolStripMenuItem("Abrir bandeja inferior");
        _historyItem.Click += (_, _) => HistoryRequested?.Invoke(this, EventArgs.Empty);

        var openFolderItem = new ToolStripMenuItem("Abrir carpeta por días");
        openFolderItem.Click += (_, _) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);

        var changeFolderItem = new ToolStripMenuItem("Cambiar carpeta de guardado...");
        changeFolderItem.Click += (_, _) => ConfigureStorageRequested?.Invoke(this, EventArgs.Empty);

        var shortcutItem = new ToolStripMenuItem("Configurar atajo de captura...");
        shortcutItem.Click += (_, _) => ConfigureShortcutRequested?.Invoke(this, EventArgs.Empty);

        _toggleTopDockItem = new ToolStripMenuItem("Mostrar barra superior")
        {
            Checked = true,
            CheckOnClick = true
        };
        _toggleTopDockItem.CheckedChanged += (_, _) =>
            TopDockVisibilityChanged?.Invoke(this, _toggleTopDockItem.Checked);

        _checkUpdatesItem = new ToolStripMenuItem("Buscar actualizaciones...");
        _checkUpdatesItem.Click += (_, _) => CheckUpdatesRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new ToolStripMenuItem("Salir de ClipPress");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        var menu = new ContextMenuStrip();
        menu.Items.Add(_captureItem);
        menu.Items.Add(importImagesItem);
        menu.Items.Add(_editLastItem);
        menu.Items.Add(_historyItem);
        menu.Items.Add(openFolderItem);
        menu.Items.Add(changeFolderItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(shortcutItem);
        menu.Items.Add(_toggleTopDockItem);
        menu.Items.Add(_checkUpdatesItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "ClipPress — Captura de pantalla",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => CaptureRequested?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateShortcutLabels(string captureShortcut, string historyShortcut)
    {
        _captureItem.Text = $"Capturar pantalla ({captureShortcut})";
        _historyItem.Text = $"Abrir bandeja inferior ({historyShortcut})";
    }

    public void SetTopDockChecked(bool visible)
    {
        if (_toggleTopDockItem.Checked != visible)
        {
            _toggleTopDockItem.Checked = visible;
        }
    }

    public void SetUpdateStatus(AppUpdateInfo? updateInfo)
    {
        _checkUpdatesItem.Text = updateInfo is not null && updateInfo.IsUpdateAvailable
            ? $"Actualizar a v{updateInfo.LatestVersion}..."
            : "Buscar actualizaciones...";
    }

    public void ShowNotification(string title, string message, int timeoutMs = 2200)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(timeoutMs);
    }

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Dark rounded background
            using var bgBrush = new SolidBrush(Color.FromArgb(255, 24, 28, 36));
            using var bgPath = CreateRoundedRect(new Rectangle(1, 1, 30, 30), 7);
            g.FillPath(bgBrush, bgPath);

            // Crimson viewfinder corners
            using var cornerPen = new Pen(Color.FromArgb(255, 229, 57, 53), 2.8f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };

            // Top-left
            g.DrawLine(cornerPen, 7, 12, 7, 7);
            g.DrawLine(cornerPen, 7, 7, 12, 7);
            // Top-right
            g.DrawLine(cornerPen, 20, 7, 25, 7);
            g.DrawLine(cornerPen, 25, 7, 25, 12);
            // Bottom-left
            g.DrawLine(cornerPen, 7, 20, 7, 25);
            g.DrawLine(cornerPen, 7, 25, 12, 25);
            // Bottom-right
            g.DrawLine(cornerPen, 20, 25, 25, 25);
            g.DrawLine(cornerPen, 25, 25, 25, 20);

            // Center shutter dot
            using var dotBrush = new SolidBrush(Color.White);
            g.FillEllipse(dotBrush, 12.5f, 12.5f, 7f, 7f);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
