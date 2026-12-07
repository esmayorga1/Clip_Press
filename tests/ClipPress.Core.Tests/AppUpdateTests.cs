using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Updates;

namespace ClipPress.Core.Tests;

public sealed class AppUpdateTests : IDisposable
{
    private readonly string _tempRoot;

    public AppUpdateTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClipPress_UpdateTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [Theory]
    [InlineData("1.3.0", "v1.4.0", true)]
    [InlineData("1.3.0", "1.3.1", true)]
    [InlineData("1.4.0-rc.1", "v1.4.0", true)]
    [InlineData("1.4.0-beta.1", "1.4.0-beta.2", true)]
    [InlineData("1.4.0", "v1.4.0", false)]
    [InlineData("1.4.0", "1.4.0.0", false)]
    [InlineData("1.4.0", "v1.4.0+commit123", false)]
    [InlineData("1.4.0", "v1.3.9", false)]
    [InlineData("1.4.0", "1.4.0-rc.1", false)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string current, string candidate, bool expected)
    {
        Assert.Equal(expected, UpdateVersionComparer.IsNewerVersion(current, candidate));
    }

    [Fact]
    public void SelectBestWindowsAsset_PrefersWinX64ZipAndPairsSha256()
    {
        var assets = new[]
        {
            new ReleaseAssetCandidate("ClipPress-v1.4.0-linux-x64.zip", "https://github.com/esmayorga1/Clip_Press/releases/download/v1.4.0/ClipPress-v1.4.0-linux-x64.zip", 1000),
            new ReleaseAssetCandidate("ClipPress-v1.4.0-win-x64-symbols.zip", "https://github.com/esmayorga1/Clip_Press/releases/download/v1.4.0/ClipPress-v1.4.0-win-x64-symbols.zip", 2000),
            new ReleaseAssetCandidate("ClipPress-v1.4.0-win-x64.zip", "https://github.com/esmayorga1/Clip_Press/releases/download/v1.4.0/ClipPress-v1.4.0-win-x64.zip", 9500000),
            new ReleaseAssetCandidate("ClipPress-v1.4.0-win-x64.zip.sha256", "https://github.com/esmayorga1/Clip_Press/releases/download/v1.4.0/ClipPress-v1.4.0-win-x64.zip.sha256", 96)
        };

        var (pkg, checksum) = UpdateVersionComparer.SelectBestWindowsAsset(assets);

        Assert.NotNull(pkg);
        Assert.Equal("ClipPress-v1.4.0-win-x64.zip", pkg!.Name);
        Assert.NotNull(checksum);
        Assert.Equal("ClipPress-v1.4.0-win-x64.zip.sha256", checksum!.Name);
    }

    [Fact]
    public void ExtractSha256_HandlesDigestSingleLineAndMultiLineFormats()
    {
        string hashA = new string('a', 64);
        string hashB = new string('b', 64);

        Assert.Equal(hashA, UpdateVersionComparer.ExtractSha256($"sha256:{hashA.ToUpperInvariant()}"));
        Assert.Equal(hashA, UpdateVersionComparer.ExtractSha256($"{hashA}  ClipPress-v1.4.0-win-x64.zip", "ClipPress-v1.4.0-win-x64.zip"));

        string multiLine = $"{hashA}  other-file.zip\n{hashB}  *ClipPress-v1.4.0-win-x64.zip\n";
        Assert.Equal(hashB, UpdateVersionComparer.ExtractSha256(multiLine, "ClipPress-v1.4.0-win-x64.zip"));
        Assert.Null(UpdateVersionComparer.ExtractSha256("not-a-valid-hash"));
    }

    [Theory]
    [InlineData("https://github.com/esmayorga1/Clip_Press/releases/download/v1.4.0/ClipPress-v1.4.0-win-x64.zip", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1234", true)]
    [InlineData("http://github.com/esmayorga1/Clip_Press/releases/download/v1.4.0/a.zip", false)]
    [InlineData("https://evil.example.com/ClipPress.zip", false)]
    [InlineData("", false)]
    public void IsAllowedDownloadUrl_EnforcesHttpsGitHubHosts(string url, bool allowed)
    {
        Assert.Equal(allowed, UpdateVersionComparer.IsAllowedDownloadUrl(url));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_DetectsNewerReleaseFromGitHubJson()
    {
        string expectedHash = new string('c', 64);
        string releaseJson = JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.0",
            name = "ClipPress v1.5.0",
            body = "- Auto-update integrado\n- Mejoras de rendimiento",
            html_url = "https://github.com/esmayorga1/Clip_Press/releases/tag/v1.5.0",
            published_at = "2026-12-07T12:00:00Z",
            assets = new[]
            {
                new
                {
                    name = "ClipPress-v1.5.0-win-x64.zip",
                    browser_download_url = "https://github.com/esmayorga1/Clip_Press/releases/download/v1.5.0/ClipPress-v1.5.0-win-x64.zip",
                    size = 12345678,
                    digest = $"sha256:{expectedHash}"
                }
            }
        });

        using var http = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
            }));

        using var service = new GitHubAppUpdateService(
            currentVersion: "1.4.0",
            installDirectory: _tempRoot,
            httpClient: http);

        UpdateCheckResult result = await service.CheckForUpdatesAsync();

        Assert.True(result.Success);
        Assert.NotNull(result.UpdateInfo);
        Assert.True(result.UpdateInfo!.IsUpdateAvailable);
        Assert.True(result.UpdateInfo.CanAutoInstall);
        Assert.Equal("1.5.0", result.UpdateInfo.LatestVersion);
        Assert.Equal(expectedHash, result.UpdateInfo.ExpectedSha256);
        Assert.Equal("ClipPress-v1.5.0-win-x64.zip", result.UpdateInfo.AssetName);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_Handles404Gracefully()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound)));

        using var service = new GitHubAppUpdateService(
            currentVersion: "1.4.0",
            installDirectory: _tempRoot,
            httpClient: http);

        UpdateCheckResult result = await service.CheckForUpdatesAsync();

        Assert.False(result.Success);
        Assert.Null(result.UpdateInfo);
        Assert.Contains("GitHub Releases", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadAndLaunchUpdateAsync_VerifiesSha256ExtractsNestedPayloadAndGeneratesScript()
    {
        byte[] zipBytes = CreateTestReleaseZip(new Dictionary<string, string>
        {
            ["win-x64/ClipPress.App.exe"] = "fake-app-binary-v1.5.0",
            ["win-x64/ClipPress.Cli.exe"] = "fake-cli-binary-v1.5.0"
        });

        string sha256Hex = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
        string zipUrl = "https://github.com/esmayorga1/Clip_Press/releases/download/v1.5.0/ClipPress-v1.5.0-win-x64.zip";
        string shaUrl = zipUrl + ".sha256";

        using var http = new HttpClient(new StubHttpMessageHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            if (url == zipUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes)
                };
            }

            if (url == shaUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{sha256Hex}  ClipPress-v1.5.0-win-x64.zip", Encoding.UTF8)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        string installDir = Path.Combine(_tempRoot, "Installed_Innovación");
        string stagingRoot = Path.Combine(_tempRoot, "Staging");
        Directory.CreateDirectory(installDir);

        ProcessStartInfo? launchedProcess = null;
        using var service = new GitHubAppUpdateService(
            currentVersion: "1.4.0",
            installDirectory: installDir,
            httpClient: http,
            stagingRootDirectory: stagingRoot,
            processLauncher: psi =>
            {
                launchedProcess = psi;
                return true;
            });

        var updateInfo = new AppUpdateInfo(
            CurrentVersion: "1.4.0",
            LatestVersion: "1.5.0",
            TagName: "v1.5.0",
            ReleaseName: "ClipPress v1.5.0",
            ReleaseNotes: "Notas",
            ReleasePageUrl: "https://github.com/esmayorga1/Clip_Press/releases/tag/v1.5.0",
            DownloadUrl: zipUrl,
            AssetName: "ClipPress-v1.5.0-win-x64.zip",
            AssetSizeBytes: zipBytes.Length,
            Sha256AssetUrl: shaUrl,
            ExpectedSha256: null,
            PublishedAtUtc: DateTimeOffset.UtcNow,
            IsUpdateAvailable: true);

        UpdateApplyResult result = await service.DownloadAndLaunchUpdateAsync(updateInfo);

        Assert.True(result.Success);
        Assert.NotNull(launchedProcess);
        Assert.Equal("powershell.exe", launchedProcess!.FileName);
        Assert.NotNull(result.UpdaterScriptPath);
        Assert.True(File.Exists(result.UpdaterScriptPath!));

        // Verify UTF-8 BOM is present so Windows PowerShell 5.1 preserves accented directory names
        byte[] scriptBytes = await File.ReadAllBytesAsync(result.UpdaterScriptPath!);
        Assert.True(scriptBytes.Length >= 3 && scriptBytes[0] == 0xEF && scriptBytes[1] == 0xBB && scriptBytes[2] == 0xBF);

        string scriptContent = await File.ReadAllTextAsync(result.UpdaterScriptPath!, Encoding.UTF8);
        Assert.Contains("Installed_Innovación", scriptContent);
        Assert.Contains("--updated-from", scriptContent);
        Assert.Contains("1.4.0", scriptContent);
        Assert.Contains("1.5.0", scriptContent);
    }

    [Fact]
    public async Task DownloadAndLaunchUpdateAsync_RejectsSha256MismatchAndCleansUp()
    {
        byte[] zipBytes = CreateTestReleaseZip(new Dictionary<string, string>
        {
            ["ClipPress.App.exe"] = "fake-binary"
        });

        string zipUrl = "https://github.com/esmayorga1/Clip_Press/releases/download/v1.5.0/ClipPress-v1.5.0-win-x64.zip";
        using var http = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) }));

        bool launched = false;
        string stagingRoot = Path.Combine(_tempRoot, "StagingMismatch");
        using var service = new GitHubAppUpdateService(
            currentVersion: "1.4.0",
            installDirectory: _tempRoot,
            httpClient: http,
            stagingRootDirectory: stagingRoot,
            processLauncher: _ => { launched = true; return true; });

        var updateInfo = new AppUpdateInfo(
            CurrentVersion: "1.4.0",
            LatestVersion: "1.5.0",
            TagName: "v1.5.0",
            ReleaseName: "ClipPress v1.5.0",
            ReleaseNotes: "",
            ReleasePageUrl: "https://github.com/esmayorga1/Clip_Press/releases/tag/v1.5.0",
            DownloadUrl: zipUrl,
            AssetName: "ClipPress-v1.5.0-win-x64.zip",
            AssetSizeBytes: zipBytes.Length,
            Sha256AssetUrl: null,
            ExpectedSha256: new string('f', 64),
            PublishedAtUtc: DateTimeOffset.UtcNow,
            IsUpdateAvailable: true);

        UpdateApplyResult result = await service.DownloadAndLaunchUpdateAsync(updateInfo);

        Assert.False(result.Success);
        Assert.False(launched);
        Assert.Contains("SHA-256", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExtractZipSafely_BlocksZipSlipTraversalEntries()
    {
        string zipPath = Path.Combine(_tempRoot, "malicious.zip");
        byte[] maliciousBytes = CreateTestReleaseZip(new Dictionary<string, string>
        {
            ["../../outside.txt"] = "boom"
        });
        File.WriteAllBytes(zipPath, maliciousBytes);

        string extractDir = Path.Combine(_tempRoot, "safe_out");
        Directory.CreateDirectory(extractDir);

        Assert.Throws<InvalidDataException>(() => GitHubAppUpdateService.ExtractZipSafely(zipPath, extractDir));
    }

    private static byte[] CreateTestReleaseZip(Dictionary<string, string> entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }

        return ms.ToArray();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup issues in temp folder.
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request));
        }
    }
}
