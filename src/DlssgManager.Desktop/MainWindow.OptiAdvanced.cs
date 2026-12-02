using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class MainWindow
{
    private readonly OptiPatcherReleaseService _optiPatcherReleases = new(Path.Combine(App.DataDirectory, "optipatcher-cache"));
    private OptiPatcherPackage? _optiPatcherPackage;
    private UpdateState? _optiPatcherState;
    private PackageIssue _optiPatcherIssue;
    private bool _optiAdvancedReady;

    private void InitializeOptiAdvanced()
    {
        var style = new Style(typeof(ComboBoxItem), (Style)FindResource(typeof(ComboBoxItem)));
        style.Setters.Add(new Setter(IsEnabledProperty, new Binding(nameof(Choice.Enabled))));
        OptiFsr4ModelPicker.ItemContainerStyle = style;
        _optiAdvancedReady = true;
        RefreshOptiAdvancedUi();
    }

    private string OptiValue(ComboBox picker) => _provider == ModProvider.OptiScaler ? Value(picker, "auto") : "auto";

    private static Choice[] TriStateChoices() =>
    [new("auto", Localization.Get("hud_auto")), new("true", Localization.Get("opti_on")), new("false", Localization.Get("opti_off"))];

    private void FillOptiAdvancedChoices()
    {
        foreach (var picker in new[] { OptiFsr4UpgradePicker, OptiXeSSPipelinesPicker, OptiXeSSHeapsPicker, OptiCasPicker, OptiHudFixPicker })
            Fill(picker, TriStateChoices(), "auto");
        Fill(OptiFsr4PresetPicker, new[] { new Choice("auto", Localization.Get("hud_auto")) }
            .Concat(Enumerable.Range(0, 6).Select(number => new Choice(number.ToString(), Localization.Get("opti_fsr4_preset" + number)))), "auto");
        FillFsr4Models();
    }

    private void FillFsr4Models()
    {
        var changing = _changingChoices;
        _changingChoices = true;
        try
        {
            var available = OptiScalerAdvancedSupport.AvailableFsr4Models(_hardware);
            // Keep every option visible, including an incompatible persisted selection;
            // do not silently replace it with Auto after a hardware or language refresh.
            Fill(OptiFsr4ModelPicker,
            [new("auto", Localization.Get("hud_auto")),
             new("1", "1 · INT8 (RDNA 3/4)") { Enabled = available.Contains("1") },
             new("2", "2 · INT8 (RDNA 2)") { Enabled = available.Contains("2") },
             new("3", "3 · INT8 Lite (APU)") { Enabled = available.Contains("3") }], "auto");
        }
        finally { _changingChoices = changing; }
    }

    private void ApplyOptiAdvancedOptions(ModOptions options)
    {
        Select(OptiFsr4UpgradePicker, options.OptiFsr4Upgrade);
        Select(OptiFsr4ModelPicker, options.OptiFsr4Model);
        Select(OptiFsr4PresetPicker, options.OptiFsr4Preset);
        Select(OptiXeSSPipelinesPicker, options.OptiXeSSBuildPipelines);
        Select(OptiXeSSHeapsPicker, options.OptiXeSSCreateHeaps);
        Select(OptiCasPicker, options.OptiCas);
        Select(OptiHudFixPicker, options.OptiHudFix);
        OptiSharpnessInput.Text = options.OptiSharpness;
        OptiPatcherCheck.IsChecked = options.OptiPatcherEnabled;
    }

    private async Task UpdateOptiPatcherPackageAsync(CancellationToken token)
    {
        try
        {
            var result = await _optiPatcherReleases.EnsureLatestAsync(Progress(), token);
            _optiPatcherPackage = result.Package;
            _optiPatcherState = result.State;
            _optiPatcherIssue = result.Issue;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or InvalidDataException or HttpRequestException or JsonException or
            UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException)
        {
            _optiPatcherIssue = UpdateResult.ClassifyFailure(error);
            _optiPatcherPackage = await _optiPatcherReleases.LoadCachedAsync(token);
            _optiPatcherState = _optiPatcherPackage is null ? UpdateState.Failed : UpdateState.OfflineCache;
            SaveError(error);
        }
        RefreshOptiAdvancedUi();
    }

    private IReadOnlyList<CheckResult> OptiPatcherChecks()
    {
        if (_provider != ModProvider.OptiScaler || OptiPatcherCheck.IsChecked != true) return [];
        var checks = new List<CheckResult>();
        if (_optiPatcherPackage is null) checks.Add(new("opti_patcher_missing", CheckLevel.Blocked));
        else checks.AddRange(_optiPatcherPackage.Checks);
        if (_scan is null) checks.Add(new("opti_patcher_game", CheckLevel.Blocked, Localization.Get("select_game_first")));
        else
        {
            checks.AddRange(OptiPatcherSupport.Assess(_scan, _optiPatcherPackage?.Release.Version ?? "unknown").Checks);
            if (_scan.RenderingDirectory is { } directory)
                checks.AddRange(InstallService.EvaluateOptiPatcherConflicts(directory, _record));
        }
        return checks;
    }

    private bool IsOptiPatcherCurrent()
    {
        if (_provider != ModProvider.OptiScaler) return true;
        var enabled = OptiPatcherCheck.IsChecked == true;
        if (!enabled) return _record?.Options.OptiPatcherEnabled != true;
        if (_record?.Options.OptiPatcherEnabled != true || _record.OptiPatcherRelease is not { } installed ||
            _optiPatcherPackage is not { SupportedLayout: true } package ||
            _optiPatcherState is not (UpdateState.UpToDate or UpdateState.Downloaded)) return false;
        return installed.ReleaseId == package.Release.ReleaseId && installed.AssetId == package.Release.AssetId &&
            string.Equals(installed.Sha256, package.Release.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshOptiAdvancedUi()
    {
        if (OptiPatcherStatusText is null) return;
        FillFsr4Models();
        var package = _optiPatcherPackage;
        OptiPatcherPackageText.Text = package is null ? "—" : "OptiPatcher " + package.Release.Version + " · " +
            (OptiPatcherReleaseService.ReviewedSourceCommit(package.Release.Version)?[..7] ?? "?") +
            (package.Release.Version == "rolling" ? " · " + OptiPatcherReleaseService.ReviewedRollingBuildDate : "");
        var key = package is null ? _optiPatcherState is null ? "opti_patcher_checking" : "opti_patcher_missing"
            : !package.SupportedLayout ? "opti_patcher_unknown"
            : OptiPatcherCheck.IsChecked != true ? _record?.Options.OptiPatcherEnabled == true ? "opti_patcher_identity" : "opti_patcher_off"
            : _optiPatcherState == UpdateState.OfflineCache ? "offline_cache"
            : _optiPatcherState == UpdateState.Failed ? "update_failed"
            : IsOptiPatcherCurrent() ? "up_to_date" : "opti_patcher_identity";
        OptiPatcherStatusText.Text = Localization.Get(key);
        if (OptiPatcherCheck.IsChecked == true && _scan is not null)
        {
            var assessment = OptiPatcherSupport.Assess(_scan, package?.Release.Version ?? "unknown");
            if (!assessment.CanInstall) OptiPatcherStatusText.Text += "\n" + Localization.Get("opti_patcher_game");
            else OptiPatcherStatusText.Text += "\n" + Localization.Get("opti_patcher_version");
        }
        if (_provider == ModProvider.OptiScaler && _record is { State: "Installed", Options.OptiPatcherEnabled: true } &&
            _verification is { PartialLog: false, OptiPatcherLoaded: true, LogTimestamp: { } loggedAt } && loggedAt >= _record.InstalledAt)
            OptiPatcherStatusText.Text += "\n" + Localization.Get(_verification.OptiPatcherPatched ? "opti_patcher_log_patched" : "opti_patcher_log_loaded") +
                " (" + _record.OptiPatcherRelease?.Version + ")";
    }

    private void RefreshOptiAdvancedChecks()
    {
        if (!_optiAdvancedReady || _changingChoices || _provider != ModProvider.OptiScaler) return;
        RenderChecks();
        RefreshButtons();
        RefreshOptiAdvancedUi();
        RefreshGameSupport();
    }

    private void OptiAdvanced_Changed(object sender, SelectionChangedEventArgs e) => RefreshOptiAdvancedChecks();
    private void OptiSharpness_Changed(object sender, TextChangedEventArgs e) => RefreshOptiAdvancedChecks();
    private void OptiPatcher_Changed(object sender, RoutedEventArgs e) => RefreshOptiAdvancedChecks();
    private async void OptiPatcherRefresh_Click(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        await UpdateOptiPatcherPackageAsync(token);
        RenderChecks();
        RefreshButtons();
    });

    private string OptiAdvancedSummary(ModOptions options)
    {
        var values = new (string Key, string Value)[]
        {
            ("opti_fsr4_upgrade", options.OptiFsr4Upgrade), ("opti_fsr4_model", options.OptiFsr4Model),
            ("opti_fsr4_preset", options.OptiFsr4Preset), ("opti_xess_pipelines", options.OptiXeSSBuildPipelines),
            ("opti_xess_heaps", options.OptiXeSSCreateHeaps), ("opti_cas", options.OptiCas),
            ("opti_sharpness", options.OptiSharpness), ("opti_hudfix", options.OptiHudFix)
        };
        var changes = values.Where(value => value.Value != "auto").Select(value => Localization.Get(value.Key) + ": " +
            (value.Value is "true" or "false" ? Localization.Get(value.Value == "true" ? "opti_on" : "opti_off") : value.Value)).ToArray();
        var advanced = changes.Length == 0 ? Localization.Get("opti_advanced_title") + ": " + Localization.Get("hud_auto") : string.Join("\n", changes);
        return advanced + "\nOptiPatcher: " + Localization.Get(options.OptiPatcherEnabled ? "opti_on" : "opti_off") +
            (options.OptiPatcherEnabled ? " · " + _optiPatcherPackage?.Release.Version : "");
    }
}
