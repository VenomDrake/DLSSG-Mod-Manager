using System.Windows;
using System.Windows.Controls;
using DlssgManager.Core;
using DlssgManager.Desktop;
using Localization = DlssgManager.Desktop.Localization;

internal static partial class Program
{
    private static void CheckPackageUpdates(MainWindow window, GameScan sample, ReleasePackage reviewed)
    {
        var record = new InstallationRecord
        {
            Provider = ModProvider.Sm86, Version = reviewed.Release.Version, ReleaseId = reviewed.Release.ReleaseId,
            AssetId = reviewed.Release.AssetId, PackageSha256 = reviewed.Release.Sha256, RenderingExe = sample.RenderingExe!
        };
        var integrity = new InstallationVerification(record, [new("version.dll", IntegrityState.Intact, "hash", "hash")]);
        var scan = sample with
        {
            ModState = ModState.Managed, InstalledVersion = record.Version, RuntimeVersion = "312.0.0",
            Checks = [new("game_scan", CheckLevel.Pass), new("render_exe", CheckLevel.Pass), new("exe_x64", CheckLevel.Pass),
                new("game_dlssg", CheckLevel.Pass), new("runtime_generation", CheckLevel.Pass), new("package_ready", CheckLevel.Pass)]
        };
        var pending = reviewed.Release with { Version = "0.5.0", ReleaseId = 2, AssetId = 2 };
        Set(window, "_provider", ModProvider.Sm86);
        Set(window, "_record", record);
        Set(window, "_integrity", integrity);
        Set(window, "_scan", scan);
        Set(window, "_package", reviewed);
        Set(window, "_pendingRelease", pending);
        Set(window, "_updateState", UpdateState.Downloaded);
        Refresh(window);
        var install = Find<Button>(window, "InstallButton");
        var notice = Find<TextBlock>(window, "PackageNotice");
        var title = Find<TextBlock>(window, "GameSupportTitle");
        var next = Find<TextBlock>(window, "NextActionText");
        Check(install.IsEnabled && Equals(install.Content, Localization.Get("apply_options"))
            && notice.Text.Contains("0.5.0") && notice.Text.Contains("0.4.2"), "reviewed fallback can apply settings with both versions shown");
        Check(next.Text != Localization.Get("up_to_date"), "reviewed fallback is never labelled the newest release");

        var check = (Task)typeof(MainWindow).GetMethod("CheckPackagesAsync", Private)!.Invoke(window, [false])!;
        WaitUntil(() => Get(window, "_packageCheck") is not null);
        Check(Get(window, "_operation") is null && install.IsEnabled && Find<Button>(window, "LaunchButton").IsEnabled &&
            Find<Button>(window, "VerifyButton").IsEnabled && Find<Button>(window, "HistoryButton").IsEnabled,
            "refreshing the feed leaves the existing verified package, launch and backup operations available");
        Click(Find<Button>(window, "CancelButton"));
        WaitUntil(() => check.IsCompleted);

        Set(window, "_package", reviewed with { Release = pending, SupportedLayout = false, Checks = [new("package_layout", CheckLevel.Blocked)] });
        var noPackage = scan with { Checks = scan.Checks.Select(c => c.Code == "package_ready" ? c with { Level = CheckLevel.Blocked } : c).ToArray() };
        Set(window, "_scan", noPackage);
        Refresh(window);
        Check(!install.IsEnabled && title.Text == Localization.Get("pkg_installed_usable")
            && next.Text == title.Text && Find<Button>(window, "LaunchButton").IsEnabled &&
            Find<Button>(window, "VerifyButton").IsEnabled && Find<Button>(window, "HistoryButton").IsEnabled,
            "unsupported update leaves a healthy installation playable with maintenance and backups");
        Check(Find<ItemsControl>(window, "ImportantChecksList").Items.Count == 0 &&
            Find<TextBlock>(window, "QuickSummaryText").Visibility == Visibility.Collapsed, "pending-only checks do not imply a globally blocked game");

        Set(window, "_scan", noPackage with { Checks = [..noPackage.Checks, new("anticheat", CheckLevel.Blocked)] });
        Refresh(window);
        Check(!install.IsEnabled && title.Text == Localization.Get("support_install_blocked")
            && Find<ItemsControl>(window, "ImportantChecksList").Items.Count > 0, "an independent game blocker remains visible");
        Set(window, "_scan", scan);
        Set(window, "_package", reviewed with { Release = reviewed.Release with { Version = "0.4.1" } });
        Refresh(window);
        Check(!install.IsEnabled && notice.Text.Contains(Localization.Get("pkg_prevent_downgrade")), "fallback cannot downgrade the game");

        Set(window, "_scan", noPackage with { ModState = ModState.NotInstalled, InstalledVersion = null });
        Set(window, "_record", null!); Set(window, "_integrity", null!);
        Set(window, "_package", reviewed with { Release = pending, SupportedLayout = false });
        Refresh(window);
        Check(!install.IsEnabled && title.Text == Localization.Get("pkg_update_pending"), "a fresh game waits for a verified package");
        Set(window, "_pendingRelease", null!);
        Set(window, "_package", reviewed);
        Invoke(window, "ResetGameAnalysis", true);
    }
}
