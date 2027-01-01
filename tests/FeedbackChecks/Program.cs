using A2dpSinkRouter.Infrastructure;

static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }

try
{
    Require(AppFeedbackPolicy.TryParseReleaseVersion("v0.4.8", out var v048) && v048 == new Version(0, 4, 8, 0),
        "Failed to parse tagged 3-part version");
    Require(AppFeedbackPolicy.TryParseReleaseVersion("V1.4.7.0", out var v1470) && v1470 == new Version(1, 4, 7, 0),
        "Failed to parse 4-part version");
    Require(!AppFeedbackPolicy.TryParseReleaseVersion("not-a-version", out _),
        "Invalid version tag should fail parsing");
    Require(AppFeedbackPolicy.IsNewerVersion(new Version(0, 4, 8), new Version(0, 4, 7, 0)),
        "0.4.8 should be newer than 0.4.7.0");
    Require(!AppFeedbackPolicy.IsNewerVersion(new Version(0, 4, 7), new Version(0, 4, 7, 0)),
        "Equal versions should not report update available");
    Require(!AppFeedbackPolicy.IsNewerVersion(new Version(0, 4, 6), new Version(0, 4, 7)),
        "Older remote version should not report update available");
    Console.WriteLine("PASS version parsing and semantic comparisons");

    var newer = AppFeedbackPolicy.ParseGitHubReleaseJson(
        """{"tag_name":"v0.4.8","html_url":"https://github.com/swahex/A2dpSinkRouter/releases/tag/v0.4.8","draft":false,"prerelease":false}""",
        new Version(0, 4, 7, 0));
    Require(newer.Status == UpdateCheckStatus.UpdateAvailable && newer.LatestVersion == "0.4.8" &&
        newer.ActionUrl == "https://github.com/swahex/A2dpSinkRouter/releases/tag/v0.4.8",
        "Newer GitHub release was not detected accurately");

    var untrustedUrl = AppFeedbackPolicy.ParseGitHubReleaseJson(
        """{"tag_name":"v0.4.8","html_url":"https://evil.example/payload.exe","draft":false,"prerelease":false}""",
        new Version(0, 4, 7, 0));
    Require(untrustedUrl.ActionUrl == AppFeedbackPolicy.GitHubLatestWebUri,
        "Untrusted release URL must fall back to official GitHub releases URL");

    var same = AppFeedbackPolicy.ParseGitHubReleaseJson(
        """{"tag_name":"v0.4.7","html_url":"https://github.com/swahex/A2dpSinkRouter/releases/tag/v0.4.7","draft":false,"prerelease":false}""",
        new Version(0, 4, 7, 0));
    Require(same.Status == UpdateCheckStatus.UpToDate, "Current release must report up to date");

    var prerelease = AppFeedbackPolicy.ParseGitHubReleaseJson(
        """{"tag_name":"v0.5.0-beta.1","html_url":"https://github.com/swahex/A2dpSinkRouter/releases/tag/v0.5.0-beta.1","draft":false,"prerelease":true}""",
        new Version(0, 4, 7, 0));
    Require(prerelease.Status == UpdateCheckStatus.UpToDate, "Prereleases must not trigger stable update prompts");
    Console.WriteLine("PASS GitHub release parsing, URL validation and prerelease filtering");

    var now = new DateTime(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);
    Require(AppFeedbackPolicy.ShouldCheckUpdateAutomatically(true, null, now),
        "First automatic update check should run when enabled");
    Require(!AppFeedbackPolicy.ShouldCheckUpdateAutomatically(false, null, now),
        "Disabled automatic update check must not run");
    Require(!AppFeedbackPolicy.ShouldCheckUpdateAutomatically(true, now.AddHours(-6), now),
        "Automatic update check must throttle within 24 hours");
    Require(AppFeedbackPolicy.ShouldCheckUpdateAutomatically(true, now.AddHours(-25), now),
        "Automatic update check should resume after 24 hours");
    Require(!AppFeedbackPolicy.ShouldNotifyAutomaticUpdate("0.4.8", newer),
        "Skipped version must not notify automatically");
    Require(AppFeedbackPolicy.ShouldNotifyAutomaticUpdate("0.4.7", newer),
        "Newer unskipped version must notify automatically");
    Console.WriteLine("PASS automatic update throttling and skipped-version suppression");

    Require(!AppFeedbackPolicy.ShouldPromptForReview("pending", 2, now.AddDays(-10), null, now),
        "Must not prompt before minimum successful routes");
    Require(!AppFeedbackPolicy.ShouldPromptForReview("pending", 5, now.AddDays(-1), null, now),
        "Must not prompt before minimum usage age");
    Require(AppFeedbackPolicy.ShouldPromptForReview("pending", 3, now.AddDays(-3), null, now),
        "Eligible pending user should be prompted");
    Require(!AppFeedbackPolicy.ShouldPromptForReview("pending", 5, now.AddDays(-10), now.AddDays(5), now),
        "Snoozed user must not be prompted early");
    Require(AppFeedbackPolicy.ShouldPromptForReview("pending", 5, now.AddDays(-20), now.AddMinutes(-1), now),
        "Expired snooze should allow prompting again");
    Require(!AppFeedbackPolicy.ShouldPromptForReview("rated", 10, now.AddDays(-30), null, now),
        "Rated user must never be prompted again");
    Require(!AppFeedbackPolicy.ShouldPromptForReview("dismissed", 10, now.AddDays(-30), null, now),
        "Dismissed user must never be prompted again");
    Console.WriteLine("PASS review prompt eligibility, snooze and dismissal rules");

    Require(AppFeedbackPolicy.IsAllowedExternalUrl("https://github.com/swahex/A2dpSinkRouter"), "HTTPS URL must be allowed");
    Require(AppFeedbackPolicy.IsAllowedExternalUrl("ms-windows-store://review/?ProductId=9nh7kcmvkcv3"), "Store URI must be allowed");
    Require(!AppFeedbackPolicy.IsAllowedExternalUrl("file:///C:/Windows/notepad.exe"), "File URI must be rejected");
    Require(!AppFeedbackPolicy.IsAllowedExternalUrl("cmd.exe"), "Arbitrary command must be rejected");
    Console.WriteLine("PASS external URL scheme allowlist");
}
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
return 0;
