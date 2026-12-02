using System.Windows.Controls;
using System.Windows.Media;
using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class MaintenanceFileList : UserControl
{
    private sealed record FileRow(string Path, string Status, Brush Color, string Detail);
    private Brush Accent => (Brush)FindResource("Accent");
    public MaintenanceFileList() => InitializeComponent();

    public void ShowIntegrity(IEnumerable<IntegrityEntry> files)
    {
        StatusHeading.Text = Localization.Get("maint_status");
        FileRows.ItemsSource = files.OrderBy(file => file.State == IntegrityState.Intact).ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .Select(file => new FileRow(file.Path, Localization.Get(file.State switch {
                IntegrityState.Intact => "maint_ok", IntegrityState.Missing => "maint_missing",
                IntegrityState.Modified => "maint_changed", _ => "maint_unreadable" }),
                file.State == IntegrityState.Intact ? Accent : Brushes.LightSalmon,
                $"{file.Path}\nSHA-256 · {file.ExpectedSha256}\n{file.ActualSha256}")).ToArray();
    }

    public void ShowChanges(IEnumerable<MaintenanceFileChange> changes)
    {
        StatusHeading.Text = Localization.Get("maint_action");
        FileRows.ItemsSource = changes.Select(file => new FileRow(file.Path, Localization.Get(file.Kind switch {
            MaintenanceChangeKind.Add => "maint_add", MaintenanceChangeKind.Replace => "maint_replace", _ => "maint_remove" }),
            file.Kind == MaintenanceChangeKind.Add ? Accent : Brushes.LightSalmon,
            $"{file.Path}\nSHA-256 · {file.BeforeSha256 ?? "—"}\n→ {file.AfterSha256 ?? "—"}")).ToArray();
    }
}
