using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DlssgManager.Core;
using DlssgManager.Desktop;
using Localization = DlssgManager.Desktop.Localization;

internal static partial class Program
{
    private static void CheckMaintenance(string data, MainWindow main, string? imagePath)
    {
        var directory = Directory.CreateDirectory(Path.Combine(data, "Sample Game")).FullName;
        var id = ".dlssg-manager-backups/" + Guid.NewGuid().ToString("N");
        var exe = Path.Combine(directory, "SampleGame.exe");
        var inventory = new List<InstalledFile>();
        foreach (var name in new[] { "version.dll", "dlssg_sm86.ini", "dlssg_sm86/backend/sm86_backend.dll" })
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes("Test file " + name);
            var file = Path.Combine(directory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
            inventory.Add(new(name, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes))));
        }
        var record = new InstallationRecord { Version = "0.4.2", GameDirectory = directory, RenderingExe = exe, Files = inventory, BackupDirectory = id };
        File.WriteAllText(Path.Combine(directory, InstallService.RecordName), JsonSerializer.Serialize(record));
        var backup = Directory.CreateDirectory(Path.Combine(directory, id)).FullName;
        var roots = new[] { "version.dll", "dlssg_sm86.ini", "dlssg_sm86", InstallService.RecordName }
            .Select(name => new { Path = name, Existed = false, Directory = false });
        File.WriteAllText(Path.Combine(backup, "snapshot.json"), JsonSerializer.Serialize(new { RelativeDirectory = id, Roots = roots, Files = Array.Empty<object>(), Directories = Array.Empty<string>() }));
        GameScan scan = new(directory, exe, [new(exe, "SampleGame.exe", 100)], null, null, ModState.Managed, record.Version, []);
        var service = new InstallService();
        Func<CancellationToken, Task<(ReleasePackage?, OptiPatcherPackage?)>> packages = _ => Task.FromResult<(ReleasePackage?, OptiPatcherPackage?)>((null, null));
        MaintenanceWindow Window(bool readOnly) => (MaintenanceWindow)Activator.CreateInstance(typeof(MaintenanceWindow), Private | BindingFlags.Instance, null,
            [service, scan, "Sample Game", false, readOnly, packages], null)!;
        void Verify(MaintenanceWindow view)
        {
            Click(Find<Button>(view, "RefreshAction"));
            WaitUntil(() => Find<TabControl>(view, "Pages").IsEnabled);
        }

        Localization.Change("it", false);
        var dialog = Window(false);
        Verify(dialog);
        Check(Find<TextBlock>(dialog, "Feedback").Text == Localization.Get("maint_healthy") && !Find<Button>(dialog, "RepairAction").IsEnabled,
            "verified healthy file inventory needs no repair");
        File.Delete(Path.Combine(directory, inventory[2].Path));
        Verify(dialog);
        Check(Find<Button>(dialog, "RepairAction").IsEnabled && Find<TextBlock>(dialog, "Summary").Text.Contains('1'),
            "missing file enables repair");
        if (imagePath is not null)
        {
            Localization.Change("en", false);
            Verify(dialog);
            Find<TextBlock>(dialog, "Destination").Text = @"C:\Games\Sample Game";
            CaptureDialog(dialog, imagePath);
        }
        var modified = Window(false);
        File.AppendAllText(Path.Combine(directory, "dlssg_sm86.ini"), "user edit");
        Verify(modified);
        Check(!Find<Button>(modified, "RepairAction").IsEnabled && Find<TextBlock>(modified, "Feedback").Text == Localization.Get("maint_protected"),
            "edits prevent repair and receive an explanation");
        var history = Window(true);
        var historyTab = Find<TabItem>(history, "HistoryTab");
        historyTab.IsSelected = true;
        var readHistory = typeof(MaintenanceWindow).GetMethod("RefreshPageAsync", Private)!;
        var loading = (Task)readHistory.Invoke(history, null)!;
        WaitUntil(() => loading.IsCompleted); loading.GetAwaiter().GetResult();
        var points = Find<ComboBox>(history, "HistoryPicker");
        Check(points.Items.Count == 1 && points.SelectedIndex == 0 && Find<Button>(history, "PreviewRestore").IsEnabled,
            "historical pre-manager point is selectable in read-only mode");
        var changes = new[] { new MaintenanceFileChange("version.dll", MaintenanceChangeKind.Add, null, inventory[0].Sha256),
            new MaintenanceFileChange("dlssg_sm86.ini", MaintenanceChangeKind.Replace, "aaa", "bbb"),
            new MaintenanceFileChange("extra.dll", MaintenanceChangeKind.Remove, "ccc", null) };
        foreach (var language in Localization.Languages)
        {
            Localization.Change(language.Code, false);
            var preview = new FileChangesWindow(Localization.Get("maint_restore"), directory, "Sample Game", changes, true);
            Check(preview.FlowDirection == Localization.Direction && !Find<Button>(preview, "ConfirmAction").IsEnabled &&
                Find<Button>(preview, "CancelAction").IsDefault, "read-only preview cannot confirm in " + language.Code);
            var rows = Find<ListBox>(Find<MaintenanceFileList>(preview, "Changes"), "FileRows");
            var labels = rows.Items.Cast<object>().Select(item => item.GetType().GetProperty("Status")!.GetValue(item)).ToArray();
            Check(labels.SequenceEqual(new object[] { Localization.Get("maint_add"), Localization.Get("maint_replace"), Localization.Get("maint_remove") }),
                "localized file change rows in " + language.Code);
        }
        Set(main, "_scan", scan); Set(main, "_record", record);
        Invoke(main, "RefreshButtons");
        Check(Find<FrameworkElement>(main, "MaintenancePanel").Visibility == Visibility.Visible, "maintenance available for managed installation");
        Invoke(main, "ResetGameAnalysis", true);
        Check(Find<FrameworkElement>(main, "MaintenancePanel").Visibility == Visibility.Collapsed && !Find<Button>(main, "RestoreButton").IsEnabled,
            "clearing the game invalidates maintenance actions");
        Console.WriteLine("PASS WPF install verification, repair eligibility, reachable backup picker and translated file preview");
    }

    private static void CaptureDialog(Window dialog, string path)
    {
        var content = (FrameworkElement)dialog.Content; dialog.Content = null;
        var frame = new Border { Background = dialog.Background, Child = content, Width = 780, Height = 490 };
        TextElement.SetForeground(frame, dialog.Foreground); TextElement.SetFontFamily(frame, dialog.FontFamily);
        frame.Measure(new Size(780, 490)); frame.Arrange(new Rect(0, 0, 780, 490)); frame.UpdateLayout();
        var bitmap = new RenderTargetBitmap(780, 490, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path); encoder.Save(output);
    }
}
