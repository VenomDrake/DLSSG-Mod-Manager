using DlssgManager.Core;

namespace DlssgManager.Tests;

public static partial class InstallationTests
{
    internal static async Task CheckProviderRepairAsync(GameScan scan, ReleasePackage package, ModOptions options, string[] paths)
    {
        var service = new InstallService();
        var directory = scan.RenderingDirectory!;
        await service.InstallAsync(scan, package, options);
        var original = (await service.VerifyInstallationAsync(directory)).Files.ToDictionary(f => f.Path);
        foreach (var path in paths) File.Delete(Path.Combine(directory, path));
        var preview = await service.PreviewRepairAsync(scan, package);
        Assert(preview.CanRepair && preview.Changes.Count == paths.Length, package.Provider + " can repair exact files: " + preview.BlockReason);
        Assert(preview.Changes.All(c => paths.Contains(c.Path) && c.BeforeSha256 == null && c.AfterSha256 == original[c.Path].ExpectedSha256),
            package.Provider + " exact SHA-256 changes");
        await service.RepairAsync(scan, package, null, preview);
        Assert((await service.VerifyInstallationAsync(directory)).IsIntact, package.Provider + " repair integrity");
    }

    public static async Task RunMaintenanceAsync()
    {
        var service = new InstallService();
        var fixture = await FixtureAsync();
        File.Copy(Path.Combine(AppContext.BaseDirectory, "fixtures/nvngx_dlssg.dll"), Path.Combine(fixture.Game, "nvngx_dlssg.dll"));
        var scan = fixture.Scan();
        var package = fixture.Package;
        var options = new ModOptions { Multiplier = 3, Proxy = "winmm.dll" };
        Assert((await service.VerifyInstallationAsync(fixture.Game)).Record is null, "unmanaged folder has no repair target");
        Assert((await service.PreviewRepairAsync(scan, package)).BlockReason == "maint_no_record", "manual install cannot be repaired");
        await service.InstallAsync(scan, package, options);
        var recordPath = Path.Combine(fixture.Game, InstallService.RecordName);
        var recordBytes = await File.ReadAllBytesAsync(recordPath);
        var initial = await service.VerifyInstallationAsync(fixture.Game);
        Assert(initial.IsIntact && !initial.HasProtectedChanges && !initial.HasMissing, "fresh installation verifies");
        Assert((await service.PreviewRepairAsync(scan, package)).BlockReason == "maint_no_changes", "healthy no-op");
        var ini = Path.Combine(fixture.Game, "dlssg_sm86.ini");
        var originalIni = await File.ReadAllBytesAsync(ini);
        var kernel = Path.Combine(fixture.Game, "dlssg_sm86/kernels/fg_kernels.dll");
        var kernelName = "dlssg_sm86/kernels/fg_kernels.dll";
        var unrelated = Path.Combine(fixture.Game, "unrelated.dll");
        File.Delete(kernel);
        File.Delete(ini);
        Directory.CreateDirectory(kernel);
        var unreadable = await service.VerifyInstallationAsync(fixture.Game);
        Assert(unreadable.Files.Single(f => f.Path == kernelName).State == IntegrityState.Unreadable &&
            (await service.PreviewRepairAsync(scan, package)).BlockReason == "maint_protected", "a directory occupying a managed filename is protected");
        Directory.Delete(kernel);
        var check = await service.VerifyInstallationAsync(fixture.Game);
        Assert(check.HasMissing && !check.HasProtectedChanges && check.Files.Count(f => f.State == IntegrityState.Missing) == 2, "missing binary and personalized INI identified");
        var originalPoints = Directory.GetDirectories(Path.Combine(fixture.Game, ".dlssg-manager-backups")).Length;
        var preview = await service.PreviewRepairAsync(scan, package);
        Assert(preview.CanRepair && preview.Changes.Count == 2 && preview.Changes.All(c => c.Kind == MaintenanceChangeKind.Add && c.BeforeSha256 == null), "exact repair preview: " + preview.BlockReason);
        Assert(Enumerable.SequenceEqual(recordBytes, await File.ReadAllBytesAsync(recordPath)) && !File.Exists(ini) && !File.Exists(kernel) &&
            Directory.GetDirectories(Path.Combine(fixture.Game, ".dlssg-manager-backups")).Length == originalPoints, "inspection and preview do not mutate game");
        var different = package with { Release = package.Release with { AssetId = 99 } };
        Assert((await service.PreviewRepairAsync(scan, different)).BlockReason == "maint_no_source", "cannot use changed asset even when filenames and version are identical");
        var cacheKernel = Path.Combine(package.Directory, kernelName);
        var cacheBytes = await File.ReadAllBytesAsync(cacheKernel);
        await File.WriteAllTextAsync(cacheKernel, "bad cached source");
        Assert((await service.PreviewRepairAsync(scan, package)).BlockReason == "maint_no_source", "tampered cache refused");
        await File.WriteAllBytesAsync(cacheKernel, cacheBytes);
        await File.WriteAllTextAsync(ini, "[Personal]\nKeep=true");
        Assert((await service.VerifyInstallationAsync(fixture.Game)).HasProtectedChanges &&
            (await service.PreviewRepairAsync(scan, package)).BlockReason == "maint_protected", "player's configuration treated as protected");
        await ThrowsAsync<InvalidOperationException>(() => service.RepairAsync(scan, package, null, preview));
        Assert((await File.ReadAllTextAsync(ini)).Contains("Keep=true") && !File.Exists(kernel), "stale preview cannot overwrite user file");
        File.Delete(ini);

        var anti = Path.Combine(fixture.Game, "EasyAntiCheat");
        Directory.CreateDirectory(anti);
        Assert((await service.PreviewRepairAsync(scan, package)).BlockReason == "anticheat", "fresh scan sees anti-cheat after analysis");
        Directory.Delete(anti);
        await ThrowsAsync<IOException>(() => service.RepairAsync(scan, package, null, preview, new ImmediateProgress(p =>
        {
            if (p.Stage == "install_commit") File.WriteAllText(kernel, "new user file during maintenance");
        })));
        Assert(await File.ReadAllTextAsync(kernel) == "new user file during maintenance" && !File.Exists(ini), "late creation retained at original path");
        File.Delete(kernel);
        using (var cancel = new CancellationTokenSource())
        {
            await ThrowsAsync<OperationCanceledException>(() => service.RepairAsync(scan, package, null, preview, new ImmediateProgress(p =>
            {
                if (p.Stage == "install_commit") cancel.Cancel();
            }), cancel.Token));
        }
        Assert(!File.Exists(kernel) && !File.Exists(ini) && !File.Exists(Path.Combine(fixture.Game, ".dlssg-manager.transaction.json")), "cancellation leaves original game and no pending operation");
        await ThrowsAsync<IOException>(() => service.RepairAsync(scan, package, null, preview, new ImmediateProgress(p =>
        {
            if (p.Stage == "install_commit")
            {
                var stage = Directory.GetDirectories(fixture.Game, ".dlssg-manager-stage-*").Single();
                File.WriteAllText(Path.Combine(stage, "dlssg_sm86.ini"), "damaged staged fixture");
            }
        })));
        Assert(!File.Exists(kernel) && !File.Exists(ini) && File.Exists(Path.Combine(fixture.Game, "winmm.dll")) &&
            Enumerable.SequenceEqual(recordBytes, await File.ReadAllBytesAsync(recordPath)), "partway failure rolls back configuration, runtime, loader and management record");
        var repaired = await service.RepairAsync(scan, package, null, preview);
        Assert(repaired.Changed && repaired.Record is { Operation: "repair", State: "Installed", Options.Multiplier: 3 } &&
            repaired.Record.BackupDirectory != initial.Record!.BackupDirectory, "repair records a new backup point and keeps settings");
        Assert((await service.VerifyInstallationAsync(fixture.Game)).IsIntact && Enumerable.SequenceEqual(originalIni, await File.ReadAllBytesAsync(ini)) &&
            await File.ReadAllTextAsync(unrelated) == "game original", "identical regenerated INI, binaries and unrelated game files");
        await service.RestoreAsync(fixture.Game);
        Assert(!File.Exists(kernel) && !File.Exists(ini) && Enumerable.SequenceEqual(recordBytes, await File.ReadAllBytesAsync(recordPath)), "undo returns exact pre-repair state");
        await service.RepairAsync(scan, package, null, await service.PreviewRepairAsync(scan, package));
        await service.DisableAsync(fixture.Game);
        var active = Path.Combine(fixture.Game, "winmm.dll");
        var disabled = active + ".disabled";
        File.Delete(disabled);
        var disabledPreview = await service.PreviewRepairAsync(scan, different);
        Assert(disabledPreview.CanRepair && disabledPreview.Changes.Single().Path == "winmm.dll.disabled", "history provides exact prior proxy after latest release advances: " + disabledPreview.BlockReason);
        await service.RepairAsync(scan, different, null, disabledPreview);
        Assert(!File.Exists(active) && File.Exists(disabled) && (await service.ReadRecordAsync(fixture.Game))?.State == "Disabled", "repair keeps disabled loader disabled");
        File.Delete(kernel);
        await File.WriteAllTextAsync(active, "unknown loader");
        Assert((await service.PreviewRepairAsync(scan, package)).CanRepair == false && await File.ReadAllTextAsync(active) == "unknown loader", "blocked foreign loader preserved");
        Console.WriteLine("PASS maintenance: read-only integrity, exact file previews, missing data/config, cache identity, verified backup fallback, protected files, cancellation, stale previews, anti-cheat, undo, disabled loaders.");
    }
}
