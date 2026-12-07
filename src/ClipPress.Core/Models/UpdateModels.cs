namespace ClipPress.Core.Models;

/// <summary>
/// Represents a downloadable asset published in a release (e.g., GitHub Releases).
/// </summary>
public sealed record ReleaseAssetCandidate(
    string Name,
    string DownloadUrl,
    long? SizeBytes = null,
    string? Digest = null);

/// <summary>
/// Metadata describing the latest available release compared against the installed ClipPress version.
/// </summary>
public sealed record AppUpdateInfo(
    string CurrentVersion,
    string LatestVersion,
    string TagName,
    string ReleaseName,
    string ReleaseNotes,
    string ReleasePageUrl,
    string? DownloadUrl,
    string? AssetName,
    long? AssetSizeBytes,
    string? Sha256AssetUrl,
    string? ExpectedSha256,
    DateTimeOffset? PublishedAtUtc,
    bool IsUpdateAvailable)
{
    /// <summary>
    /// True when a newer release exists and has a valid downloadable Windows package.
    /// </summary>
    public bool CanAutoInstall => IsUpdateAvailable && !string.IsNullOrWhiteSpace(DownloadUrl);
}

/// <summary>
/// Progress snapshot emitted during download, verification, and staging of an update package.
/// </summary>
public sealed record UpdateDownloadProgress(
    long BytesDownloaded,
    long? TotalBytes,
    double? Percentage,
    string Stage);

/// <summary>
/// Result of querying the update source for a newer ClipPress version.
/// </summary>
public sealed record UpdateCheckResult(
    bool Success,
    AppUpdateInfo? UpdateInfo,
    string Message,
    string? ErrorDetails = null);

/// <summary>
/// Result of downloading, verifying, staging, and launching the external updater helper.
/// </summary>
public sealed record UpdateApplyResult(
    bool Success,
    string Message,
    string? StagingDirectory = null,
    string? UpdaterScriptPath = null,
    bool RequiresElevation = false);
