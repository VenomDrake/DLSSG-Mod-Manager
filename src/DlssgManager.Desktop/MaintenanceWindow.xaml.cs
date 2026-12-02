using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class MaintenanceWindow : Window
{
    private sealed record Point(BackupHistoryEntry Entry, string Label);
    private readonly InstallService _service;
    private readonly GameScan _scan;
    private readonly Func<CancellationToken, Task<(ReleasePackage?, OptiPatcherPackage?)>> _getPackages;
    private readonly bool _readOnly;
    private readonly string _directory;
    private InstallationVerification? _report;
    private CancellationTokenSource? _operation;
    private bool _closeRequested;
    private bool _ready;
    public bool Changed { get; private set; }

    internal MaintenanceWindow(InstallService service, GameScan scan, string game, bool history, bool readOnly,
        Func<CancellationToken, Task<(ReleasePackage?, OptiPatcherPackage?)>> getPackages)
    {
        InitializeComponent();
        _service = service; _scan = scan; _getPackages = getPackages; _readOnly = readOnly;
        _directory = scan.RenderingDirectory ?? throw new ArgumentException(nameof(scan));
        FlowDirection = Localization.Direction;
        Game.Text = game;
        Destination.Text = _directory;
        Pages.SelectedIndex = history ? 1 : 0;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _ready = true;
        await RefreshPageAsync();
    }

    private async void Page_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && ReferenceEquals(e.OriginalSource, Pages)) await RefreshPageAsync();
    }

    private async Task RefreshPageAsync()
    {
        if (HistoryTab.IsSelected) await RunAsync(ReadHistoryAsync);
        else await RunAsync(VerifyAsync);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_operation is null) return;
        e.Cancel = true;
        _closeRequested = true;
        _operation.Cancel();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_operation is not null) return;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        Pages.IsEnabled = false;
        Feedback.Text = Localization.Get("busy");
        try { await action(operation.Token); }
        catch (OperationCanceledException) { Feedback.Text = Localization.Get("canceled"); }
        catch (Exception error) { Feedback.Text = Localization.Get("maint_blocked") + " · " + Localization.Get(error.Message); }
        finally
        {
            _operation = null;
            Pages.IsEnabled = true;
            if (_closeRequested || Changed) Close();
        }
    }

    private async Task VerifyAsync(CancellationToken token)
    {
        _report = null;
        RepairAction.IsEnabled = false;
        IntegrityFiles.ShowIntegrity([]);
        Summary.Text = "";
        var report = await _service.VerifyInstallationAsync(_directory, token);
        _report = report;
        IntegrityFiles.ShowIntegrity(report.Files);
        Summary.Text = FormatSummary(report);
        Summary.Foreground = report.IsIntact ? (Brush)FindResource("Accent") : Brushes.LightSalmon;
        Feedback.Text = Localization.Get(report.Record is null ? "maint_no_record" : report.IsIntact ? "maint_healthy" :
            report.HasProtectedChanges ? "maint_protected" : "maint_repair_hint");
        RepairAction.IsEnabled = !_readOnly && report.HasMissing && !report.HasProtectedChanges;
    }

    internal static string FormatSummary(InstallationVerification report)
    {
        int Count(IntegrityState state) => report.Files.Count(file => file.State == state);
        return string.Format(Localization.Get("maint_integrity_summary"), Count(IntegrityState.Intact),
            Count(IntegrityState.Missing), Count(IntegrityState.Modified), Count(IntegrityState.Unreadable));
    }

    private async Task ReadHistoryAsync(CancellationToken token)
    {
        var selected = (HistoryPicker.SelectedItem as Point)?.Entry.Id;
        HistoryPicker.ItemsSource = null;
        HistoryHint.Text = "";
        var history = await _service.ListBackupHistoryAsync(_directory, token);
        var culture = CultureInfo.GetCultureInfo(Localization.Current);
        var points = history.Select(entry =>
        {
            var target = entry.Provider is null ? Localization.Get("maint_original") :
                MainWindow.ProviderName(entry.Provider.Value) + " · " + entry.Version + " · " +
                Localization.Get(entry.State == "Disabled" ? "maint_state_disabled" : "maint_state_installed");
            var label = entry.CreatedAt.ToLocalTime().ToString("G", culture) + " · " +
                Localization.Get("maint_operation_" + entry.Operation) + " → " + target;
            return new Point(entry, label);
        }).ToArray();
        HistoryPicker.ItemsSource = points;
        HistoryPicker.SelectedItem = points.FirstOrDefault(point => point.Entry.Id == selected) ?? points.FirstOrDefault();
        HistoryHint.Text = Localization.Get(points.Length == 0 ? "maint_no_history" : "maint_preview_hint");
        Feedback.Text = "";
    }

    private void Point_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PreviewRestore is not null) PreviewRestore.IsEnabled = HistoryPicker.SelectedItem is Point;
    }

    private async void Verify_Click(object sender, RoutedEventArgs e) => await RunAsync(VerifyAsync);
    private async void HistoryRefresh_Click(object sender, RoutedEventArgs e) => await RunAsync(ReadHistoryAsync);

    private async void Repair_Click(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        if (_readOnly || _report?.Record is not { } record) return;
        var (package, addon) = await _getPackages(token);
        var scan = await new GameScanner().ScanAsync(_scan.Root, package, record.RenderingExe, token, record.Provider);
        var preview = await _service.PreviewRepairAsync(scan, package, addon, token);
        if (!preview.CanRepair) { Feedback.Text = Localization.Get(preview.BlockReason ?? "maint_blocked"); return; }
        if (!Confirm("maint_repair", MainWindow.ProviderName(record.Provider) + " · " + record.Version, preview.Changes)) return;
        Changed = (await _service.RepairAsync(scan, package, addon, preview, cancellationToken: token)).Changed;
        Feedback.Text = Localization.Get("maint_done");
    });

    private async void RestorePreview_Click(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        if (HistoryPicker.SelectedItem is not Point point) return;
        var preview = await _service.PreviewRestoreAsync(_directory, point.Entry.Id, token);
        if (!Confirm("maint_restore", point.Label, preview.Changes) || _readOnly) return;
        Changed = (await _service.RestoreBackupAsync(_directory, preview, cancellationToken: token)).Changed;
        Feedback.Text = Localization.Get("maint_done");
    });

    private bool Confirm(string key, string detail, IReadOnlyList<MaintenanceFileChange> changes)
    {
        var answer = new FileChangesWindow(Localization.Get(key), _directory, detail, changes, _readOnly) { Owner = this }.ShowDialog() == true;
        if (!answer) Feedback.Text = "";
        return answer;
    }
}
