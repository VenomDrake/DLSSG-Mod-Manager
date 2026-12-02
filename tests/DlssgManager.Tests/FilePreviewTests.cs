using DlssgManager.Core;

namespace DlssgManager.Tests;

public static partial class InstallationTests
{
    public static async Task RunFilePreviewsAsync()
    {
        var fixture = await FixtureAsync();
        var service = new InstallService();
        var options = new ModOptions();
        IReadOnlyList<MaintenanceFileChange> shown = [];
        var canceled = await service.InstallAsync(fixture.Scan(), fixture.Package, options,
            confirmChanges: changes => { shown = changes; return false; });
        Assert(!canceled.Changed && canceled.Message == "canceled" && shown.Count == 5 &&
            shown.All(f => f.Kind == MaintenanceChangeKind.Add && f.AfterSha256?.Length == 64), "fresh preview shows all five new game files");
        Assert(!Directory.Exists(Path.Combine(fixture.Game, ".dlssg-manager-backups")) &&
            !File.Exists(Path.Combine(fixture.Game, InstallService.RecordName)) &&
            !Directory.EnumerateDirectories(fixture.Game, ".dlssg-manager-stage-*").Any(), "cancel before backup or file replacement");
        var installed = await service.InstallAsync(fixture.Scan(), fixture.Package, options,
            confirmChanges: changes => changes.SequenceEqual(shown));
        Assert(installed.Changed, "confirmed installs exactly the files shown");
        await service.InstallAsync(fixture.Scan(ModState.Managed), fixture.Package, options with { Multiplier = 3 },
            confirmChanges: changes => { shown = changes; return false; });
        Assert(shown is [{ Path: "dlssg_sm86.ini", Kind: MaintenanceChangeKind.Replace }], "settings preview excludes identical files");
        await service.DisableAsync(fixture.Game, confirmChanges: changes => { shown = changes; return false; });
        Assert(shown.Any(f => f is { Path: "version.dll", Kind: MaintenanceChangeKind.Remove }) &&
            shown.Any(f => f is { Path: "version.dll.disabled", Kind: MaintenanceChangeKind.Add }) &&
            File.Exists(Path.Combine(fixture.Game, "version.dll")), "declining deactivation preserves the loader");
        var note = Path.Combine(fixture.Game, "dlssg_sm86", "notes.txt");
        await File.WriteAllTextAsync(note, "first");
        await ThrowsAsync<IOException>(() => service.InstallAsync(fixture.Scan(ModState.Managed), fixture.Package,
            options with { Multiplier = 3 }, confirmChanges: changes =>
            {
                Assert(changes.Any(f => f is { Path: "dlssg_sm86/notes.txt", Kind: MaintenanceChangeKind.Remove }), "preview lists extra files in replaced roots");
                File.WriteAllText(note, "changed while preview open");
                return true;
            }));
        Assert(await File.ReadAllTextAsync(note) == "changed while preview open" && (await service.ReadRecordAsync(fixture.Game))?.Options.Multiplier == 2,
            "changed preview aborts without applying settings or deleting user data");
        Console.WriteLine("PASS file confirmations: install, settings, deactivation, cancellation, stale preview and user-added file");
    }
}
