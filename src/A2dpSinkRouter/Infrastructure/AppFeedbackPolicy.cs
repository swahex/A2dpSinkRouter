using System.Text.Json;

namespace A2dpSinkRouter.Infrastructure;

internal enum UpdateCheckStatus { UpToDate, UpdateAvailable, Failed }

internal sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string? LatestVersion,
    string? ActionUrl,
    string? Error,
    bool IsStore);

internal static class AppFeedbackPolicy
{
    public const string StoreProductId = "9nh7kcmvkcv3";
    public const string StoreReviewUri = $"ms-windows-store://review/?ProductId={StoreProductId}";
    public const string StoreProductUri = $"ms-windows-store://pdp/?ProductId={StoreProductId}";
    public const string StoreWebUri = $"https://apps.microsoft.com/detail/{StoreProductId}";
    public const string GitHubRepoUri = "https://github.com/swahex/A2dpSinkRouter";
    public const string GitHubLatestApiUri = "https://api.github.com/repos/swahex/A2dpSinkRouter/releases/latest";
    public const string GitHubLatestWebUri = "https://github.com/swahex/A2dpSinkRouter/releases/latest";

    public const int ReviewMinSuccessfulRoutes = 3;
    public static readonly TimeSpan ReviewMinUsageAge = TimeSpan.FromDays(3);
    public static readonly TimeSpan ReviewSnoozeDuration = TimeSpan.FromDays(14);
    public static readonly TimeSpan AutoUpdateInterval = TimeSpan.FromHours(24);

    public static bool ShouldCheckUpdateAutomatically(bool enabled, DateTime? lastCheckUtc, DateTime utcNow) =>
        enabled && (lastCheckUtc is null || utcNow - lastCheckUtc.Value >= AutoUpdateInterval);

    public static bool ShouldNotifyAutomaticUpdate(string? ignoredVersion, UpdateCheckResult result)
    {
        if (result.Status != UpdateCheckStatus.UpdateAvailable) return false;
        if (!string.IsNullOrWhiteSpace(result.LatestVersion) &&
            string.Equals(ignoredVersion, result.LatestVersion, StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    public static bool ShouldPromptForReview(string? reviewState, int successfulRoutes, DateTime? firstSeenUtc, DateTime? snoozeUntilUtc, DateTime utcNow)
    {
        if (!string.Equals(reviewState, "pending", StringComparison.OrdinalIgnoreCase))
            return false;
        if (successfulRoutes < ReviewMinSuccessfulRoutes)
            return false;
        if (firstSeenUtc is not DateTime firstSeen || utcNow - firstSeen < ReviewMinUsageAge)
            return false;
        if (snoozeUntilUtc is DateTime snooze && utcNow < snooze)
            return false;
        return true;
    }

    public static bool TryParseReleaseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string cleaned = tag.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V')) cleaned = cleaned[1..];
        int cut = cleaned.IndexOfAny(['-', '+']);
        if (cut >= 0) cleaned = cleaned[..cut];
        if (!Version.TryParse(cleaned, out var parsed) || parsed is null) return false;
        version = NormalizeVersion(parsed);
        return true;
    }

    public static Version NormalizeVersion(Version version) => new(
        Math.Max(0, version.Major),
        Math.Max(0, version.Minor),
        Math.Max(0, version.Build),
        Math.Max(0, version.Revision));

    public static bool IsNewerVersion(Version remote, Version current) =>
        NormalizeVersion(remote) > NormalizeVersion(current);

    public static UpdateCheckResult ParseGitHubReleaseJson(string json, Version currentVersion)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
            return new(UpdateCheckStatus.UpToDate, null, GitHubLatestWebUri, null, false);
        if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
            return new(UpdateCheckStatus.UpToDate, null, GitHubLatestWebUri, null, false);
        string? tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        if (!TryParseReleaseVersion(tag, out var remoteVersion))
            return new(UpdateCheckStatus.Failed, null, GitHubLatestWebUri, "Unrecognized release tag.", false);

        string url = GitHubLatestWebUri;
        if (root.TryGetProperty("html_url", out var urlElement) && urlElement.GetString() is string candidate &&
            candidate.StartsWith("https://github.com/swahex/A2dpSinkRouter/", StringComparison.OrdinalIgnoreCase))
            url = candidate;

        string latestDisplay = remoteVersion.Revision > 0 ? remoteVersion.ToString(4) : remoteVersion.ToString(3);
        return IsNewerVersion(remoteVersion, currentVersion)
            ? new(UpdateCheckStatus.UpdateAvailable, latestDisplay, url, null, false)
            : new(UpdateCheckStatus.UpToDate, latestDisplay, url, null, false);
    }

    public static bool IsAllowedExternalUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
         url.StartsWith("ms-windows-store://", StringComparison.OrdinalIgnoreCase));
}
