using System.IO;
using ClipPress.Core.Models;
using ClipPress.Infrastructure.Storage;

namespace ClipPress.Core.Tests;

public sealed class HotkeySettingsTests : IDisposable
{
    private readonly string _tempDir;

    public HotkeySettingsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ClipPress_SettingsTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void DefaultCaptureHotkey_IsPrintScreenAndValid()
    {
        var defaults = new AppSettings();

        Assert.Equal(HotkeyBinding.VkSnapshot, defaults.CaptureHotkey.VirtualKey);
        Assert.False(defaults.CaptureHotkey.HasAnyModifier);
        Assert.True(defaults.CaptureHotkey.IsValid());
        Assert.Equal("Impr Pant", defaults.CaptureHotkey.ToDisplayLabel());
    }

    [Fact]
    public void IsValid_AllowsStandaloneSpecialKeysAndModifiedKeys_RejectsBareLettersAndModifiers()
    {
        var printScreen = HotkeyBinding.DefaultCapture;
        var f9 = new HotkeyBinding { VirtualKey = 0x78 }; // F9
        var ctrlShiftS = new HotkeyBinding { VirtualKey = HotkeyBinding.VkS, Control = true, Shift = true };
        var altP = new HotkeyBinding { VirtualKey = 0x50, Alt = true };

        var bareA = new HotkeyBinding { VirtualKey = 0x41 };
        var bareCtrl = new HotkeyBinding { VirtualKey = 0x11, Control = true };

        Assert.True(printScreen.IsValid());
        Assert.True(f9.IsValid());
        Assert.True(ctrlShiftS.IsValid());
        Assert.True(altP.IsValid());
        Assert.Equal("Ctrl + Shift + S", ctrlShiftS.ToDisplayLabel());
        Assert.Equal("Alt + P", altP.ToDisplayLabel());

        Assert.False(bareA.IsValid());
        Assert.False(bareCtrl.IsValid());
    }

    [Fact]
    public void FileSettingsRepository_PersistsAndReloadsCustomHotkey()
    {
        string path = Path.Combine(_tempDir, "settings.json");
        var repo = new FileSettingsRepository(path);

        // Missing file -> returns PrintScreen default cleanly
        var initial = repo.Load();
        Assert.Equal(HotkeyBinding.DefaultCapture, initial.CaptureHotkey);

        // Save custom Alt + F8
        initial.CaptureHotkey = new HotkeyBinding { VirtualKey = 0x77, Alt = true };
        repo.Save(initial);

        var reloaded = repo.Load();
        Assert.Equal(0x77u, reloaded.CaptureHotkey.VirtualKey);
        Assert.True(reloaded.CaptureHotkey.Alt);
        Assert.Equal("Alt + F8", reloaded.CaptureHotkey.ToDisplayLabel());
    }

    [Fact]
    public void FileSettingsRepository_PersistsAndClearsCustomCapturesDirectory()
    {
        string path = Path.Combine(_tempDir, "settings_storage.json");
        string customFolder = Path.Combine(_tempDir, "MisCapturas");
        var repo = new FileSettingsRepository(path);

        var settings = repo.Load();
        Assert.Null(settings.CapturesDirectory);

        settings.CapturesDirectory = $"  {customFolder}  ";
        repo.Save(settings);

        var reloaded = repo.Load();
        Assert.Equal(customFolder, reloaded.CapturesDirectory);

        reloaded.CapturesDirectory = "   ";
        repo.Save(reloaded);

        var cleared = repo.Load();
        Assert.Null(cleared.CapturesDirectory);
    }

    [Fact]
    public async Task FileCaptureRepository_SetRootDirectory_SwitchesSaveDestinationCleanly()
    {
        string folderA = Path.Combine(_tempDir, "FolderA");
        string folderB = Path.Combine(_tempDir, "FolderB");
        var fixedUtc = new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc);

        var repo = new FileCaptureRepository(folderA, () => fixedUtc);
        byte[] dummyPng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        var first = await repo.CreateCaptureAsync(dummyPng, 100, 80, "Primera");
        Assert.StartsWith(Path.GetFullPath(folderA), first.RenderedImagePath, StringComparison.OrdinalIgnoreCase);

        repo.SetRootDirectory(folderB);
        Assert.Equal(Path.GetFullPath(folderB), repo.RootDirectory);

        var second = await repo.CreateCaptureAsync(dummyPng, 120, 90, "Segunda");
        Assert.StartsWith(Path.GetFullPath(folderB), second.RenderedImagePath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(first.RenderedImagePath));
        Assert.True(File.Exists(second.RenderedImagePath));

        var listInB = await repo.ListCapturesAsync();
        Assert.Single(listInB);
        Assert.Equal(second.Id, listInB[0].Id);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
