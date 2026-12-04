using System.Windows;
using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class MainWindow
{
    private ReleaseInfo? _pendingRelease;
    private ReleaseInfo? _pendingPatcherRelease;
    private CancellationTokenSource? _packageCheck;
    private Task _packageCheckTask = Task.CompletedTask;
    private TaskCompletionSource _foregroundCompleted = new();
    private bool _closing;

    private Task CheckPackagesAsync(bool patcherOnly = false)
    {
        _packageCheck?.Cancel();
        var check = new CancellationTokenSource();
        _packageCheck = check;
        var task = RefreshPackagesAsync(check, _provider, _anrVariant, patcherOnly);
        _packageCheckTask = _packageCheckTask.IsCompleted ? task : Task.WhenAll(_packageCheckTask, task);
        RefreshSummaries();
        return task;
    }

    private async Task RefreshPackagesAsync(CancellationTokenSource check, ModProvider provider, string variant, bool patcherOnly)
    {
        var token = check.Token;
        try
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            var main = patcherOnly ? Task.CompletedTask : RefreshBasePackageAsync(provider, variant, token);
            var addon = provider == ModProvider.OptiScaler ? RefreshPatcherAsync(token) : Task.CompletedTask;
            await Task.WhenAll(main, addon);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (_packageCheck == check && !_closing && _operation is null) SetStatus("canceled");
        }
        catch (Exception error) { SaveError(error); }
        finally
        {
            if (_packageCheck == check)
            {
                _packageCheck = null;
                if (!_closing)
                {
                    RefreshSummaries();
                    RenderChecks();
                }
            }
            check.Dispose();
        }
    }

    private async Task RefreshBasePackageAsync(ModProvider provider, string variant, CancellationToken token)
    {
        if (_package is null)
        {
            var cached = await Task.Run(() => provider switch
            {
                ModProvider.Anr => _anrReleases.LoadCachedAsync(variant, token),
                ModProvider.OptiScaler => _optiReleases.LoadCachedAsync(token),
                _ => _releases.LoadCachedAsync(token)
            }, token);
            if (cached is { SupportedLayout: true }) await ApplyPackageAsync(new(UpdateState.OfflineCache, cached), token);
        }
        var result = await Task.Run(() => provider switch
        {
            ModProvider.Anr => _anrReleases.EnsureLatestAsync(variant, cancellationToken: token),
            ModProvider.OptiScaler => _optiReleases.EnsureLatestAsync(cancellationToken: token),
            _ => _releases.EnsureLatestAsync(cancellationToken: token)
        }, token);
        await ApplyPackageAsync(result, token);
    }

    private async Task ApplyPackageAsync(UpdateResult result, CancellationToken token)
    {
        bool rescan = _package?.Release != result.Package?.Release || _package?.SupportedLayout != result.Package?.SupportedLayout;
        GameScan? selected = null;
        AnalyzedGame? inspected = null;
        while (true)
        {
            // Publish a matching scan and package together, between any user-initiated file operations.
            while (_operation is not null) await _foregroundCompleted.Task.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (!rescan || _scan is null || ReferenceEquals(selected, _scan)) break;
            selected = _scan;
            inspected = await InspectGameAsync(FolderPath.Text.Trim().Trim('"'), _selectedExe, _provider, result.Package, token);
        }
        if (inspected is not null && _scan is not null && SelectGameVariant(inspected))
        {
            // The new variant check owns the next result. Leave this scan usable for local actions.
            ShowAnalyzedGame(inspected, restoreRecordedOptions: false);
            return;
        }
        _package = result.Package;
        _pendingRelease = result.PendingRelease;
        _updateState = result.State;
        _packageIssue = result.Issue;
        if (inspected is not null && _scan is not null)
            ShowAnalyzedGame(inspected, restoreRecordedOptions: false);
        else
        {
            RefreshSummaries();
            RenderChecks();
        }
    }

    private async Task RefreshPatcherAsync(CancellationToken token)
    {
        if (_optiPatcherPackage is null)
        {
            var cached = await Task.Run(() => _optiPatcherReleases.LoadCachedAsync(token), token);
            if (cached is { SupportedLayout: true }) await ApplyPatcherAsync(new(UpdateState.OfflineCache, cached), token);
        }
        var result = await Task.Run(() => _optiPatcherReleases.EnsureLatestAsync(cancellationToken: token), token);
        await ApplyPatcherAsync(result, token);
    }

    private async Task ApplyPatcherAsync(OptiPatcherUpdateResult result, CancellationToken token)
    {
        while (_operation is not null) await _foregroundCompleted.Task.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        _optiPatcherPackage = result.Package;
        _pendingPatcherRelease = result.PendingRelease;
        _optiPatcherState = result.State;
        _optiPatcherIssue = result.Issue;
        RefreshSummaries();
        RenderChecks();
    }

    private async Task DisposePackageServicesAsync()
    {
        await _packageCheckTask;
        _releases.Dispose();
        _anrReleases.Dispose();
        _optiReleases.Dispose();
        _optiPatcherReleases.Dispose();
    }

    private bool UsingPatcher => _provider == ModProvider.OptiScaler && OptiPatcherCheck.IsChecked == true;
    private bool HasPendingSelection => _pendingRelease is not null || _package is { SupportedLayout: false } ||
        UsingPatcher && (_pendingPatcherRelease is not null || _optiPatcherPackage is { SupportedLayout: false });

    private bool LatestSelectionVerified => !HasPendingSelection && _updateState is (UpdateState.UpToDate or UpdateState.Downloaded)
        && (!UsingPatcher || _optiPatcherState is UpdateState.UpToDate or UpdateState.Downloaded);

    private string CurrentInstallationStatus() => LatestSelectionVerified ? "up_to_date"
        : _record?.State == "Installed" && _integrity?.IsIntact == true ? "pkg_installed_usable"
        : _scan?.ModState == ModState.RecognizedManual ? "manual_install" : "managed_install";

    private bool WouldDowngrade() => InstallService.WouldDowngrade(_record, _package, UsingPatcher ? _optiPatcherPackage : null);
    private IEnumerable<CheckResult> DowngradeChecks() => WouldDowngrade() ? [new("pkg_prevent_downgrade", CheckLevel.Blocked)] : [];

    private static string DescribePending(ReleaseInfo pending, ReleaseInfo? available)
    {
        // Rolling tags can identify different artifacts. Distinguish those builds in the message.
        string Label(ReleaseInfo release) => pending.Version == available?.Version
            ? release.Version + " (" + (release.Sha256.Length >= 8 ? release.Sha256[..8] : "#" + release.AssetId) + ")" : release.Version;
        return available is null ? Localization.Get("pkg_update_pending") + " · " + pending.Version
            : string.Format(Localization.Get("pkg_available_fallback"), Label(pending), Label(available));
    }

    private string PendingPackageNotice()
    {
        var lines = new List<string>();
        var pending = _pendingRelease ?? (_package is { SupportedLayout: false } ? _package.Release : null);
        if (pending is not null)
            lines.Add(DescribePending(pending, _package is { SupportedLayout: true } ? _package.Release : null));
        var pendingAddon = _pendingPatcherRelease ?? (_optiPatcherPackage is { SupportedLayout: false } ? _optiPatcherPackage.Release : null);
        if (UsingPatcher && pendingAddon is not null)
            lines.Add("OptiPatcher · " + DescribePending(pendingAddon, _optiPatcherPackage is { SupportedLayout: true } ? _optiPatcherPackage.Release : null));
        if (_packageIssue is PackageIssue.Verification or PackageIssue.LocalAccess ||
            (_package is null && _packageIssue == PackageIssue.Unavailable))
            lines.Add(PackageIssueText(_packageIssue));
        if (UsingPatcher && (_optiPatcherIssue is PackageIssue.Verification or PackageIssue.LocalAccess ||
            (_optiPatcherPackage is null && _optiPatcherIssue == PackageIssue.Unavailable)))
            lines.Add("OptiPatcher · " + PackageIssueText(_optiPatcherIssue));
        if (WouldDowngrade()) lines.Add(Localization.Get("pkg_prevent_downgrade"));
        if (lines.Count > 0 && _record is { State: "Installed" })
            lines.Add(string.Format(Localization.Get("provider_installed"), ProviderName(_record.Provider) + " · " + _record.Version));
        return string.Join("\n", lines);
    }

    private static string PackageIssueText(PackageIssue issue) => Localization.Get(issue switch
    {
        PackageIssue.LocalAccess => "block_package_access",
        PackageIssue.Verification => "block_package_invalid",
        _ => "block_package_missing"
    });

    private string? PackageOnlyStatus()
    {
        bool intact = _record?.State == "Installed" && _integrity?.IsIntact == true;
        bool packageUnavailable = _package is null || UsingPatcher && _optiPatcherPackage is null;
        bool checking = _packageCheck is not null && packageUnavailable;
        bool downgrade = WouldDowngrade();
        if (_scan is null || _scan.Provider != _provider || _hardware is null) return null;
        if (!checking && !HasPendingSelection && !downgrade && !(intact && packageUnavailable)) return null;
        if (!downgrade && _package is { SupportedLayout: true } && (!UsingPatcher || _optiPatcherPackage is { SupportedLayout: true })) return null;
        if (_hardware.Checks.Any(c => c.Level == CheckLevel.Blocked) ||
            _package?.Checks.Any(c => c.Level == CheckLevel.Blocked && c.Code is not ("package_layout" or "opti_package_layout")) == true) return null;
        var gameChecks = _scan.Checks.Where(c => c.Code != "package_ready").ToArray();
        if (GameSupportAssessment.Evaluate(_scan with { Checks = gameChecks }).State != GameSupportState.RequirementsDetected) return null;
        foreach (var check in OptionChecks().Where(c => c.Level == CheckLevel.Blocked))
        {
            if (packageUnavailable && check.Code == "opti_patcher_missing") continue;
            if (check.Code is "opti_patcher_package_layout" or "opti_patcher_recipe") continue;
            if (check.Code == "opti_patcher_prechecks" && gameChecks.All(c => c.Level != CheckLevel.Blocked)) continue;
            if (check.Code == "opti_patcher_game" && _optiPatcherPackage is not { SupportedLayout: true } &&
                OptiPatcherReleaseService.ReviewedSourceCommit(PatcherAssessmentVersion()) is null) continue;
            return null;
        }
        if (_integrity is { HasMissing: true } or { HasProtectedChanges: true }) return null;
        return intact ? "pkg_installed_usable" : checking ? "checking_update" : "pkg_update_pending";
    }
}
