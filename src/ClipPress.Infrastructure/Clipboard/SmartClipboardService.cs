using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;

namespace ClipPress.Infrastructure.Clipboard;

/// <summary>
/// Dual-format Windows clipboard service:
/// - Individual capture: places Bitmap + PNG + FileDrop (CF_HDROP) + Preferred DropEffect (Copy)
///   simultaneously so Ctrl+V pastes an image in Word/Docs/apps AND copies/uploads the .png file
///   in Windows Explorer folders or Google Drive without reopening any folder.
/// - Multiple captures (group): places FileDrop (CF_HDROP) + Preferred DropEffect (Copy) with
///   every selected .png file for one-step batch Ctrl+V into folders or Drive.
/// </summary>
public sealed class SmartClipboardService : IClipboardService
{
    public const string PngFormatName = "PNG";
    public const string PreferredDropEffectFormat = "Preferred DropEffect";

    public void CopySingleCapture(CaptureItem capture)
    {
        if (capture is null)
        {
            throw new ArgumentNullException(nameof(capture));
        }

        var dataObject = BuildSingleDataObject(capture);
        SetClipboardWithRetry(dataObject);
    }

    public void CopyMultipleCaptures(IReadOnlyList<CaptureItem> captures)
    {
        if (captures is null || captures.Count == 0)
        {
            throw new ArgumentException("At least one capture must be selected.", nameof(captures));
        }

        if (captures.Count == 1)
        {
            CopySingleCapture(captures[0]);
            return;
        }

        var dataObject = BuildGroupDataObject(captures);
        SetClipboardWithRetry(dataObject);
    }

    public DataObject BuildSingleDataObject(CaptureItem capture)
    {
        string filePath = ResolveExportableFilePath(capture);
        byte[] pngBytes = File.ReadAllBytes(filePath);

        BitmapSource bitmapFrame;
        using (var decodeStream = new MemoryStream(pngBytes))
        {
            var decoder = new PngBitmapDecoder(
                decodeStream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            bitmapFrame = decoder.Frames[0];
            bitmapFrame.Freeze();
        }

        var dataObject = new DataObject();

        // 1. Standard Windows Bitmap/DIB (Microsoft Word, Paint, Office, WhatsApp, Teams)
        dataObject.SetImage(bitmapFrame);

        // 2. Lossless PNG stream (Chromium, Google Docs, Slack, Discord, PowerPoint)
        dataObject.SetData(PngFormatName, new MemoryStream(pngBytes), autoConvert: false);

        // 3. FileDrop (CF_HDROP) for Windows Explorer folders, Google Drive Desktop, and browser file paste
        var fileDropList = new StringCollection { Path.GetFullPath(filePath) };
        dataObject.SetFileDropList(fileDropList);

        // 4. Preferred DropEffect = Copy (ensures Explorer/Drive copies the file and never moves it)
        dataObject.SetData(
            PreferredDropEffectFormat,
            CreateCopyDropEffectStream(),
            autoConvert: false);

        return dataObject;
    }

    public DataObject BuildGroupDataObject(IReadOnlyList<CaptureItem> captures)
    {
        if (captures is null || captures.Count == 0)
        {
            throw new ArgumentException("At least one capture is required.", nameof(captures));
        }

        if (captures.Count == 1)
        {
            return BuildSingleDataObject(captures[0]);
        }

        var fileDropList = new StringCollection();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var capture in captures)
        {
            string? path = TryResolveExportableFilePath(capture);
            if (!string.IsNullOrWhiteSpace(path))
            {
                string fullPath = Path.GetFullPath(path);
                if (seenPaths.Add(fullPath))
                {
                    fileDropList.Add(fullPath);
                }
            }
        }

        if (fileDropList.Count == 0)
        {
            throw new FileNotFoundException("None of the selected capture files exist on disk.");
        }

        if (fileDropList.Count == 1)
        {
            var single = captures[0];
            foreach (var c in captures)
            {
                if (string.Equals(Path.GetFullPath(TryResolveExportableFilePath(c) ?? string.Empty), fileDropList[0], StringComparison.OrdinalIgnoreCase))
                {
                    single = c;
                    break;
                }
            }

            return BuildSingleDataObject(single);
        }

        var dataObject = new DataObject();
        dataObject.SetFileDropList(fileDropList);
        dataObject.SetData(
            PreferredDropEffectFormat,
            CreateCopyDropEffectStream(),
            autoConvert: false);

        return dataObject;
    }

    public static string ResolveExportableFilePath(CaptureItem capture)
    {
        string? resolved = TryResolveExportableFilePath(capture);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            throw new FileNotFoundException(
                $"Capture image file was not found on disk for capture '{capture.Id}'.",
                capture.RenderedImagePath);
        }

        return resolved;
    }

    private static string? TryResolveExportableFilePath(CaptureItem capture)
    {
        if (!string.IsNullOrWhiteSpace(capture.RenderedImagePath) && File.Exists(capture.RenderedImagePath))
        {
            return capture.RenderedImagePath;
        }

        if (!string.IsNullOrWhiteSpace(capture.OriginalImagePath) && File.Exists(capture.OriginalImagePath))
        {
            return capture.OriginalImagePath;
        }

        return null;
    }

    private static MemoryStream CreateCopyDropEffectStream()
    {
        // DROPEFFECT_COPY = 1 as 32-bit little-endian DWORD
        byte[] bytes = BitConverter.GetBytes((int)DragDropEffects.Copy);
        return new MemoryStream(bytes);
    }

    private static void SetClipboardWithRetry(DataObject dataObject)
    {
        const int maxAttempts = 6;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetDataObject(dataObject, copy: true);
                return;
            }
            catch (COMException) when (attempt < maxAttempts)
            {
                Thread.Sleep(35);
            }
        }
    }
}
