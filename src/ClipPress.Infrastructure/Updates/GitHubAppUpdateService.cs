using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.Infrastructure.Updates;

/// <summary>
/// Checks GitHub Releases for newer ClipPress versions, downloads and verifies the Windows x64 ZIP
/// package (with SHA-256 check when available), and launches an atomic self-updater script with
/// automatic rollback and relaunch.
/// </summary>
public sealed class GitHubAppUpdateService : IAppUpdateService, IDisposable
{
    public const string DefaultRepositoryOwner = "esmayorga1";
    public const string DefaultRepositoryName = "Clip_Press";
    private const string AppExecutableName = "ClipPress.App.exe";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<ProcessStartInfo, bool>? _processLauncher;
    private readonly string _stagingRootDirectory;
    private bool _disposed;

    public string CurrentVersion { get; }
    public string RepositoryOwner { get; }
    public string RepositoryName { get; }
    public string InstallDirectory { get; }

    public GitHubAppUpdateService(
        string? currentVersion = null,
        string repositoryOwner = DefaultRepositoryOwner,
        string repositoryName = DefaultRepositoryName,
        string? installDirectory = null,
        HttpClient? httpClient = null,
        string? stagingRootDirectory = null,
        Func<ProcessStartInfo, bool>? processLauncher = null)
    {
        CurrentVersion = UpdateVersionComparer.NormalizeDisplayVersion(
            string.IsNullOrWhiteSpace(currentVersion)
                ? ResolveEntryAssemblyVersion()
                : currentVersion);

        RepositoryOwner = string.IsNullOrWhiteSpace(repositoryOwner)
            ? DefaultRepositoryOwner
            : repositoryOwner.Trim();

        RepositoryName = string.IsNullOrWhiteSpace(repositoryName)
            ? DefaultRepositoryName
            : repositoryName.Trim();

        InstallDirectory = ResolveInstallDirectory(installDirectory);
        _stagingRootDirectory = string.IsNullOrWhiteSpace(stagingRootDirectory)
            ? Path.Combine(Path.GetTempPath(), "ClipPressUpdate")
            : Path.GetFullPath(stagingRootDirectory);

        _processLauncher = processLauncher;

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = CreateDefaultHttpClient(CurrentVersion);
            _ownsHttpClient = true;
        }
    }

    public static string ResolveEntryAssemblyVersion(Assembly? assembly = null)
    {
        Assembly target = assembly ?? Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();

        string? informational = target
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational)
            && UpdateVersionComparer.TryParse(informational, out var parsedInfo))
        {
            return parsedInfo.ToDisplayString();
        }

        Version? asmVersion = target.GetName().Version;
        if (asmVersion is not null)
        {
            return UpdateVersionComparer.NormalizeDisplayVersion(asmVersion.ToString());
        }

        return "1.0.0";
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        string apiUrl = $"https://api.github.com/repos/{RepositoryOwner}/{RepositoryName}/releases/latest";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            request.Headers.TryAddWithoutValidation("User-Agent", $"ClipPress/{CurrentVersion}");

            using HttpResponseMessage response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    Success: false,
                    UpdateInfo: null,
                    Message: "Aún no hay versiones publicadas en GitHub Releases.",
                    ErrorDetails: $"HTTP 404 en {apiUrl}");
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
            {
                return new UpdateCheckResult(
                    Success: false,
                    UpdateInfo: null,
                    Message: "GitHub alcanzó temporalmente el límite de consultas. Intenta de nuevo en unos minutos.",
                    ErrorDetails: $"HTTP {(int)response.StatusCode}");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    Success: false,
                    UpdateInfo: null,
                    Message: $"No se pudo consultar actualizaciones (HTTP {(int)response.StatusCode}).",
                    ErrorDetails: response.ReasonPhrase);
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            AppUpdateInfo info = ParseGitHubReleaseJson(json, CurrentVersion, RepositoryOwner, RepositoryName);

            string summary = info.IsUpdateAvailable
                ? $"Nueva versión disponible: v{info.LatestVersion}"
                : $"ClipPress está actualizado (v{CurrentVersion}).";

            return new UpdateCheckResult(true, info, summary);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(false, null, "Búsqueda de actualizaciones cancelada.");
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(
                Success: false,
                UpdateInfo: null,
                Message: "No se pudo conectar con GitHub. Verifica tu conexión a internet.",
                ErrorDetails: ex.Message);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                Success: false,
                UpdateInfo: null,
                Message: $"Error al comprobar actualizaciones: {ex.Message}",
                ErrorDetails: ex.ToString());
        }
    }

    public async Task<UpdateApplyResult> DownloadAndLaunchUpdateAsync(
        AppUpdateInfo updateInfo,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (updateInfo is null)
        {
            throw new ArgumentNullException(nameof(updateInfo));
        }

        if (!updateInfo.IsUpdateAvailable)
        {
            return new UpdateApplyResult(false, $"Ya tienes la versión más reciente (v{CurrentVersion}).");
        }

        if (string.IsNullOrWhiteSpace(updateInfo.DownloadUrl)
            || !UpdateVersionComparer.IsAllowedDownloadUrl(updateInfo.DownloadUrl))
        {
            return new UpdateApplyResult(
                false,
                "La versión publicada no incluye un paquete ZIP válido de GitHub para Windows x64.");
        }

        string safeVersion = SanitizeFolderToken(updateInfo.LatestVersion);
        string stagingDir = Path.Combine(_stagingRootDirectory, $"{safeVersion}_{Guid.NewGuid():N}");
        string zipPath = Path.Combine(stagingDir, "package.zip");
        string extractDir = Path.Combine(stagingDir, "extracted");

        try
        {
            Directory.CreateDirectory(stagingDir);
            Directory.CreateDirectory(extractDir);

            progress?.Report(new UpdateDownloadProgress(0, updateInfo.AssetSizeBytes, 0, "Conectando con GitHub..."));

            // 1. Download ZIP package with streaming progress
            await DownloadFileAsync(updateInfo.DownloadUrl, zipPath, updateInfo.AssetSizeBytes, progress, cancellationToken)
                .ConfigureAwait(false);

            // 2. Verify SHA-256 integrity if digest or .sha256 asset is available
            string? expectedSha256 = UpdateVersionComparer.ExtractSha256(updateInfo.ExpectedSha256, updateInfo.AssetName);
            if (string.IsNullOrWhiteSpace(expectedSha256)
                && !string.IsNullOrWhiteSpace(updateInfo.Sha256AssetUrl)
                && UpdateVersionComparer.IsAllowedDownloadUrl(updateInfo.Sha256AssetUrl))
            {
                progress?.Report(new UpdateDownloadProgress(1, 1, 100, "Descargando firma SHA-256..."));
                expectedSha256 = await TryFetchSha256Async(updateInfo.Sha256AssetUrl, updateInfo.AssetName, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                progress?.Report(new UpdateDownloadProgress(1, 1, 100, "Verificando integridad SHA-256..."));
                string actualSha256 = await ComputeFileSha256Async(zipPath, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteDirectorySafe(stagingDir);
                    return new UpdateApplyResult(
                        false,
                        "La verificación de integridad SHA-256 falló. Se canceló la actualización por seguridad.");
                }
            }

            // 3. Extract ZIP safely (with Zip Slip protection)
            progress?.Report(new UpdateDownloadProgress(1, 1, 100, "Descomprimiendo actualización..."));
            ExtractZipSafely(zipPath, extractDir);

            // 4. Locate payload folder containing ClipPress.App.exe
            string? payloadDir = FindPayloadDirectory(extractDir);
            if (string.IsNullOrWhiteSpace(payloadDir))
            {
                TryDeleteDirectorySafe(stagingDir);
                return new UpdateApplyResult(
                    false,
                    $"El paquete descargado no contiene {AppExecutableName}.");
            }

            // 5. Generate detached atomic updater script with rollback + auto-relaunch
            progress?.Report(new UpdateDownloadProgress(1, 1, 100, "Preparando instalación automática..."));
            bool requiresElevation = !CanWriteToDirectory(InstallDirectory);
            string scriptPath = Path.Combine(stagingDir, "apply-update.ps1");
            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ClipPress",
                "update.log");

            string scriptContent = BuildUpdaterPowerShellScript(
                targetPid: Environment.ProcessId,
                sourceDir: payloadDir,
                installDir: InstallDirectory,
                stagingDir: stagingDir,
                oldVersion: CurrentVersion,
                newVersion: updateInfo.LatestVersion,
                logPath: logPath);

            // UTF-8 WITH BOM so Windows PowerShell 5.1 handles accented paths (e.g., ó, ñ) cleanly.
            await File.WriteAllTextAsync(
                scriptPath,
                scriptContent,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
                cancellationToken).ConfigureAwait(false);

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = requiresElevation,
                CreateNoWindow = !requiresElevation,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            if (requiresElevation)
            {
                startInfo.Verb = "runas";
            }

            bool started = LaunchUpdaterProcess(startInfo);
            if (!started)
            {
                TryDeleteDirectorySafe(stagingDir);
                return new UpdateApplyResult(
                    false,
                    "No se pudo iniciar el asistente de actualización.");
            }

            return new UpdateApplyResult(
                Success: true,
                Message: $"Actualización v{updateInfo.LatestVersion} lista. Reiniciando ClipPress...",
                StagingDirectory: stagingDir,
                UpdaterScriptPath: scriptPath,
                RequiresElevation: requiresElevation);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDeleteDirectorySafe(stagingDir);
            return new UpdateApplyResult(false, "Actualización cancelada por el usuario.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED: user declined UAC elevation prompt
            TryDeleteDirectorySafe(stagingDir);
            return new UpdateApplyResult(
                false,
                "Se canceló la solicitud de permisos de administrador para actualizar la carpeta instalada.");
        }
        catch (Exception ex)
        {
            TryDeleteDirectorySafe(stagingDir);
            return new UpdateApplyResult(false, $"Error durante la actualización: {ex.Message}");
        }
    }

    internal static AppUpdateInfo ParseGitHubReleaseJson(
        string json,
        string currentVersion,
        string repositoryOwner,
        string repositoryName)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string tagName = GetStringProperty(root, "tag_name");
        string latestVersion = UpdateVersionComparer.NormalizeDisplayVersion(tagName);
        string releaseName = GetStringProperty(root, "name");
        if (string.IsNullOrWhiteSpace(releaseName))
        {
            releaseName = string.IsNullOrWhiteSpace(tagName)
                ? $"ClipPress v{latestVersion}"
                : $"ClipPress {tagName}";
        }

        string releaseNotes = GetStringProperty(root, "body");
        string releasePageUrl = GetStringProperty(root, "html_url");
        if (string.IsNullOrWhiteSpace(releasePageUrl))
        {
            releasePageUrl = $"https://github.com/{repositoryOwner}/{repositoryName}/releases/latest";
        }

        DateTimeOffset? publishedAtUtc = null;
        string publishedRaw = GetStringProperty(root, "published_at");
        if (!string.IsNullOrWhiteSpace(publishedRaw)
            && DateTimeOffset.TryParse(publishedRaw, out DateTimeOffset parsedDate))
        {
            publishedAtUtc = parsedDate.ToUniversalTime();
        }

        var candidates = new List<ReleaseAssetCandidate>();
        if (root.TryGetProperty("assets", out JsonElement assetsElem)
            && assetsElem.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assetsElem.EnumerateArray())
            {
                string name = GetStringProperty(asset, "name");
                string downloadUrl = GetStringProperty(asset, "browser_download_url");
                long? size = asset.TryGetProperty("size", out JsonElement sizeElem)
                    && sizeElem.TryGetInt64(out long parsedSize)
                    ? parsedSize
                    : null;
                string? digest = GetStringProperty(asset, "digest");
                if (string.IsNullOrWhiteSpace(digest))
                {
                    digest = null;
                }

                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(downloadUrl))
                {
                    candidates.Add(new ReleaseAssetCandidate(name, downloadUrl, size, digest));
                }
            }
        }

        var (packageAsset, checksumAsset) = UpdateVersionComparer.SelectBestWindowsAsset(candidates);
        string? expectedSha256 = UpdateVersionComparer.ExtractSha256(packageAsset?.Digest, packageAsset?.Name);
        bool isNewer = UpdateVersionComparer.IsNewerVersion(currentVersion, tagName);

        return new AppUpdateInfo(
            CurrentVersion: UpdateVersionComparer.NormalizeDisplayVersion(currentVersion),
            LatestVersion: latestVersion,
            TagName: tagName,
            ReleaseName: releaseName,
            ReleaseNotes: releaseNotes,
            ReleasePageUrl: releasePageUrl,
            DownloadUrl: packageAsset?.DownloadUrl,
            AssetName: packageAsset?.Name,
            AssetSizeBytes: packageAsset?.SizeBytes,
            Sha256AssetUrl: checksumAsset?.DownloadUrl,
            ExpectedSha256: expectedSha256,
            PublishedAtUtc: publishedAtUtc,
            IsUpdateAvailable: isNewer);
    }

    internal static void ExtractZipSafely(string zipFilePath, string destinationDirectory)
    {
        string normalizedDest = Path.GetFullPath(destinationDirectory);
        if (!normalizedDest.EndsWith(Path.DirectorySeparatorChar))
        {
            normalizedDest += Path.DirectorySeparatorChar;
        }

        using var archive = ZipFile.OpenRead(zipFilePath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string entryPath = Path.GetFullPath(Path.Combine(normalizedDest, entry.FullName));
            if (!entryPath.StartsWith(normalizedDest, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Entrada ZIP no segura detectada: '{entry.FullName}'.");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(entryPath);
                continue;
            }

            string? parentDir = Path.GetDirectoryName(entryPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            entry.ExtractToFile(entryPath, overwrite: true);
        }
    }

    internal static string? FindPayloadDirectory(string extractDirectory)
    {
        string directExe = Path.Combine(extractDirectory, AppExecutableName);
        if (File.Exists(directExe))
        {
            return extractDirectory;
        }

        string? nestedExe = Directory
            .EnumerateFiles(extractDirectory, AppExecutableName, SearchOption.AllDirectories)
            .OrderBy(p => p.Length)
            .FirstOrDefault();

        return string.IsNullOrWhiteSpace(nestedExe)
            ? null
            : Path.GetDirectoryName(nestedExe);
    }

    internal static string BuildUpdaterPowerShellScript(
        int targetPid,
        string sourceDir,
        string installDir,
        string stagingDir,
        string oldVersion,
        string newVersion,
        string logPath)
    {
        static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$targetPid = {targetPid}");
        sb.AppendLine($"$sourceDir = {PsQuote(sourceDir)}");
        sb.AppendLine($"$installDir = {PsQuote(installDir)}");
        sb.AppendLine($"$stagingDir = {PsQuote(stagingDir)}");
        sb.AppendLine($"$oldVersion = {PsQuote(oldVersion)}");
        sb.AppendLine($"$newVersion = {PsQuote(newVersion)}");
        sb.AppendLine($"$logPath = {PsQuote(logPath)}");
        sb.AppendLine("$backupDir = Join-Path $stagingDir 'backup'");
        sb.AppendLine();
        sb.AppendLine("function Write-UpdateLog([string]$msg) {");
        sb.AppendLine("    try {");
        sb.AppendLine("        $logDir = Split-Path -Parent $logPath");
        sb.AppendLine("        if ($logDir -and -not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }");
        sb.AppendLine("        $line = \"[{0}] {1}\" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg");
        sb.AppendLine("        Add-Content -Path $logPath -Value $line -Encoding UTF8");
        sb.AppendLine("    } catch { }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("Write-UpdateLog \"Iniciando actualización de ClipPress v$oldVersion -> v$newVersion en '$installDir'\"");
        sb.AppendLine();
        sb.AppendLine("# 1. Wait for current ClipPress.App instance to exit gracefully");
        sb.AppendLine("$deadline = (Get-Date).AddSeconds(20)");
        sb.AppendLine("while ((Get-Date) -lt $deadline) {");
        sb.AppendLine("    $proc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue");
        sb.AppendLine("    if (-not $proc) { break }");
        sb.AppendLine("    Start-Sleep -Milliseconds 250");
        sb.AppendLine("}");
        sb.AppendLine("$stillRunning = Get-Process -Id $targetPid -ErrorAction SilentlyContinue");
        sb.AppendLine("if ($stillRunning) {");
        sb.AppendLine("    Write-UpdateLog \"Forzando cierre del proceso PID $targetPid tras espera.\"");
        sb.AppendLine("    Stop-Process -Id $targetPid -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("    Start-Sleep -Milliseconds 500");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("# Ensure no other ClipPress executable from the same install folder holds file locks");
        sb.AppendLine("$normalizedInstall = [System.IO.Path]::GetFullPath($installDir).TrimEnd('\\') + '\\'");
        sb.AppendLine("foreach ($procName in @('ClipPress.App', 'ClipPress.Cli')) {");
        sb.AppendLine("    Get-Process -Name $procName -ErrorAction SilentlyContinue | ForEach-Object {");
        sb.AppendLine("        try {");
        sb.AppendLine("            $exePath = $_.MainModule.FileName");
        sb.AppendLine("            if ($exePath -and $exePath.StartsWith($normalizedInstall, [System.StringComparison]::OrdinalIgnoreCase)) {");
        sb.AppendLine("                Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("            }");
        sb.AppendLine("        } catch { }");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine("Start-Sleep -Milliseconds 350");
        sb.AppendLine();
        sb.AppendLine("# 2. Backup existing binaries for automatic rollback");
        sb.AppendLine("New-Item -ItemType Directory -Path $installDir -Force | Out-Null");
        sb.AppendLine("New-Item -ItemType Directory -Path $backupDir -Force | Out-Null");
        sb.AppendLine("$sourceFiles = Get-ChildItem -Path $sourceDir -Recurse -File");
        sb.AppendLine("foreach ($srcFile in $sourceFiles) {");
        sb.AppendLine("    $relPath = $srcFile.FullName.Substring($sourceDir.Length).TrimStart('\\', '/')");
        sb.AppendLine("    $existingPath = Join-Path $installDir $relPath");
        sb.AppendLine("    if (Test-Path $existingPath) {");
        sb.AppendLine("        $bakPath = Join-Path $backupDir $relPath");
        sb.AppendLine("        $bakParent = Split-Path -Parent $bakPath");
        sb.AppendLine("        if ($bakParent -and -not (Test-Path $bakParent)) { New-Item -ItemType Directory -Path $bakParent -Force | Out-Null }");
        sb.AppendLine("        Copy-Item -Path $existingPath -Destination $bakPath -Force");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("# 3. Copy updated payload with retries (handles transient AV/OS locks)");
        sb.AppendLine("$updated = $false");
        sb.AppendLine("try {");
        sb.AppendLine("    foreach ($srcFile in $sourceFiles) {");
        sb.AppendLine("        $relPath = $srcFile.FullName.Substring($sourceDir.Length).TrimStart('\\', '/')");
        sb.AppendLine("        $destPath = Join-Path $installDir $relPath");
        sb.AppendLine("        $destParent = Split-Path -Parent $destPath");
        sb.AppendLine("        if ($destParent -and -not (Test-Path $destParent)) { New-Item -ItemType Directory -Path $destParent -Force | Out-Null }");
        sb.AppendLine("        $copied = $false");
        sb.AppendLine("        for ($attempt = 1; $attempt -le 10; $attempt++) {");
        sb.AppendLine("            try {");
        sb.AppendLine("                Copy-Item -Path $srcFile.FullName -Destination $destPath -Force");
        sb.AppendLine("                $copied = $true");
        sb.AppendLine("                break");
        sb.AppendLine("            } catch {");
        sb.AppendLine("                if ($attempt -eq 10) { throw }");
        sb.AppendLine("                Start-Sleep -Milliseconds 450");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("    $updated = $true");
        sb.AppendLine("    Write-UpdateLog \"Archivos actualizados correctamente a v$newVersion.\"");
        sb.AppendLine("} catch {");
        sb.AppendLine("    Write-UpdateLog \"ERROR al copiar archivos: $($_.Exception.Message). Restaurando respaldo...\"");
        sb.AppendLine("    $backupFiles = Get-ChildItem -Path $backupDir -Recurse -File -ErrorAction SilentlyContinue");
        sb.AppendLine("    foreach ($bakFile in $backupFiles) {");
        sb.AppendLine("        try {");
        sb.AppendLine("            $relPath = $bakFile.FullName.Substring($backupDir.Length).TrimStart('\\', '/')");
        sb.AppendLine("            $restorePath = Join-Path $installDir $relPath");
        sb.AppendLine("            Copy-Item -Path $bakFile.FullName -Destination $restorePath -Force");
        sb.AppendLine("        } catch { }");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("# 4. Keep Windows Uninstall registry version synchronized if ClipPress is installed via installer");
        sb.AppendLine("if ($updated) {");
        sb.AppendLine("    try {");
        sb.AppendLine("        $regPath = 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\ClipPress'");
        sb.AppendLine("        if (Test-Path $regPath) {");
        sb.AppendLine("            Set-ItemProperty -Path $regPath -Name 'DisplayVersion' -Value $newVersion -ErrorAction SilentlyContinue");
        sb.AppendLine("        }");
        sb.AppendLine("    } catch { }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("# 5. Relaunch ClipPress.App.exe");
        sb.AppendLine("$exeToLaunch = Join-Path $installDir 'ClipPress.App.exe'");
        sb.AppendLine("if (Test-Path $exeToLaunch) {");
        sb.AppendLine("    if ($updated) {");
        sb.AppendLine("        Start-Process -FilePath $exeToLaunch -ArgumentList @('--updated-from', $oldVersion) -WorkingDirectory $installDir");
        sb.AppendLine("    } else {");
        sb.AppendLine("        Start-Process -FilePath $exeToLaunch -WorkingDirectory $installDir");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("# 6. Cleanup staging directory");
        sb.AppendLine("Start-Sleep -Milliseconds 600");
        sb.AppendLine("Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue");

        return sb.ToString();
    }

    private async Task DownloadFileAsync(
        string url,
        string destinationPath,
        long? fallbackTotalBytes,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", $"ClipPress/{CurrentVersion}");

        using HttpResponseMessage response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        long? totalBytes = response.Content.Headers.ContentLength ?? fallbackTotalBytes;
        await using Stream sourceStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var fileStream = new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);

        byte[] buffer = new byte[81920];
        long totalRead = 0;
        int lastReportedPercent = -1;

        while (true)
        {
            int bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                .ConfigureAwait(false);
            if (bytesRead == 0)
            {
                break;
            }

            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            totalRead += bytesRead;

            double? pct = totalBytes.HasValue && totalBytes.Value > 0
                ? Math.Min(100.0, totalRead * 100.0 / totalBytes.Value)
                : null;

            int roundedPct = pct.HasValue ? (int)Math.Floor(pct.Value) : -1;
            if (!pct.HasValue || roundedPct != lastReportedPercent || totalRead == totalBytes)
            {
                lastReportedPercent = roundedPct;
                progress?.Report(new UpdateDownloadProgress(
                    totalRead,
                    totalBytes,
                    pct,
                    "Descargando paquete de actualización..."));
            }
        }
    }

    private async Task<string?> TryFetchSha256Async(
        string sha256Url,
        string? targetFileName,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, sha256Url);
            request.Headers.TryAddWithoutValidation("User-Agent", $"ClipPress/{CurrentVersion}");

            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return UpdateVersionComparer.ExtractSha256(text, targetFileName);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);

        using var sha256 = SHA256.Create();
        byte[] hash = await sha256.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private bool LaunchUpdaterProcess(ProcessStartInfo startInfo)
    {
        if (_processLauncher is not null)
        {
            return _processLauncher(startInfo);
        }

        using Process? proc = Process.Start(startInfo);
        return proc is not null;
    }

    private static bool CanWriteToDirectory(string directoryPath)
    {
        try
        {
            Directory.CreateDirectory(directoryPath);
            string probePath = Path.Combine(directoryPath, $".clippress-write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probePath, "probe");
            File.Delete(probePath);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveInstallDirectory(string? explicitDirectory)
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory))
        {
            return Path.GetFullPath(explicitDirectory);
        }

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            string? processDir = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrWhiteSpace(processDir))
            {
                return Path.GetFullPath(processDir);
            }
        }

        return Path.GetFullPath(AppContext.BaseDirectory);
    }

    private static HttpClient CreateDefaultHttpClient(string version)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = true
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"ClipPress/{version}");
        return client;
    }

    private static string GetStringProperty(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out JsonElement value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string SanitizeFolderToken(string raw)
    {
        var sb = new StringBuilder();
        foreach (char c in raw)
        {
            sb.Append(char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_');
        }

        return sb.Length == 0 ? "latest" : sb.ToString();
    }

    private static void TryDeleteDirectorySafe(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore transient cleanup failures in temp staging.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
