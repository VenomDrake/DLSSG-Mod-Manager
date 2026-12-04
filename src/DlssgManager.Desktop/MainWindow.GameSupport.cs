using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class MainWindow
{
    private PackageIssue _packageIssue;
    private sealed record BlockerRow(string Title, string Help, string Label, BlockerAction Action, Visibility ActionVisibility);

    private void BindBlockerGuidance(IReadOnlyList<CheckResult> checks, bool packageOnly)
    {
        if (packageOnly) { ImportantChecksList.ItemsSource = null; return; }
        var guidance = InstallBlockerGuidance.Explain(_scan, checks, _package, _packageIssue, _hardware is not null, _provider, _optiPatcherIssue);
        ImportantChecksList.ItemsSource = guidance.Select(item =>
        {
            var title = Localization.Get(item.TitleKey);
            if (item.FailedCheckTitle) title = string.Format(Localization.Get("block_check_failed"), title);
            var help = item.HelpKey.Length == 0 ? "" : Localization.Get(item.HelpKey);
            if (item.FormatValue is not null) help = string.Format(help, item.FormatValue);
            var label = item.Action switch
            {
                BlockerAction.RetryPackage => "block_retry_package",
                BlockerAction.CheckManager => "block_check_manager",
                BlockerAction.Folder => "choose_folder",
                BlockerAction.Executable => "choose_exe",
                BlockerAction.Analyze => "analyze",
                BlockerAction.Settings => "ui_view_options",
                BlockerAction.Diagnostics => "ui_view_checks",
                BlockerAction.Hardware => "refresh_hardware",
                BlockerAction.Recommend => "rec_open",
                BlockerAction.Graphics => "graphics_settings",
                BlockerAction.Driver => "driver_page",
                _ => ""
            };
            var visible = label.Length > 0 && !(_readOnly && item.Action == BlockerAction.CheckManager);
            return new BlockerRow(title, help, label.Length == 0 ? "" : Localization.Get(label), item.Action,
                visible ? Visibility.Visible : Visibility.Collapsed);
        }).ToArray();
    }

    private async void BlockerAction_Click(object sender, RoutedEventArgs e)
    {
        if (_operation is not null || _scan is null || sender is not Button { Tag: BlockerAction action }) return;
        switch (action)
        {
            case BlockerAction.RetryPackage: await CheckPackagesAsync(); break;
            case BlockerAction.CheckManager: await CheckManagerUpdatesAsync(showFeedback: true); break;
            case BlockerAction.Folder: Folder_Click(sender, e); break;
            case BlockerAction.Executable:
                if (_scan.Executables.Count > 1 && _scan.RenderingExe is null) { ExePicker.Focus(); ExePicker.IsDropDownOpen = true; }
                else Exe_Click(sender, e);
                break;
            case BlockerAction.Analyze: await RunAsync(AnalyzeAsync); break;
            case BlockerAction.Settings: ViewOptions_Click(sender, e); break;
            case BlockerAction.Recommend: GameRecommendation.OpenUpscalingAdvice(); break;
            case BlockerAction.Diagnostics: ViewChecks_Click(sender, e); break;
            case BlockerAction.Hardware: Hardware_Click(sender, e); break;
            case BlockerAction.Graphics: Graphics_Click(sender, e); break;
            case BlockerAction.Driver: Driver_Click(sender, e); break;
        }
    }

    private bool _gameSupportAnalyzing;

    private void RefreshGameSupport()
    {
        if (GameSupportNotice is null) return;
        if (_scan is null && !_gameSupportAnalyzing)
        {
            GameSupportNotice.Visibility = Visibility.Collapsed;
            return;
        }
        var assessment = _scan is null ? null : GameSupportAssessment.Evaluate(_scan);
        var state = assessment?.State ?? GameSupportState.NeedsReview;
        var pcBlocked = state == GameSupportState.RequirementsDetected && PrechecksBlocked();
        if (pcBlocked) state = GameSupportState.InstallationBlocked;

        var packageStatus = PackageOnlyStatus();
        if (packageStatus is not null)
            state = packageStatus == "pkg_installed_usable" ? GameSupportState.RequirementsDetected : GameSupportState.NeedsReview;
        var confirmed = state == GameSupportState.RequirementsDetected && _verification?.Evaluated == true;
        var titleKey = _gameSupportAnalyzing ? "support_analyzing" : packageStatus ?? (confirmed ? "verified" : state switch
        {
            GameSupportState.Unsupported => "support_unsupported",
            GameSupportState.InstallationBlocked => "support_install_blocked",
            GameSupportState.RequirementsDetected => "support_prechecks_passed",
            _ => "support_requires_action"
        });
        var (background, border, text, symbol) = state switch
        {
            GameSupportState.Unsupported => ("#321D29", "#854557", "#FFB1BD", "×"),
            GameSupportState.RequirementsDetected => ("#142B27", "#2B5F4D", "#70E5BB", "✓"),
            _ => ("#302719", "#725537", "#FFD49B", "!")
        };
        static Brush BrushFor(string value) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        GameSupportNotice.Background = BrushFor(background);
        GameSupportNotice.BorderBrush = BrushFor(border);
        GameSupportTitle.Foreground = BrushFor(text);
        GameSupportSymbol.Foreground = BrushFor(text);
        GameSupportSymbol.Text = _gameSupportAnalyzing ? "…" : symbol;
        GameSupportTitle.Text = Localization.Get(titleKey);
        // Detailed reasons and next actions are rendered once, in the blocker list below.
        GameSupportReason.Text = _gameSupportAnalyzing || packageStatus is not null ? "" : confirmed ? ProviderLogScope()
            : state == GameSupportState.RequirementsDetected || (state == GameSupportState.NeedsReview && _scan is not null
                && !_scan.Checks.Any(c => c.Level == CheckLevel.Blocked))
                ? string.Join("\n", assessment!.ReasonKeys.Select(Localization.Get)) : "";
        GameSupportReason.Visibility = string.IsNullOrWhiteSpace(GameSupportReason.Text) ? Visibility.Collapsed : Visibility.Visible;
        GameSupportNotice.Visibility = Visibility.Visible;
    }

    private string UnreviewedPackageHelp() => string.Format(Localization.Get("package_recipe_help"), _package?.Release.Version ?? "—");

    private void Folder_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (GameSummary is null || ExePicker is null) return;
        ResetGameAnalysis(true);
        SetStatus("select_game_first");
    }

    private void ResetGameAnalysis(bool clearSelection)
    {
        _logTimer.Stop();
        _scan = null;
        _record = null;
        _integrity = null;
        _verification = null;
        if (clearSelection) _selectedExe = null;
        _changingChoices = true;
        ExePicker.ItemsSource = null;
        _changingChoices = false;
        VerificationStatus.Text = Localization.Get("not_verified");
        VerificationStatus.Foreground = (Brush)FindResource("Text");
        VerificationDetails.Text = "";
        VerificationMetricsText.Text = "";
        VerificationMetricsText.Visibility = Visibility.Collapsed;
        VerificationErrors.Text = "";
        RefreshSummaries();
        RenderChecks();
    }
}
