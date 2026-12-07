using System.Globalization;
using System.Text.RegularExpressions;
using ClipPress.Core.Models;

namespace ClipPress.Core.Services;

/// <summary>
/// Pure domain helper for SemVer comparison, Windows release asset selection,
/// SHA-256 hash parsing, and download host validation.
/// </summary>
public static class UpdateVersionComparer
{
    private static readonly Regex Hex64Regex = new(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);

    public readonly record struct SemanticVersion(
        int Major,
        int Minor,
        int Patch,
        int Revision,
        string? PreRelease) : IComparable<SemanticVersion>
    {
        public int CompareTo(SemanticVersion other)
        {
            int cmp = Major.CompareTo(other.Major);
            if (cmp != 0) return cmp;

            cmp = Minor.CompareTo(other.Minor);
            if (cmp != 0) return cmp;

            cmp = Patch.CompareTo(other.Patch);
            if (cmp != 0) return cmp;

            cmp = Revision.CompareTo(other.Revision);
            if (cmp != 0) return cmp;

            bool leftPre = !string.IsNullOrEmpty(PreRelease);
            bool rightPre = !string.IsNullOrEmpty(other.PreRelease);

            if (!leftPre && !rightPre) return 0;
            if (!leftPre && rightPre) return 1;  // Stable release > prerelease
            if (leftPre && !rightPre) return -1; // Prerelease < stable release

            return ComparePreRelease(PreRelease!, other.PreRelease!);
        }

        public string ToDisplayString()
        {
            string core = Revision > 0
                ? $"{Major}.{Minor}.{Patch}.{Revision}"
                : $"{Major}.{Minor}.{Patch}";
            return string.IsNullOrEmpty(PreRelease) ? core : $"{core}-{PreRelease}";
        }

        private static int ComparePreRelease(string left, string right)
        {
            string[] leftParts = left.Split('.', StringSplitOptions.RemoveEmptyEntries);
            string[] rightParts = right.Split('.', StringSplitOptions.RemoveEmptyEntries);
            int max = Math.Max(leftParts.Length, rightParts.Length);

            for (int i = 0; i < max; i++)
            {
                if (i >= leftParts.Length) return -1;
                if (i >= rightParts.Length) return 1;

                bool leftNum = int.TryParse(leftParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int li);
                bool rightNum = int.TryParse(rightParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int ri);

                if (leftNum && rightNum)
                {
                    int numCmp = li.CompareTo(ri);
                    if (numCmp != 0) return numCmp;
                }
                else if (leftNum != rightNum)
                {
                    return leftNum ? -1 : 1;
                }
                else
                {
                    int strCmp = StringComparer.OrdinalIgnoreCase.Compare(leftParts[i], rightParts[i]);
                    if (strCmp != 0) return strCmp;
                }
            }

            return 0;
        }
    }

    public static bool TryParse(string? rawVersion, out SemanticVersion result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return false;
        }

        string cleaned = rawVersion.Trim();
        if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[1..].Trim();
        }

        // Strip build metadata (+commitsha)
        int plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        string? preRelease = null;
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            preRelease = cleaned[(dashIdx + 1)..].Trim();
            cleaned = cleaned[..dashIdx];
        }

        string[] parts = cleaned.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        int[] nums = new int[4];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
            {
                return false;
            }

            nums[i] = parsed;
        }

        result = new SemanticVersion(
            Major: nums[0],
            Minor: nums[1],
            Patch: parts.Length > 2 ? nums[2] : 0,
            Revision: parts.Length > 3 ? nums[3] : 0,
            PreRelease: string.IsNullOrWhiteSpace(preRelease) ? null : preRelease);

        return true;
    }

    public static string NormalizeDisplayVersion(string? rawVersion)
    {
        if (TryParse(rawVersion, out var parsed))
        {
            return parsed.ToDisplayString();
        }

        string trimmed = (rawVersion ?? string.Empty).Trim();
        return trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase)
            ? trimmed[1..]
            : trimmed;
    }

    public static int Compare(string? leftVersion, string? rightVersion)
    {
        bool leftOk = TryParse(leftVersion, out var left);
        bool rightOk = TryParse(rightVersion, out var right);

        if (leftOk && rightOk)
        {
            return left.CompareTo(right);
        }

        if (leftOk) return 1;
        if (rightOk) return -1;
        return StringComparer.OrdinalIgnoreCase.Compare(leftVersion, rightVersion);
    }

    public static bool IsNewerVersion(string? currentVersion, string? candidateVersion)
    {
        if (!TryParse(currentVersion, out var current) || !TryParse(candidateVersion, out var candidate))
        {
            return false;
        }

        return candidate.CompareTo(current) > 0;
    }

    /// <summary>
    /// Picks the best Windows x64 ZIP package and optional matching .sha256 checksum asset from a release.
    /// </summary>
    public static (ReleaseAssetCandidate? PackageAsset, ReleaseAssetCandidate? ChecksumAsset) SelectBestWindowsAsset(
        IReadOnlyList<ReleaseAssetCandidate>? assets)
    {
        if (assets is null || assets.Count == 0)
        {
            return (null, null);
        }

        ReleaseAssetCandidate? bestPackage = assets
            .Where(a => !string.IsNullOrWhiteSpace(a.Name)
                        && !string.IsNullOrWhiteSpace(a.DownloadUrl)
                        && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(ScoreWindowsZipAsset)
            .FirstOrDefault();

        if (bestPackage is null)
        {
            return (null, null);
        }

        string expectedChecksumName = bestPackage.Name + ".sha256";
        ReleaseAssetCandidate? checksumAsset = assets.FirstOrDefault(a =>
            string.Equals(a.Name, expectedChecksumName, StringComparison.OrdinalIgnoreCase))
            ?? assets.FirstOrDefault(a =>
                !string.IsNullOrWhiteSpace(a.Name)
                && (a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)
                    || a.Name.Contains("sha256", StringComparison.OrdinalIgnoreCase)));

        return (bestPackage, checksumAsset);
    }

    /// <summary>
    /// Extracts a 64-character lowercase SHA-256 hex digest from GitHub asset digest metadata
    /// ("sha256:&lt;hex&gt;") or from a .sha256 checksum file ("&lt;hex&gt;  filename.zip").
    /// </summary>
    public static string? ExtractSha256(string? rawContent, string? targetFileName = null)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return null;
        }

        string trimmed = rawContent.Trim();
        if (trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            string digestHex = trimmed["sha256:".Length..].Trim();
            return Hex64Regex.IsMatch(digestHex) ? digestHex.ToLowerInvariant() : null;
        }

        string? fallbackHash = null;
        string[] lines = trimmed.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            string[] tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            string candidateHash = tokens[0].Trim();
            if (!Hex64Regex.IsMatch(candidateHash))
            {
                continue;
            }

            string normalized = candidateHash.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(targetFileName))
            {
                return normalized;
            }

            if (tokens.Length >= 2)
            {
                string listedName = tokens[^1].Trim().TrimStart('*');
                if (string.Equals(listedName, targetFileName, StringComparison.OrdinalIgnoreCase)
                    || listedName.EndsWith("/" + targetFileName, StringComparison.OrdinalIgnoreCase)
                    || listedName.EndsWith("\\" + targetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    return normalized;
                }
            }

            fallbackHash ??= normalized;
        }

        return lines.Length == 1 ? fallbackHash : null;
    }

    /// <summary>
    /// Ensures downloaded update assets come strictly from HTTPS GitHub release endpoints.
    /// </summary>
    public static bool IsAllowedDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();
        return host == "github.com"
            || host == "api.github.com"
            || host.EndsWith(".github.com", StringComparison.Ordinal)
            || host == "githubusercontent.com"
            || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    private static int ScoreWindowsZipAsset(ReleaseAssetCandidate asset)
    {
        string lower = asset.Name.ToLowerInvariant();
        int score = 0;

        if (lower.Contains("clippress")) score += 40;
        if (lower.Contains("win-x64")) score += 50;
        else if (lower.Contains("x64")) score += 25;
        else if (lower.Contains("win")) score += 15;

        if (lower.Contains("portable") || lower.Contains("release")) score += 5;
        if (lower.Contains("symbols") || lower.Contains("pdb") || lower.Contains("debug")) score -= 60;
        if (lower.Contains("arm64") || lower.Contains("x86") || lower.Contains("linux") || lower.Contains("osx")) score -= 80;

        return score;
    }
}
