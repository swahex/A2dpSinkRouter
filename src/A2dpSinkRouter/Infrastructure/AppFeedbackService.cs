using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Services.Store;

namespace A2dpSinkRouter.Infrastructure;

internal static class AppFeedbackService
{
    public const string StoreReviewUri = AppFeedbackPolicy.StoreReviewUri;
    public const string StoreProductUri = AppFeedbackPolicy.StoreProductUri;
    public const string StoreWebUri = AppFeedbackPolicy.StoreWebUri;
    public const string GitHubRepoUri = AppFeedbackPolicy.GitHubRepoUri;
    public const string GitHubLatestWebUri = AppFeedbackPolicy.GitHubLatestWebUri;
    public static readonly TimeSpan ReviewSnoozeDuration = AppFeedbackPolicy.ReviewSnoozeDuration;

    private static readonly Lazy<bool> StoreBuildFlag = new(DetectStoreDistribution);
    private static readonly HttpClient Http = CreateHttpClient();

    public static bool IsStoreDistribution => StoreBuildFlag.Value;

    public static Version CurrentVersion => typeof(AppFeedbackService).Assembly.GetName().Version ?? new Version(0, 4, 7, 0);

    public static string DisplayVersion => CurrentVersion.ToString(IsStoreDistribution ? 4 : 3);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("A2dpSinkRouter", DisplayVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static bool DetectStoreDistribution()
    {
        var distribution = typeof(AppFeedbackService).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "Distribution")?.Value;
        if (string.Equals(distribution, "Store", StringComparison.OrdinalIgnoreCase)) return true;
        uint length = 0;
        int result = GetCurrentPackageFullName(ref length, null);
        return result is 0 or 122;
    }

    public static bool ShouldCheckUpdateAutomatically(Settings settings, DateTime utcNow) =>
        AppFeedbackPolicy.ShouldCheckUpdateAutomatically(settings.CheckUpdatesOnStart, settings.LastUpdateCheckUtc, utcNow);

    public static bool ShouldNotifyAutomaticUpdate(Settings settings, UpdateCheckResult result) =>
        AppFeedbackPolicy.ShouldNotifyAutomaticUpdate(settings.IgnoredUpdateVersion, result);

    public static bool ShouldPromptForReview(Settings settings, DateTime utcNow) =>
        AppFeedbackPolicy.ShouldPromptForReview(settings.ReviewPromptState, settings.SuccessfulRouteCount, settings.FirstSeenUtc, settings.ReviewPromptSnoozeUntilUtc, utcNow);

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(nint windowHandle, CancellationToken cancellation)
    {
        if (IsStoreDistribution)
        {
            try
            {
                var context = StoreContext.GetDefault();
                if (windowHandle != 0) WinRT.Interop.InitializeWithWindow.Initialize(context, windowHandle);
                var updates = await context.GetAppAndOptionalStorePackageUpdatesAsync().AsTask(cancellation);
                return updates.Count > 0
                    ? new(UpdateCheckStatus.UpdateAvailable, null, StoreProductUri, null, true)
                    : new(UpdateCheckStatus.UpToDate, null, StoreProductUri, null, true);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return new(UpdateCheckStatus.Failed, null, StoreProductUri, ex.Message, true);
            }
        }

        try
        {
            using var response = await Http.GetAsync(AppFeedbackPolicy.GitHubLatestApiUri, cancellation);
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync(cancellation);
            return AppFeedbackPolicy.ParseGitHubReleaseJson(json, CurrentVersion);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new(UpdateCheckStatus.Failed, null, GitHubLatestWebUri, ex.Message, false);
        }
    }

    public static async Task<bool> RequestRateAndReviewAsync(nint windowHandle)
    {
        if (IsStoreDistribution)
        {
            try
            {
                var context = StoreContext.GetDefault();
                if (windowHandle != 0) WinRT.Interop.InitializeWithWindow.Initialize(context, windowHandle);
                var result = await context.RequestRateAndReviewAppAsync().AsTask();
                if (result.Status == StoreRateAndReviewStatus.Succeeded) return true;
                if (result.Status == StoreRateAndReviewStatus.CanceledByUser) return false;
            }
            catch { }
        }
        return OpenUrlWithFallback(StoreReviewUri, StoreWebUri);
    }

    public static bool OpenUrl(string url)
    {
        if (!AppFeedbackPolicy.IsAllowedExternalUrl(url)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public static bool OpenUrlWithFallback(string primaryUrl, string fallbackUrl) =>
        OpenUrl(primaryUrl) || OpenUrl(fallbackUrl);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint length, StringBuilder? fullName);
}
