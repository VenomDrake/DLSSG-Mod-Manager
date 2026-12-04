using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DlssgManager.Core;
using Microsoft.Win32;

namespace DlssgManager.Desktop;

public partial class MainWindow : Window
{
    private readonly ReleaseService _releases = new(Path.Combine(App.DataDirectory, "cache"));
    private readonly AnrReleaseService _anrReleases = new(Path.Combine(App.DataDirectory, "anr-cache"));
    private readonly OptiScalerReleaseService _optiReleases = new(Path.Combine(App.DataDirectory, "optiscaler-cache"));
    private readonly InstallService _installer = new();
    private readonly GameScanner _scanner = new();
    private readonly HardwareService _hardwareService = new();
    private readonly SteamLibraryService _steamService = new();
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ReleasePackage? _package;
    private UpdateState? _updateState;
    private HardwareInfo? _hardware;
    private HardwareInfo? _rawHardware;
    private ModProvider _provider;
    private string _anrVariant = "full";
    private GameScan? _scan;
    private InstallationRecord? _record;
    private InstallationVerification? _integrity;
    private LogVerification? _verification;
    private IReadOnlyList<SteamGame> _steamGames = [];
    private CancellationTokenSource? _operation;
    private bool _changingChoices;
    private string _statusKey = "idle";
    private string _statusDetail = "";
    private string? _selectedExe;
    private bool _readOnly => App.IsLocalUiPreview || App.Arguments.Contains("--read-only");

    private sealed record Choice(string Value, string Label)
    {
        public bool Enabled { get; init; } = true;
        public override string ToString() => Label;
    }
    private sealed record CheckRow(string Title, string Detail, string Status, string Symbol, Brush Color);

    public MainWindow()
    {
        InitializeComponent();
        if (_readOnly) Title += " · " + Localization.Get("ui_preview_title");
        PreviewNotice.Visibility = _readOnly ? Visibility.Visible : Visibility.Collapsed;
        PrereleaseNotice.Visibility = App.DisplayVersion.Contains('-') ? Visibility.Visible : Visibility.Collapsed;
        _changingChoices = true;
        LanguagePicker.ItemsSource = Localization.Languages;
        LanguagePicker.SelectedItem = Localization.Languages.First(l => l.Code == Localization.Current);
        _changingChoices = false;
        InitializeProvider();
        RebuildChoices();
        InitializeTutorial();
        InitializeOptiAdvanced();
        FlowDirection = Localization.Direction;
        FolderPath.FlowDirection = FlowDirection.LeftToRight;
        Localization.Changed += LanguageChanged;
        _logTimer.Tick += (_, _) => ReadLog(false);
        InitializeManagerUpdates();
        RefreshPreviewDashboard();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var startup = RunAsync(async token =>
        {
            await InspectHardwareAsync(token);
            await DiscoverSteamAsync(token);
            var index = Array.IndexOf(App.Arguments, "--game");
            if (index >= 0 && index + 1 < App.Arguments.Length)
            {
                FolderPath.Text = App.Arguments[index + 1];
                await AnalyzeAsync(token);
            }
            else SetStatus("idle");
        });
        _ = CheckPackagesAsync();
        _ = CheckManagerUpdatesAsync();
        await startup;
        ShowManagerUpdateResult();
        if (!_readOnly) _managerUpdateTimer.Start();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, string? compactErrorKey = null)
    {
        if (_operation is not null) return;
        _operation = new CancellationTokenSource();
        _foregroundCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        OperationBar.Visibility = Visibility.Visible;
        OperationBar.IsIndeterminate = true;
        CancelButton.Visibility = Visibility.Visible;
        RefreshButtons();
        try { await action(_operation.Token); }
        catch (OperationCanceledException) { SetStatus("canceled"); }
        catch (Exception error)
        {
            SetStatus(compactErrorKey ?? "operation_failed", compactErrorKey is null ? Localization.Get(error.Message) : "");
            SaveError(error);
            if (compactErrorKey is null)
                MessageBox.Show(this, Localization.Get("operation_failed") + "\n\n" + Localization.Get(error.Message),
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _operation.Dispose();
            _operation = null;
            _foregroundCompleted.TrySetResult();
            OperationBar.Visibility = Visibility.Collapsed;
            CancelButton.Visibility = Visibility.Collapsed;
            RefreshButtons();
        }
    }

    private IProgress<OperationProgress> Progress() => new Progress<OperationProgress>(p =>
    {
        SetStatus(p.Stage, p.Detail);
        OperationBar.IsIndeterminate = p.Percent is null;
        if (p.Percent is not null) OperationBar.Value = Math.Clamp(p.Percent.Value, 0, 100);
    });

    private async Task InspectHardwareAsync(CancellationToken token)
    {
        SetStatus("hardware_checking");
        _rawHardware = await _hardwareService.InspectAsync(token);
        AdaptHardware();
        SetStatus("idle");
    }

    private void AdaptHardware()
    {
        if (_rawHardware is null) return;
        _hardware = _provider switch
        {
            ModProvider.Anr => AnrSupport.AdaptHardware(_rawHardware),
            ModProvider.OptiScaler => OptiScalerSupport.AdaptHardware(_rawHardware),
            _ => _rawHardware
        };
        RefreshSummaries();
        RenderChecks();
    }

    private async Task DiscoverSteamAsync(CancellationToken token)
    {
        _steamGames = await _steamService.DiscoverAsync(token);
        _changingChoices = true;
        SteamPicker.ItemsSource = _steamGames;
        _changingChoices = false;
        SteamPicker.ToolTip = Localization.Get(_steamGames.Count == 0 ? "no_steam_games" : "steam_library");
    }

    private sealed record AnalyzedGame(GameScan Scan, InstallationRecord? Record, InstallationVerification? Integrity);

    private async Task<AnalyzedGame> InspectGameAsync(string input, string? exe, ModProvider provider, ReleasePackage? package, CancellationToken token)
    {
        var scan = await _scanner.ScanAsync(input, package, exe, token, provider).ConfigureAwait(false);
        InstallationRecord? record = null;
        InstallationVerification? integrity = null;
        if (scan.RenderingDirectory is { } directory)
        {
            try
            {
                record = await _installer.ReadRecordAsync(directory, token).ConfigureAwait(false);
                if (record is not null) integrity = await _installer.VerifyInstallationAsync(directory, token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                SaveError(error);
                scan = scan with { Checks = [..scan.Checks, new("mod_record", CheckLevel.Blocked, error.Message)] };
            }
        }
        token.ThrowIfCancellationRequested();
        return new(scan, record, integrity);
    }

    private bool SelectGameVariant(AnalyzedGame game)
    {
        if (_provider != ModProvider.Anr) return false;
        // Switching a manager-owned standalone installation uses the full ANR package.
        var variant = game.Record?.Provider == ModProvider.OptiScaler ? "full" : AnrSupport.RequiredVariant(game.Scan);
        if (_anrVariant == variant) return false;
        _anrVariant = variant;
        _package = null;
        _pendingRelease = null;
        _packageIssue = PackageIssue.None;
        _updateState = null;
        _ = CheckPackagesAsync();
        return true;
    }

    private async Task AnalyzeAsync(CancellationToken token)
    {
        SetStatus("analyzing");
        _gameSupportAnalyzing = true;
        ResetGameAnalysis(false);
        AnalyzedGame game;
        try
        {
            var input = FolderPath.Text.Trim().Trim('"');
            game = await InspectGameAsync(input, _selectedExe, _provider, _package, token);
            if (SelectGameVariant(game))
                game = await InspectGameAsync(input, _selectedExe, _provider, null, token);
        }
        finally { _gameSupportAnalyzing = false; RefreshGameSupport(); }
        ShowAnalyzedGame(game, restoreRecordedOptions: true);
    }

    private void ShowAnalyzedGame(AnalyzedGame game, bool restoreRecordedOptions)
    {
        if (_scan is not null && !string.Equals(_scan.RenderingExe, game.Scan.RenderingExe, StringComparison.OrdinalIgnoreCase))
            ResetGameAnalysis(false);
        _scan = game.Scan;
        _record = game.Record;
        _integrity = game.Integrity;
        _changingChoices = true;
        ExePicker.ItemsSource = _scan.Executables;
        ExePicker.SelectedItem = _scan.Executables.FirstOrDefault(x => string.Equals(x.Path, _scan.RenderingExe, StringComparison.OrdinalIgnoreCase));
        _changingChoices = false;
        if (restoreRecordedOptions && _record is not null && _record.Provider == _provider) ApplyOptions(_record.Options);
        RefreshSummaries();
        RenderChecks();
        ReadLog(false);
        var support = GameSupportAssessment.Evaluate(_scan);
        SetStatus(PackageOnlyStatus() ?? (support.State == GameSupportState.Unsupported ? "support_unsupported"
            : support.State == GameSupportState.NeedsReview ? "support_requires_action"
            : PrechecksBlocked() ? "checks_blocked" : _verification?.Evaluated == true ? "verified" : "prechecks_only"));
    }

    private void RefreshSummaries()
    {
        PackageVersion.Text = _package is null ? "—" : ProviderName(_provider) + " · " + _package.Release.Version;
        AboutVersionText.Text = "DLSSG Mod Manager " + App.DisplayVersion;
        RefreshProviderUi();
        var updateKey = _updateState switch
        {
            UpdateState.UpToDate => "up_to_date", UpdateState.Downloaded => "download_complete",
            UpdateState.OfflineCache => "offline_cache", UpdateState.Failed => "update_failed", _ => "checking_update"
        };
        PackageStatus.Text = Localization.Get(updateKey);
        PackageNotice.Text = PendingPackageNotice();
        PackageNotice.Visibility = PackageNotice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_packageCheck is not null) PackageStatus.Text = Localization.Get("checking_update");
        else if (_pendingRelease is not null || _package is { SupportedLayout: false })
            PackageStatus.Text = DescribePending(_pendingRelease ?? _package!.Release, _package?.SupportedLayout == true ? _package.Release : null);
        GpuName.Text = _hardware?.Gpus.FirstOrDefault(g => g.Eligible)?.Name ?? _hardware?.Gpus.FirstOrDefault()?.Name ?? "—";
        HardwareStatus.Text = _hardware is null ? Localization.Get("hardware_pending")
            : string.Join(" · ", _hardware.Gpus.Select(g => $"{g.Name} / {g.DriverVersion}"));
        if (_hardware is not null && !_hardware.Gpus.Any(g => g.Eligible))
            HardwareStatus.Text = Localization.Get(_provider switch
            { ModProvider.Anr => "anr_no_gpu", ModProvider.OptiScaler => "opti_no_gpu", _ => "no_gpu" })
                + (string.IsNullOrWhiteSpace(HardwareStatus.Text) ? "" : "\n" + HardwareStatus.Text);
        if (_scan is not null)
        {
            var state = _scan.ModState switch { ModState.Managed => "managed_install", ModState.RecognizedManual => "manual_install", _ => "not_installed" };
            GameSummary.Text = Localization.Get(state) + (_scan.InstalledVersion is null ? "" : " · v" + _scan.InstalledVersion);
            GameSummary.ToolTip = _scan.RenderingExe;
            if (IsGameCurrent() && LatestSelectionVerified)
                GameSummary.Text += "\n" + Localization.Get("up_to_date");
        }
        else { GameSummary.Text = Localization.Get("select_game_first"); GameSummary.ToolTip = null; }
        RefreshGameSupport();
        RefreshButtons();
    }

    private void RenderChecks()
    {
        var checks = (_package?.Checks ?? []).Concat(_hardware?.Checks ?? []).Concat(_scan?.Checks ?? []).Concat(OptionChecks()).Concat(DowngradeChecks()).ToList();
        if (_verification?.HagsActive == true)
            checks = checks.Select(c => c.Code == "hags_runtime" ? c with { Level = CheckLevel.Pass } : c).ToList();
        CheckList.ItemsSource = checks.Select(c => new CheckRow(Localization.Get(c.Code), c.Detail,
            Localization.Get(c.Level.ToString().ToLowerInvariant()), c.Level switch
            { CheckLevel.Pass => "✓", CheckLevel.Blocked => "×", CheckLevel.Warning => "!", _ => "·" },
            new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Level switch
            { CheckLevel.Pass => "#70E5BB", CheckLevel.Blocked => "#FF8795", CheckLevel.Warning => "#FFC479", _ => "#93B7DD" })))).ToList();
        CheckCountsText.Text = string.Join(" · ", new[] { CheckLevel.Pass, CheckLevel.Warning, CheckLevel.Blocked }
            .Select(level => (level, count: checks.Count(c => c.Level == level))).Where(x => x.count > 0)
            .Select(x => x.count + " " + Localization.Get(x.level.ToString().ToLowerInvariant())));
        bool packageOnly = PackageOnlyStatus() is not null;
        BindBlockerGuidance(checks, packageOnly);
        var showMainChecks = _scan is not null;
        QuickSummaryText.Text = _scan is null || packageOnly ? "" : string.Join(" · ", new[] { CheckLevel.Pass, CheckLevel.Blocked }
            .Select(level => (level, count: checks.Count(c => c.Level == level))).Where(x => x.count > 0)
            .Select(x => x.count + " " + Localization.Get(x.level.ToString().ToLowerInvariant())));
        QuickSummaryText.Visibility = showMainChecks && !packageOnly ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshButtons()
    {
        if (UpdateButton is null) return;
        var idle = _operation is null;
        foreach (var button in new[] { UpdateButton, HardwareButton, FolderButton, ExeButton, AnalyzeButton, SteamButton }) button.IsEnabled = idle;
        UpdateButton.IsEnabled = OptiPatcherRefreshButton.IsEnabled = idle && _packageCheck is null;
        CancelButton.Visibility = idle && _packageCheck is null ? Visibility.Collapsed : Visibility.Visible;
        ImportantChecksList.IsEnabled = idle;
        FolderPath.IsEnabled = idle;
        SteamPicker.IsEnabled = idle;
        ExePicker.IsEnabled = idle;
        ProviderPicker.IsEnabled = idle;
        AnrOptionsPanel.IsEnabled = idle;
        OptiOptionsPanel.IsEnabled = idle;
        OptiAdvancedPanel.IsEnabled = idle;
        OptionsGrid.IsEnabled = idle;
        InstallButton.IsEnabled = idle && !_readOnly && !PrechecksBlocked();
        InstallButton.Content = _record is not null && _record.Provider != _provider ? Localization.Get("switch_provider") : Localization.Get(_scan?.ModState switch
        {
            ModState.Managed or ModState.RecognizedManual => IsGameCurrent() ? "apply_options" : "update_game",
            _ => "install"
        });
        MaintenancePanel.Visibility = _record is null ? Visibility.Collapsed : Visibility.Visible;
        if (_record is not null)
        {
            IntegritySummary.Text = _integrity is null ? Localization.Get("maint_unreadable") : _integrity.IsIntact
                ? Localization.Get("maint_healthy") : MaintenanceWindow.FormatSummary(_integrity);
            IntegritySummary.Foreground = _integrity?.IsIntact == true ? (Brush)FindResource("Accent") : Brushes.LightSalmon;
        }
        VerifyButton.IsEnabled = HistoryButton.IsEnabled = RestoreButton.IsEnabled = VerifyDiagnosticsButton.IsEnabled = idle && _record is not null;
        DisableButton.IsEnabled = idle && !_readOnly && _record?.State == "Installed";
        LaunchButton.IsEnabled = idle && !_readOnly && _scan?.RenderingExe is not null;
        ReadLogButton.IsEnabled = idle && _scan?.RenderingDirectory is not null;
        RefreshManagerUpdateUi();
        RefreshPreviewDashboard();
        RefreshRecommendation();
        RefreshTutorialUi();
    }

    private bool IsGameCurrent()
    {
        if (_package is not { SupportedLayout: true } || _package.Provider != _provider || _scan is null || _record?.State == "Disabled") return false;
        if (!IsOptiPatcherCurrent()) return false;
        if (_scan.ModState == ModState.RecognizedManual) return _scan.InstalledVersion == _package.Release.Version;
        return _record is not null && _record.Provider == _provider && _record.ReleaseId == _package.Release.ReleaseId && _record.AssetId == _package.Release.AssetId
            && string.Equals(_record.PackageSha256, _package.Release.Sha256, StringComparison.OrdinalIgnoreCase);
    }
    private bool PrechecksBlocked() => _scan?.CanInstall != true || _scan.Provider != _provider
        || _package is not { SupportedLayout: true } || _package.Provider != _provider || _package.Checks.Any(c => c.Level == CheckLevel.Blocked)
        || _hardware is null || _hardware.Checks.Any(c => c.Level == CheckLevel.Blocked)
        || OptionChecks().Any(c => c.Level == CheckLevel.Blocked) || WouldDowngrade();

    private static string Value(ComboBox combo, string fallback) => (combo.SelectedItem as Choice)?.Value ?? fallback;
    private void Fill(ComboBox combo, IEnumerable<Choice> choices, string fallback)
    {
        var current = Value(combo, fallback);
        var items = choices.ToList();
        combo.ItemsSource = items;
        combo.SelectedItem = items.FirstOrDefault(c => c.Value == current) ?? items.FirstOrDefault(c => c.Value == fallback) ?? items.FirstOrDefault();
    }
    private void RebuildChoices()
    {
        _changingChoices = true;
        Fill(ProviderPicker, [new("Sm86", Localization.Get("provider_sm86")), new("Anr", Localization.Get("provider_anr")), new("OptiScaler", Localization.Get("provider_opti"))], _provider.ToString());
        Select(ProviderPicker, _provider.ToString());
        Fill(EnginePicker, _provider switch
        { ModProvider.Anr => [new("ANR", "Apex Neural Rendering FG")], ModProvider.OptiScaler => [new("OptiScaler", "OptiScaler")], _ => [new("DLSS", "NVIDIA DLSS-G"), new("XeSS", "Intel XeSS-FG")] },
            _provider == ModProvider.Anr ? "ANR" : _provider == ModProvider.OptiScaler ? "OptiScaler" : "DLSS");
        Fill(OptimizationPicker, Enumerable.Range(0, 4).Select(i => new Choice(i.ToString(), Localization.Get("tier" + i))), "1");
        Fill(PresetPicker, new[] { "A", "B", "C" }.Select(v => new Choice(v, v)), "A");
        Fill(SrPicker, new[] { "Off", "M-INT8", "L-INT8", "M-FP16", "L-FP16" }.Select(v => new Choice(v, v == "Off" ? Localization.Get("sr_off") : v)), "Off");
        Fill(FlowPicker, new[] { "Coarse", "Middle", "Fine", "CoarseAt4K" }.Select(v => new Choice(v, v)), "Middle");
        Fill(HudPicker, [new("Auto", Localization.Get("hud_auto")), new("1", Localization.Get("hud_strict")), new("0", Localization.Get("hud_never"))], "Auto");
        Fill(ProxyPicker, (_provider switch
        {
            ModProvider.Anr => new[] { "dxgi.dll", "winmm.dll", "version.dll" },
            ModProvider.OptiScaler => new[] { "dxgi.dll", "winmm.dll", "version.dll", "d3d12.dll", "dbghelp.dll", "wininet.dll", "winhttp.dll" },
            _ => new[] { "version.dll", "winmm.dll", "dbghelp.dll", "dinput8.dll", "dxgi.dll", "d3d12.dll" }
        }).Select(v => new Choice(v, v)), _provider == ModProvider.Sm86 ? "version.dll" : "dxgi.dll");
        Fill(AnrPathPicker, new[] { "auto", "coopmat", "packed", "dp4a", "portable", "portable-linalg", "portable-xmx" }.Select(v => new Choice(v, v == "auto" ? Localization.Get("hud_auto") : v)), "auto");
        Fill(LogPicker, new[] { "log_off", "log_level_errors", "log_normal", "log_trace" }.Select((v, i) => new Choice(i.ToString(), Localization.Get(v))), "2");
        FillOptiChoices();
        RefreshMultipliers();
        RefreshProviderUi();
        _changingChoices = false;
    }
    private void RefreshMultipliers() => Fill(MultiplierPicker,
        Enumerable.Range(2, Value(EnginePicker, "DLSS") == "XeSS" ? 3 : 5).Select(i => new Choice(i.ToString(), i + "×")), "2");
    private ModOptions GetOptions()
    {
        var nits = 80;
        if (_provider == ModProvider.Anr && (!int.TryParse(AnrNitsInput.Text, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out nits) || nits is < 40 or > 1000))
            throw new ArgumentException(Localization.Get("anr_nits_invalid"));
        return new()
        {
            Provider = _provider, AnrPath = Value(AnrPathPicker, "auto"), AnrSceneCut = AnrSceneCutCheck.IsChecked == true,
            AnrNitsPerUnit = nits,
            OptiDx11Upscaler = Value(OptiDx11Picker, "auto"), OptiDx12Upscaler = Value(OptiDx12Picker, "auto"),
            OptiVulkanUpscaler = Value(OptiVulkanPicker, "auto"), OptiFgInput = Value(OptiFgInputPicker, "nofg"),
            OptiFgOutput = Value(OptiFgOutputPicker, "nofg"), OptiSpoofing = Value(OptiSpoofingPicker, "auto"),
            Engine = Value(EnginePicker, "DLSS"), Multiplier = int.Parse(Value(MultiplierPicker, "2")),
            Optimization = int.Parse(Value(OptimizationPicker, "1")), Preset = Value(PresetPicker, "A"),
            SuperResolution = Value(SrPicker, "Off"), FlowResolution = Value(FlowPicker, "Middle"),
            UseHudless = Value(HudPicker, "Auto"), LoggingLevel = int.Parse(Value(_provider == ModProvider.OptiScaler ? OptiLogPicker : LogPicker, "2")),
            FrameTiming = TimingCheck.IsChecked == true, Proxy = Value(ProxyPicker, "version.dll"),
            OptiFsr4Upgrade = OptiValue(OptiFsr4UpgradePicker), OptiFsr4Model = OptiValue(OptiFsr4ModelPicker),
            OptiFsr4Preset = OptiValue(OptiFsr4PresetPicker), OptiXeSSBuildPipelines = OptiValue(OptiXeSSPipelinesPicker),
            OptiXeSSCreateHeaps = OptiValue(OptiXeSSHeapsPicker), OptiCas = OptiValue(OptiCasPicker),
            OptiHudFix = OptiValue(OptiHudFixPicker),
            OptiSharpness = _provider == ModProvider.OptiScaler ? OptiSharpnessInput.Text.Trim().ToLowerInvariant().Replace(',', '.') : "auto",
            OptiPatcherEnabled = _provider == ModProvider.OptiScaler && OptiPatcherCheck.IsChecked == true
        };
    }
    private static void Select(ComboBox combo, string value) => combo.SelectedItem = combo.Items.Cast<Choice>().FirstOrDefault(c => c.Value == value) ?? combo.SelectedItem;
    private void ApplyOptions(ModOptions options)
    {
        _changingChoices = true;
        Select(AnrPathPicker, options.AnrPath); AnrNitsInput.Text = options.AnrNitsPerUnit.ToString(System.Globalization.CultureInfo.InvariantCulture); AnrSceneCutCheck.IsChecked = options.AnrSceneCut;
        Select(OptiDx11Picker, options.OptiDx11Upscaler); Select(OptiDx12Picker, options.OptiDx12Upscaler); Select(OptiVulkanPicker, options.OptiVulkanUpscaler);
        Select(OptiFgInputPicker, options.OptiFgInput); Select(OptiFgOutputPicker, options.OptiFgOutput); Select(OptiSpoofingPicker, options.OptiSpoofing);
        Select(OptiLogPicker, options.LoggingLevel.ToString());
        Select(EnginePicker, options.Engine); RefreshMultipliers(); Select(MultiplierPicker, options.Multiplier.ToString());
        Select(OptimizationPicker, options.Optimization.ToString()); Select(PresetPicker, options.Preset);
        Select(SrPicker, options.SuperResolution); Select(FlowPicker, options.FlowResolution); Select(HudPicker, options.UseHudless);
        Select(LogPicker, options.LoggingLevel.ToString()); Select(ProxyPicker, options.Proxy); TimingCheck.IsChecked = options.FrameTiming;
        ApplyOptiAdvancedOptions(options);
        _changingChoices = false;
    }
    private void LanguageChanged()
    {
        FlowDirection = Localization.Direction;
        Title = "DLSSG Mod Manager" + (_readOnly ? " · " + Localization.Get("ui_preview_title") : "");
        FolderPath.FlowDirection = FlowDirection.LeftToRight;
        RebuildChoices(); RefreshSummaries(); RenderChecks(); SetStatus(_statusKey, _statusDetail);
        RefreshManagerUpdateUi();
        if (_scan is not null) ReadLog(false);
        else VerificationStatus.Text = Localization.Get(_provider == ModProvider.OptiScaler ? "opti_log_missing" : "not_verified");
        RefreshTutorialUi();
    }
    private void SetStatus(string key, string detail = "")
    {
        if (_provider == ModProvider.OptiScaler)
            key = key switch { "install_done" => "opti_install_done", "prechecks_only" or "launch_note" => "opti_launch_note", _ => key };
        _statusKey = key; _statusDetail = detail;
        var message = Localization.Get(key);
        StatusText.Text = message.Contains("{0}", StringComparison.Ordinal)
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, message, detail)
            : message + (string.IsNullOrWhiteSpace(detail) ? "" : " · " + detail);
    }
    private void SaveError(Exception error)
    {
        try { File.AppendAllText(Path.Combine(App.DataDirectory, "application.log"), $"{DateTimeOffset.UtcNow:o} {error}\n"); } catch { }
    }

    private async void Update_Click(object sender, RoutedEventArgs e) => await CheckPackagesAsync();
    private async void Hardware_Click(object sender, RoutedEventArgs e) => await RunAsync(InspectHardwareAsync);
    private async void Analyze_Click(object sender, RoutedEventArgs e) { _selectedExe = null; await RunAsync(AnalyzeAsync); }
    private async void SteamRefresh_Click(object sender, RoutedEventArgs e) => await RunAsync(DiscoverSteamAsync);
    private async void Folder_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { _selectedExe = null; await RunAsync(AnalyzeAsync); } }
    private void Language_Changed(object sender, SelectionChangedEventArgs e) { if (!_changingChoices && LanguagePicker.SelectedItem is LanguageChoice l) Localization.Change(l.Code); }
    private void Engine_Changed(object sender, SelectionChangedEventArgs e) { if (!_changingChoices) RefreshMultipliers(); }
    private async void Exe_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_changingChoices || _operation is not null || ExePicker.SelectedItem is not ExeCandidate exe) return;
        _selectedExe = exe.Path; await RunAsync(AnalyzeAsync);
    }
    private async void Steam_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_changingChoices || _operation is not null || SteamPicker.SelectedItem is not SteamGame game) return;
        FolderPath.Text = game.Directory; _selectedExe = null; await RunAsync(AnalyzeAsync);
    }
    private async void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Localization.Get("choose_folder"), Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        FolderPath.Text = dialog.FolderName; _selectedExe = null; await RunAsync(AnalyzeAsync);
    }
    private async void Exe_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Localization.Get("choose_exe"), Filter = "Windows executable (*.exe)|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        FolderPath.Text = dialog.FileName; _selectedExe = dialog.FileName; await RunAsync(AnalyzeAsync);
    }
    private async void Install_Click(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        if (_readOnly || _package is null || _scan is null) return;
        var options = GetOptions();
        await InspectHardwareAsync(token);
        await AnalyzeAsync(token);
        ApplyOptions(options);
        if (PrechecksBlocked()) { SetStatus("checks_blocked"); return; }
        var settingsSummary = _provider == ModProvider.OptiScaler
            ? $"DX11: {options.OptiDx11Upscaler} · DX12: {options.OptiDx12Upscaler} · Vulkan: {options.OptiVulkanUpscaler}\nFG: {options.OptiFgInput} → {options.OptiFgOutput} · {options.Proxy}"
            : $"{options.Engine} · {options.Multiplier}× · {options.Proxy}";
        if (_provider == ModProvider.OptiScaler) settingsSummary += "\n" + OptiAdvancedSummary(options);
        var context = Localization.Get("online_warning_title") + "\n" + Localization.Get("online_warning_text") + "\n" +
            ProviderName(_provider) + " \u00b7 " + _package.Release.Version + "\n" + settingsSummary;
        var directory = _scan!.RenderingDirectory!;
        var outcome = await _installer.InstallAsync(_scan, _package, options, Progress(), token,
            optiPatcher: options.OptiPatcherEnabled ? _optiPatcherPackage : null,
            confirmChanges: files => ConfirmFileChanges(InstallButton.Content.ToString()!, directory, context, files));
        await AnalyzeAsync(token);
        SetStatus(outcome.Changed ? _provider == ModProvider.OptiScaler ? "opti_install_done" : "install_done" : outcome.Message);
    });

    private bool ConfirmFileChanges(string title, string directory, string context, IReadOnlyList<MaintenanceFileChange> changes)
        => Dispatcher.Invoke(() => !_readOnly && new FileChangesWindow(title, directory, context, changes) { Owner = this }.ShowDialog() == true);

    private async void VerifyInstallation_Click(object sender, RoutedEventArgs e) => await OpenMaintenanceAsync(false);
    private async void Restore_Click(object sender, RoutedEventArgs e) => await OpenMaintenanceAsync(true);

    private async Task OpenMaintenanceAsync(bool history)
    {
        if (_scan?.RenderingDirectory is null || _record is not { } record || _operation is not null) return;
        async Task<(ReleasePackage?, OptiPatcherPackage?)> Packages(CancellationToken token)
        {
            var package = record.Provider switch
            {
                ModProvider.Anr => await _anrReleases.LoadCachedForRecordAsync(record, token),
                ModProvider.OptiScaler => await _optiReleases.LoadCachedForRecordAsync(record, token),
                _ => await _releases.LoadCachedForRecordAsync(record, token)
            };
            var addon = record.Options.OptiPatcherEnabled && record.OptiPatcherRelease is { } release
                ? await _optiPatcherReleases.LoadCachedForReleaseAsync(release, token) : null;
            return (package, addon);
        }
        await RunAsync(async token =>
        {
            var window = new MaintenanceWindow(_installer, _scan, SelectedGameTitle.Text, history, _readOnly, Packages) { Owner = this };
            window.ShowDialog();
            await AnalyzeAsync(token);
            if (window.Changed) SetStatus("maint_done");
        });
    }

    private async void Disable_Click(object sender, RoutedEventArgs e)
    {
        if (_scan?.RenderingDirectory is not { } directory || _readOnly) return;
        await RunAsync(async token =>
        {
            var outcome = await _installer.DisableAsync(directory, token, files =>
                ConfirmFileChanges(Localization.Get("disable"), directory, Localization.Get("confirm_disable"), files));
            await AnalyzeAsync(token);
            SetStatus(outcome.Message);
        });
    }
    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (_readOnly || _scan?.RenderingExe is null) return;
        try
        {
            var steam = _steamGames.FirstOrDefault(g => _scan.RenderingExe.StartsWith(Path.TrimEndingDirectorySeparator(g.Directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Process.Start(steam is null ? new ProcessStartInfo(_scan.RenderingExe) { UseShellExecute = true, WorkingDirectory = _scan.RenderingDirectory }
                : new ProcessStartInfo("steam://rungameid/" + steam.AppId) { UseShellExecute = true });
            _logTimer.Start(); SetStatus(_provider == ModProvider.OptiScaler ? "opti_launch_note" : "launch_note");
        }
        catch (Exception error) { SetStatus("operation_failed", error.Message); SaveError(error); }
    }
    private void ReadLog_Click(object sender, RoutedEventArgs e) { ReadLog(true); _logTimer.Start(); }
    private void ReadLog(bool showTab)
    {
        if (_scan?.RenderingDirectory is null) return;
        var path = Path.Combine(_scan.RenderingDirectory, "dlssg_sm86", "logs", "dlssg_sm86.log");
        _verification = _provider switch
        {
            ModProvider.Anr => AnrLogReader.ReadLatest(_scan.RenderingDirectory, _scan.RenderingExe),
            ModProvider.OptiScaler => OptiScalerLogReader.ReadLatest(_scan.RenderingDirectory, _scan.RenderingExe),
            _ => LogReader.Read(path, Path.GetFileName(_scan.RenderingExe))
        };
        if (_record is not null && (_record.Provider != _provider || _record.State != "Installed"))
            _verification = new(false, false, false, null, null, null, [], _provider == ModProvider.OptiScaler ? "opti_log_missing" : "not_verified");
        VerificationStatus.Text = Localization.Get(_verification.PartialLog ? _provider == ModProvider.OptiScaler ? "opti_log_partial" : "anr_log_partial"
            : _provider == ModProvider.Anr && _verification.ModLoaded && !_verification.Evaluated && _verification.Errors.Count == 0 ? "anr_log_pending" : _verification.Summary);
        var metrics = new List<string>();
        if (_provider == ModProvider.Anr && _verification.GeneratedEvaluations is { } generated)
            metrics.Add(string.Format(Localization.Get("anr_log_counts"), generated.ToString("N0"),
                _verification.GenerationErrors?.ToString("N0") ?? "—", _verification.Multiplier?.ToString() ?? "—"));
        if (_verification.LogTimestamp is { } timestamp)
            metrics.Add(string.Format(Localization.Get("anr_session_time"), timestamp.ToLocalTime().ToString("g")));
        VerificationMetricsText.Text = string.Join("\n", metrics);
        VerificationMetricsText.Visibility = metrics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        VerificationStatus.Foreground = _verification.Evaluated ? (Brush)FindResource("Accent") : (Brush)FindResource("Text");
        VerificationDetails.Text = string.Join(" · ", new[] { _verification.Gpu, _verification.ProcessId is null ? null : "PID " + _verification.ProcessId }.Where(s => s is not null));
        VerificationErrors.Text = _verification.Errors.Count == 0 ? Localization.Get("no_errors") : string.Join("\n", _verification.Errors.TakeLast(8));
        RefreshOptiAdvancedUi();
        RenderChecks();
        RefreshGameSupport();
        if (showTab) DiagnosticsTab.IsSelected = true;
    }
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = "DLSSG-diagnostic-report.json", Filter = "JSON (*.json)|*.json", DefaultExt = ".json" };
        if (dialog.ShowDialog(this) != true) return;
        string Redact(string text)
        {
            if (!string.IsNullOrWhiteSpace(_scan?.Root)) text = text.Replace(_scan.Root, "<GAME>", StringComparison.OrdinalIgnoreCase);
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile)) text = text.Replace(profile, "<USER>", StringComparison.OrdinalIgnoreCase);
            return text;
        }
        try
        {
            var report = new
            {
                ManagerVersion = App.DisplayVersion, Provider = _provider.ToString(), GeneratedAt = DateTimeOffset.UtcNow,
                Package = _package?.Release.Version, PackageSha256 = _package?.Release.Sha256,
                UpdateState = _updateState?.ToString(), Gpus = _hardware?.Gpus,
                Checks = (_hardware?.Checks ?? []).Concat(_scan?.Checks ?? []).Concat(OptionChecks()).Select(c => new { c.Code, Level = c.Level.ToString(), Detail = Redact(c.Detail) }),
                Game = _scan is null ? null : Path.GetFileName(_scan.Root), RuntimeVersion = _scan?.RuntimeVersion,
                OptiPatcher = _record?.OptiPatcherRelease is null ? null : new { _record.OptiPatcherRelease.Version, _record.OptiPatcherRelease.Sha256 },
                Verification = _verification is null ? null : new { _verification.ModLoaded, _verification.FrameGenerationCreated, _verification.Evaluated, _verification.HagsActive, _verification.GeneratedEvaluations, _verification.GenerationErrors, _verification.Multiplier, _verification.LogTimestamp, _verification.PartialLog, _verification.OptiPatcherLoaded, _verification.OptiPatcherPatched, Errors = _verification.Errors.Select(Redact) }
            };
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            SetStatus("report_saved");
        }
        catch (Exception error) { SetStatus("operation_failed", error.Message); SaveError(error); }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => (_operation ?? _packageCheck)?.Cancel();
    private static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    private void Upstream_Click(object sender, RoutedEventArgs e) => Open(_provider switch
    { ModProvider.Anr => AnrReleaseService.RepositoryUrl, ModProvider.OptiScaler => OptiScalerReleaseService.RepositoryUrl, _ => ReleaseService.RepositoryUrl });
    private void Driver_Click(object sender, RoutedEventArgs e) => Open("https://www.nvidia.com/Download/index.aspx");
    private void AmdDriver_Click(object sender, RoutedEventArgs e) => Open("https://www.amd.com/en/support/download/drivers.html");
    private void IntelDriver_Click(object sender, RoutedEventArgs e) => Open("https://www.intel.com/content/www/us/en/download-center/home.html");
    private void Graphics_Click(object sender, RoutedEventArgs e) { Open("ms-settings:display-advancedgraphics"); SetStatus(_provider == ModProvider.OptiScaler ? "opti_driver" : _provider == ModProvider.Anr ? "anr_driver_requirements" : "hags_help"); }
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_operation is not null) { e.Cancel = true; _operation.Cancel(); SetStatus("close_busy"); return; }
        _closing = true;
        _packageCheck?.Cancel();
        _logTimer.Stop(); Localization.Changed -= LanguageChanged;
        CloseTutorialTour();
        StopManagerUpdates();
        _ = DisposePackageServicesAsync();
    }
}
