using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DlssgManager.Core;

// Explicit integration test: the official reviewed ASI is downloaded as DATA only.
// Every game directory, executable and base-provider package below is synthetic.
// No downloaded DLL/ASI, installer, script, game or update worker is executed.
if (args.Length != 1 || args[0] != "--live-reviewed-payload")
    throw new ArgumentException("Pass --live-reviewed-payload to download and validate the official ASI as data.");
await OptiPatcherTransactions.RunAsync();

internal static class OptiPatcherTransactions
{
    private const string Asi = "OptiScaler/plugins/OptiPatcher.asi";
    private const string License = "OptiScaler/plugins/OptiPatcher.LICENSE.txt";
    private static readonly ModOptions Off = new() { Provider = ModProvider.OptiScaler, Engine = "OptiScaler", Proxy = "dxgi.dll" };
    private static readonly ModOptions On = Off with { OptiPatcherEnabled = true, OptiSpoofing = "false" };
    private static readonly ModOptions Sm86 = new() { Provider = ModProvider.Sm86 };
    private static readonly ModOptions Anr = new() { Provider = ModProvider.Anr, Engine = "ANR", Proxy = "dxgi.dll" };
    private static readonly InstallService Installer = new();
    private static string _root = "";
    private static OptiPatcherPackage _addon = null!;
    private static int _checks;
    private sealed class ProgressNow(Action<OperationProgress> callback) : IProgress<OperationProgress>
    { public void Report(OperationProgress value) => callback(value); }
    private sealed record Fixture(string Directory, string Exe, ReleasePackage Opti, ReleasePackage Sm86, ReleasePackage Anr)
    {
        public GameScan Scan(ModProvider provider = ModProvider.OptiScaler) => new(Directory, Exe,
            [new(Exe, Path.GetFileName(Exe), 100)], null, null, ModState.Managed, null, [new("fixture", CheckLevel.Pass)])
            { Provider = provider, GraphicsApi = "DX12", DlssUpscalerPath = Path.Combine(Directory, "nvngx_dlss.dll") };
    }

    public static async Task RunAsync()
    {
        _root = Path.Combine(AppContext.BaseDirectory, "test-artifacts", "optipatcher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        // Keep positive CI transactions tied to the immutable reviewed recipe.
        // Production still follows /latest; separate release tests exercise that path.
        using (var client = new HttpClient(new PinnedReviewedReleaseHandler()))
        using (var releases = new OptiPatcherReleaseService(Path.Combine(_root, "official-package-cache"), client))
        {
            var update = await releases.EnsureLatestAsync();
            _addon = update.Package ?? throw new InvalidDataException("The official reviewed OptiPatcher payload was not available.");
            Require(_addon.SupportedLayout && !_addon.Checks.Any(c => c.Level == CheckLevel.Blocked), "the actual official addon recipe must be reviewed");
        }
        await OptiPatcherReleaseService.ValidatePackageAsync(_addon);
        await FreshAndHistoryAsync();
        await MaintenanceAsync();
        await AddonIdentityUpdateAsync();
        await ToggleAndMigrationAsync();
        await ProviderSwitchAsync();
        await ForeignPluginsAsync();
        await TamperingAsync();
        await CancellationAndRecoveryAsync();
        await DisableRecoveryAsync();
        Console.WriteLine($"PASS OptiPatcher transactions: {_checks} checks; official ASI as data, synthetic games, backup/restore/toggle/disable/switch, foreign plugins, tampering, cancellation and recovery.");
    }

    private static async Task MaintenanceAsync()
    {
        var fixture = await CreateAsync("maintenance");
        var scan = fixture.Scan();
        await Installer.InstallAsync(scan, fixture.Opti, On, optiPatcher: _addon);
        var asiPath = Path.Combine(fixture.Directory, Asi);
        var licensePath = Path.Combine(fixture.Directory, License);
        File.Delete(licensePath);
        Require((await Installer.PreviewRepairAsync(scan, fixture.Opti, _addon)).BlockReason == "maint_addon_backup",
            "repair refuses a rollback snapshot with an active plugin missing its bound license");
        File.Delete(asiPath);
        Require((await Installer.PreviewRepairAsync(scan, fixture.Opti)).BlockReason == "maint_no_source",
            "repair requires the exact pinned addon files");
        var preview = await Installer.PreviewRepairAsync(scan, fixture.Opti, _addon);
        Require(preview.CanRepair && preview.Changes.Count == 2, "both pinned addon paths are previewed: " + preview.BlockReason);
        var foreign = Path.Combine(fixture.Directory, "OptiScaler/plugins/Other.asi");
        await File.WriteAllTextAsync(foreign, "synthetic user content");
        await RejectAsync(() => Installer.RepairAsync(scan, fixture.Opti, _addon, preview));
        Require(!File.Exists(asiPath) && File.Exists(foreign), "repair rechecks foreign plugins");
        File.Delete(foreign);
        var repaired = await Installer.RepairAsync(scan, fixture.Opti, _addon, preview);
        await AssertAddonAsync(fixture, repaired.Record!);
        Require((await Installer.VerifyInstallationAsync(fixture.Directory)).IsIntact, "repair verifies reviewed addon bytes");
        var repairEntry = (await Installer.ListBackupHistoryAsync(fixture.Directory)).First();
        var undo = await Installer.PreviewRestoreAsync(fixture.Directory, repairEntry.Id);
        Require(undo.Changes.Any(c => c.Path == Asi && c.Kind == MaintenanceChangeKind.Remove), "preview lists ASI absent before repair");
        await Installer.RestoreBackupAsync(fixture.Directory, undo);
        Require(!File.Exists(asiPath) && !File.Exists(licensePath), "restoring before addon repair reproduces the missing files");

    }

    private static async Task FreshAndHistoryAsync()
    {
        var fixture = await CreateAsync("fresh");
        var note = Path.Combine(fixture.Directory, "OptiScaler/plugins/user-notes.txt");
        await WriteAsync(note, "Keep this unrelated non-ASI file.");
        var installed = (await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon)).Record!;
        await AssertAddonAsync(fixture, installed);
        Require(installed.OptiPatcherRelease?.AssetId == _addon.Release.AssetId && installed.OptiPatcherRelease.Sha256 == _addon.Release.Sha256,
            "record binds the reviewed addon release identity");
        Require(installed.Files.Any(f => Same(f.Path, Asi)) && installed.Files.Any(f => Same(f.Path, License)), "ASI and MIT licence are both owned individual files");
        Require(!installed.Files.Any(f => Same(f.Path, "OptiScaler/plugins") || Same(f.Path, "OptiScaler")), "parent directories are never owned");
        var ini = await File.ReadAllTextAsync(Path.Combine(fixture.Directory, "OptiScaler.ini"));
        Require(ini.Contains("LoadAsiPlugins=true", StringComparison.OrdinalIgnoreCase) && ini.Contains("Path=auto", StringComparison.OrdinalIgnoreCase), "loader uses the reviewed main-DLL-relative plugin directory");
        Require((await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon)).Changed == false, "unchanged reviewed addon is a no-op");
        await Installer.RestoreAsync(fixture.Directory);
        Require(!File.Exists(Path.Combine(fixture.Directory, Asi)) && !File.Exists(Path.Combine(fixture.Directory, License)) && await Installer.ReadRecordAsync(fixture.Directory) == null,
            "restoring a fresh installation removes only managed payload and record");
        Require(await File.ReadAllTextAsync(note) == "Keep this unrelated non-ASI file.", "restore preserves unrelated plugin-directory files");
    }

    private static async Task ToggleAndMigrationAsync()
    {
        var fixture = await CreateAsync("toggle-migration");
        await Installer.InstallAsync(fixture.Scan(), fixture.Opti, Off);
        var recordPath = Path.Combine(fixture.Directory, InstallService.RecordName);
        var old = JsonNode.Parse(await File.ReadAllTextAsync(recordPath))!;
        old.AsObject().Remove("OptiPatcherRelease");
        foreach (var key in new[] { "OptiPatcherEnabled", "OptiFsr4Upgrade", "OptiFsr4Model", "OptiFsr4Preset", "OptiXeSSBuildPipelines", "OptiXeSSCreateHeaps", "OptiCas", "OptiSharpness", "OptiHudFix" })
            old["Options"]!.AsObject().Remove(key);
        await File.WriteAllTextAsync(recordPath, old.ToJsonString());
        var migrated = await Installer.ReadRecordAsync(fixture.Directory);
        Require(migrated is { Options.OptiPatcherEnabled: false, OptiPatcherRelease: null }, "pre-addon schema-one installations remain valid with addon Off");
        var before = await File.ReadAllBytesAsync(Path.Combine(fixture.Directory, "OptiScaler.ini"));
        await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon);
        await Installer.DisableAsync(fixture.Directory);
        var disabled = (await Installer.ReadRecordAsync(fixture.Directory))!;
        Require(disabled.State == "Disabled" && File.Exists(Path.Combine(fixture.Directory, "dxgi.dll.disabled")), "disable deactivates the owned loader");
        await AssertAddonAsync(fixture, disabled);
        var enabled = (await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon)).Record!;
        Require(enabled.State == "Installed" && File.Exists(Path.Combine(fixture.Directory, "dxgi.dll")), "re-enable restores the loader and keeps verified addon ownership");
        var removed = (await Installer.InstallAsync(fixture.Scan(), fixture.Opti, Off)).Record!;
        Require(!File.Exists(Path.Combine(fixture.Directory, Asi)) && !File.Exists(Path.Combine(fixture.Directory, License)) && removed.OptiPatcherRelease == null,
            "turning addon Off removes both owned files and release binding");
        Require((await File.ReadAllTextAsync(Path.Combine(fixture.Directory, "OptiScaler.ini"))).Contains("LoadAsiPlugins=false", StringComparison.OrdinalIgnoreCase),
            "turning a previously managed addon Off disables its ASI loader");
        await Installer.RestoreAsync(fixture.Directory);
        await AssertAddonAsync(fixture, (await Installer.ReadRecordAsync(fixture.Directory))!);
        await Installer.RestoreAsync(fixture.Directory); // Undo re-enable to the disabled record.
        Require((await Installer.ReadRecordAsync(fixture.Directory))?.State == "Disabled", "restore retains the saved disabled state");
        await Installer.RestoreAsync(fixture.Directory); // Undo first addon enable to the legacy installation.
        Require((await Installer.ReadRecordAsync(fixture.Directory)) is { Options.OptiPatcherEnabled: false, OptiPatcherRelease: null }, "restore returns to pre-addon installation metadata");
        Require((await File.ReadAllBytesAsync(Path.Combine(fixture.Directory, "OptiScaler.ini"))).SequenceEqual(before), "restore recovers the original complete INI byte for byte");
    }

    private static async Task AddonIdentityUpdateAsync()
    {
        var fixture = await CreateAsync("addon-asset-identity-update");
        await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon);
        // Simulate the publisher reissuing the exact reviewed bytes under a new asset ID.
        // The ASI hash, official URL and recipe stay valid; only identity bookkeeping changes.
        var reissued = _addon with { Release = _addon.Release with { AssetId = _addon.Release.AssetId + 1 } };
        await OptiPatcherReleaseService.ValidatePackageAsync(reissued);
        var updated = await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: reissued);
        Require(updated.Changed && updated.Record?.OptiPatcherRelease?.AssetId == reissued.Release.AssetId,
            "same-version addon asset replacement is applied even with an unchanged base provider and options");
        Require(!(await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: reissued)).Changed,
            "reissued reviewed addon identity becomes a no-op after being recorded");
        await Installer.RestoreAsync(fixture.Directory);
        Require((await Installer.ReadRecordAsync(fixture.Directory))?.OptiPatcherRelease?.AssetId == _addon.Release.AssetId,
            "addon replacement restores the previous bound release identity");
        await AssertAddonAsync(fixture, (await Installer.ReadRecordAsync(fixture.Directory))!);
    }

    private static async Task ProviderSwitchAsync()
    {
        foreach (var provider in new[] { ModProvider.Sm86, ModProvider.Anr })
        {
            var fixture = await CreateAsync("switch-" + provider);
            await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon);
            var package = provider == ModProvider.Sm86 ? fixture.Sm86 : fixture.Anr;
            var options = provider == ModProvider.Sm86 ? Sm86 : Anr;
            await Installer.InstallAsync(fixture.Scan(provider), package, options);
            Require(!File.Exists(Path.Combine(fixture.Directory, Asi)) && !File.Exists(Path.Combine(fixture.Directory, License)), "switch to " + provider + " removes previous addon precisely");
            await Installer.RestoreAsync(fixture.Directory);
            await AssertAddonAsync(fixture, (await Installer.ReadRecordAsync(fixture.Directory))!);
        }
    }

    private static async Task ForeignPluginsAsync()
    {
        foreach (var relative in new[] { "OptiScaler/plugins/Foreign.asi", Asi, License })
        {
            var fixture = await CreateAsync("foreign-" + Path.GetFileName(relative));
            var path = Path.Combine(fixture.Directory, relative);
            await WriteAsync(path, "external file that must survive");
            await RejectAsync(() => Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon));
            Require(await File.ReadAllTextAsync(path) == "external file that must survive" && !File.Exists(Path.Combine(fixture.Directory, "dxgi.dll")), "fresh addon enable protects " + relative);
        }
        var late = await CreateAsync("late-foreign");
        var lateFile = Path.Combine(late.Directory, "OptiScaler/plugins/Late.ASI");
        await RejectAsync(() => Installer.InstallAsync(late.Scan(), late.Opti, On,
            new ProgressNow(p => { if (p.Stage == "install_backup") WriteAsync(lateFile, "appeared during backup").GetAwaiter().GetResult(); }), optiPatcher: _addon));
        Require(File.Exists(lateFile) && !File.Exists(Path.Combine(late.Directory, "dxgi.dll")), "plugin safety is rechecked before commit");

        foreach (var relative in new[] { "OptiScaler/plugins/Foreign.asi", Asi })
        {
            var restore = await CreateAsync("restore-foreign-" + Path.GetFileName(relative));
            await Installer.InstallAsync(restore.Scan(), restore.Opti, On, optiPatcher: _addon);
            await Installer.InstallAsync(restore.Scan(), restore.Opti, Off);
            var foreign = Path.Combine(restore.Directory, relative); await WriteAsync(foreign, "added after disabling addon");
            await RejectAsync(() => Installer.RestoreAsync(restore.Directory));
            Require(await File.ReadAllTextAsync(foreign) == "added after disabling addon" && (await Installer.ReadRecordAsync(restore.Directory))?.Options.OptiPatcherEnabled == false,
                "restore cannot overwrite or activate a newly introduced foreign ASI");
        }
        var lateRestore = await CreateAsync("restore-late-owned-path");
        await Installer.InstallAsync(lateRestore.Scan(), lateRestore.Opti, On, optiPatcher: _addon);
        await Installer.InstallAsync(lateRestore.Scan(), lateRestore.Opti, Off);
        var lateOwnPath = Path.Combine(lateRestore.Directory, Asi);
        await RejectAsync(() => Installer.RestoreAsync(lateRestore.Directory, new ProgressNow(p =>
        {
            if (p.Stage == "restore_backup") WriteAsync(lateOwnPath, "manual file appeared during restore backup").GetAwaiter().GetResult();
        })));
        Require(await File.ReadAllTextAsync(lateOwnPath) == "manual file appeared during restore backup" &&
            (await Installer.ReadRecordAsync(lateRestore.Directory))?.Options.OptiPatcherEnabled == false,
            "restore rechecks addon ownership immediately before its commit");
    }

    private static async Task TamperingAsync()
    {
        var missing = await CreateAsync("missing-package");
        await RejectAsync(() => Installer.InstallAsync(missing.Scan(), missing.Opti, On));
        Require(!File.Exists(Path.Combine(missing.Directory, "dxgi.dll")), "an enabled addon requires the verified package");

        var installed = await CreateAsync("tampered-inventory");
        await Installer.InstallAsync(installed.Scan(), installed.Opti, On, optiPatcher: _addon);
        var recordPath = Path.Combine(installed.Directory, InstallService.RecordName);
        var original = await File.ReadAllTextAsync(recordPath);
        foreach (var mutation in new Action<JsonNode>[]
        {
            json => json["OptiPatcherRelease"] = null,
            json => json["Options"]!["OptiPatcherEnabled"] = false,
            json => json["Files"]!.AsArray().First(f => Same(f!["Path"]!.GetValue<string>(), Asi))!["Path"] = "OptiScaler/plugins/Foreign.asi",
            json => json["Files"]!.AsArray().First(f => Same(f!["Path"]!.GetValue<string>(), Asi))!["Path"] = "../outside.asi",
            json => json["OptiPatcherRelease"]!["Sha256"] = new string('0', 64)
        })
        {
            var json = JsonNode.Parse(original)!; mutation(json); await File.WriteAllTextAsync(recordPath, json.ToJsonString());
            await RejectAsync(() => Installer.ReadRecordAsync(installed.Directory));
        }
        await File.WriteAllTextAsync(recordPath, original);
        var current = await File.ReadAllBytesAsync(Path.Combine(installed.Directory, Asi));
        var unreviewed = _addon with { Release = _addon.Release with { AssetId = _addon.Release.AssetId + 1, Sha256 = new string('b', 64) } };
        await RejectAsync(() => Installer.InstallAsync(installed.Scan(), installed.Opti, On, optiPatcher: unreviewed));
        Require((await File.ReadAllBytesAsync(Path.Combine(installed.Directory, Asi))).SequenceEqual(current), "an unchanged base package cannot hide an unreviewed addon replacement behind a no-op");
        await File.AppendAllTextAsync(Path.Combine(installed.Directory, Asi), "tampered");
        await RejectAsync(() => Installer.InstallAsync(installed.Scan(), installed.Opti, Off));
        await RejectAsync(() => Installer.DisableAsync(installed.Directory));
        await RejectAsync(() => Installer.RestoreAsync(installed.Directory));
        Require((await File.ReadAllTextAsync(Path.Combine(installed.Directory, Asi))).EndsWith("tampered", StringComparison.Ordinal), "externally modified managed ASI is protected");
    }

    private static async Task CancellationAndRecoveryAsync()
    {
        var canceled = await CreateAsync("canceled");
        using (var cancel = new CancellationTokenSource())
        {
            await RejectAsync(() => Installer.InstallAsync(canceled.Scan(), canceled.Opti, On,
                new ProgressNow(p => { if (p.Stage == "install_backup") cancel.Cancel(); }), cancel.Token, _addon));
        }
        Require(!File.Exists(Path.Combine(canceled.Directory, "dxgi.dll")) && !File.Exists(Path.Combine(canceled.Directory, Asi)), "cancellation before commit leaves no installation");
        var rollback = await CreateAsync("rollback");
        await RejectAsync(() => Installer.InstallAsync(rollback.Scan(), rollback.Opti, On,
            new ProgressNow(p => { if (p.Stage == "install_commit") throw new IOException("synthetic commit failure"); }), optiPatcher: _addon));
        Require(!File.Exists(Path.Combine(rollback.Directory, "dxgi.dll")) && !File.Exists(Path.Combine(rollback.Directory, Asi)) && await Installer.ReadRecordAsync(rollback.Directory) == null,
            "commit failure rolls back addon and base provider together");

        var recovery = await CreateAsync("recovery");
        await Installer.InstallAsync(recovery.Scan(), recovery.Opti, On, optiPatcher: _addon);
        var off = (await Installer.InstallAsync(recovery.Scan(), recovery.Opti, Off)).Record!;
        await WriteAsync(Path.Combine(recovery.Directory, Asi), "half committed ASI");
        await File.WriteAllTextAsync(Path.Combine(recovery.Directory, "dxgi.dll"), "half committed loader");
        await File.WriteAllTextAsync(Path.Combine(recovery.Directory, ".dlssg-manager.transaction.json"), JsonSerializer.Serialize(new
        { SchemaVersion = 1, GameDirectory = recovery.Directory, SnapshotDirectory = off.BackupDirectory, StageDirectory = (string?)null, RenderingExe = recovery.Exe }));
        await Installer.InstallAsync(recovery.Scan(), recovery.Opti, On, optiPatcher: _addon);
        await AssertAddonAsync(recovery, (await Installer.ReadRecordAsync(recovery.Directory))!);
        Require(!File.Exists(Path.Combine(recovery.Directory, ".dlssg-manager.transaction.json")), "an interrupted addon operation recovers through the existing journal");

        var backup = await CreateAsync("corrupt-backup");
        await Installer.InstallAsync(backup.Scan(), backup.Opti, On, optiPatcher: _addon);
        var second = (await Installer.InstallAsync(backup.Scan(), backup.Opti, Off)).Record!;
        await File.WriteAllTextAsync(Path.Combine(backup.Directory, second.BackupDirectory, "original", Asi), "corrupt saved addon");
        await RejectAsync(() => Installer.RestoreAsync(backup.Directory));
        Require(!File.Exists(Path.Combine(backup.Directory, Asi)) && (await Installer.ReadRecordAsync(backup.Directory))?.Options.OptiPatcherEnabled == false,
            "corrupt addon backup is rejected before current state is changed");
    }

    private static async Task AssertAddonAsync(Fixture fixture, InstallationRecord record)
    {
        Require(record.Provider == ModProvider.OptiScaler && record.Options.OptiPatcherEnabled && record.OptiPatcherRelease != null, "addon metadata matches the standalone provider");
        foreach (var (source, target) in new[] { ("OptiPatcher.asi", Asi), ("LICENSE", License) })
        {
            var file = _addon.Files.Single(f => Same(f.Path, source));
            var installed = Path.Combine(fixture.Directory, target);
            Require(File.Exists(installed) && new FileInfo(installed).Length == file.Size && await HashAsync(installed) == file.Sha256.ToLowerInvariant(), "verified restored/installed file " + target);
        }
    }

    private static async Task DisableRecoveryAsync()
    {
        foreach (var corruptBackup in new[] { false, true })
        {
            var fixture = await CreateAsync(corruptBackup ? "disable-recovery-corrupt-backup" : "disable-recovery-foreign-asi");
            await Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon);
            await Installer.DisableAsync(fixture.Directory);
            var backupRoot = Path.Combine(fixture.Directory, ".dlssg-manager-backups");
            var snapshots = Directory.GetDirectories(backupRoot).Select(path => (Path: path, Json: JsonNode.Parse(File.ReadAllText(Path.Combine(path, "snapshot.json")))!)).ToArray();
            var disable = snapshots.Single(snapshot => snapshot.Json["Roots"]!.AsArray().Any(root => Same(root!["Path"]!.GetValue<string>(), "dxgi.dll.disabled")));
            var roots = disable.Json["Roots"]!.AsArray().Select(root => root!["Path"]!.GetValue<string>()).ToArray();
            Require(new[] { Asi, License, "OptiScaler.ini" }.All(path => roots.Any(root => Same(root, path))),
                "the disable recovery snapshot includes addon, licence and loader configuration before it can reactivate a proxy");
            var foreign = Path.Combine(fixture.Directory, "OptiScaler/plugins/Foreign.asi");
            if (corruptBackup) await File.WriteAllTextAsync(Path.Combine(disable.Path, "original", Asi), "corrupt addon in disable snapshot");
            else await WriteAsync(foreign, "foreign plugin appeared after disable");
            await File.WriteAllTextAsync(Path.Combine(fixture.Directory, ".dlssg-manager.transaction.json"), JsonSerializer.Serialize(new
            {
                SchemaVersion = 1, GameDirectory = fixture.Directory,
                SnapshotDirectory = disable.Json["RelativeDirectory"]!.GetValue<string>(),
                StageDirectory = (string?)null, RenderingExe = fixture.Exe
            }));
            await RejectAsync(() => Installer.InstallAsync(fixture.Scan(), fixture.Opti, On, optiPatcher: _addon));
            Require(!File.Exists(Path.Combine(fixture.Directory, "dxgi.dll")) && File.Exists(Path.Combine(fixture.Directory, "dxgi.dll.disabled")) &&
                File.Exists(Path.Combine(fixture.Directory, ".dlssg-manager.transaction.json")),
                "unsafe interrupted-disable recovery retains its journal and cannot reactivate the loader");
            Require((await Installer.ReadRecordAsync(fixture.Directory))?.State == "Disabled", "failed disable recovery leaves the disabled record intact");
            if (!corruptBackup) Require(await File.ReadAllTextAsync(foreign) == "foreign plugin appeared after disable", "failed disable recovery preserves foreign ASI bytes");
        }
    }

    private static async Task<Fixture> CreateAsync(string name)
    {
        var root = Path.Combine(_root, name + "-" + Guid.NewGuid().ToString("N"));
        var game = Path.Combine(root, "synthetic-game"); Directory.CreateDirectory(game);
        var exe = Path.Combine(game, "HogwartsLegacy.exe"); File.Copy(Environment.ProcessPath!, exe);
        File.Copy(Environment.ProcessPath!, Path.Combine(game, "nvngx_dlss.dll"));
        return new(game, exe, await PackageAsync(Path.Combine(root, "opti"), ModProvider.OptiScaler),
            await PackageAsync(Path.Combine(root, "sm86"), ModProvider.Sm86), await PackageAsync(Path.Combine(root, "anr"), ModProvider.Anr));
    }

    private static async Task<ReleasePackage> PackageAsync(string directory, ModProvider provider)
    {
        var content = new Dictionary<string, string>();
        if (provider == ModProvider.OptiScaler)
        {
            foreach (var native in OptiScalerReleaseService.InstallableFiles) content[native] = "synthetic provider data " + native;
            content["OptiScaler.ini"] = "; synthetic fixture\n[Upscalers]\nDx11Upscaler=auto\nDx12Upscaler=auto\nVulkanUpscaler=auto\n[Libraries]\nOptiDllPath=auto\n[FrameGen]\nFGInput=auto\nFGOutput=auto\n[User]\nKeep=42\n";
            content["fakenvapi.ini"] = "[User]\nKeep=1\n";
        }
        else if (provider == ModProvider.Sm86)
        {
            content["version.dll"] = "synthetic SM86 loader";
            content["dlssg_sm86.ini"] = "[FrameGeneration]\nEngine=DLSS\n";
            content["dlssg_sm86/backend/sm86_backend.dll"] = "synthetic backend";
            content["dlssg_sm86/kernels/fg_kernels.dll"] = "synthetic kernels";
            content["dlssg_sm86/runtime/nvngx_dlssg.dll"] = "synthetic runtime";
        }
        else
        {
            var prefix = "game/" + InstallService.AnrProviderRoot;
            content[prefix + "/dlssg/nvngx_dlssg.dll"] = "synthetic ANR library";
            content[prefix + "/dlssg/nr_fg.ini"] = "path = auto\nmodel_size = large\nnits_per_unit = 80\nmax_generated = 1\nscene_cut = 1\n";
            content[prefix + "/dlssg/kernels/pack.nrx"] = "synthetic model";
            content[prefix + "/dlssg/programs/example/pack.nrx"] = "synthetic program";
            content["game/dxgi.dll"] = "synthetic ANR loader";
            content["game/OptiScaler.ini"] = "[Libraries]\nOptiDllPath=auto\n[FrameGen]\nFGInput=nvngxfg\nFGNvngxReplacement=Apex Neural Rendering FG\n";
        }
        var files = new List<PackageFile>();
        foreach (var (relative, text) in content)
        {
            var path = Path.Combine(directory, relative); await WriteAsync(path, text);
            files.Add(new(relative, new FileInfo(path).Length, await HashAsync(path)));
        }
        var version = provider switch { ModProvider.OptiScaler => "0.9.5", ModProvider.Anr => "FG-V.B17", _ => "0.4.2" };
        return new(new(version, 1, 1, "fixture.zip", "https://github.com/optiscaler/OptiScaler/releases/download/v0.9.5/fixture.zip",
            100, new string('a', 64), DateTimeOffset.UtcNow, "https://github.com/optiscaler/OptiScaler/releases/tag/v0.9.5"), directory, files, true,
            [new("fixture", CheckLevel.Pass)]) { Provider = provider, Variant = "full" };
    }

    private static async Task WriteAsync(string path, string content)
    { Directory.CreateDirectory(Path.GetDirectoryName(path)!); await File.WriteAllTextAsync(path, content); }
    private static async Task<string> HashAsync(string path)
    { await using var stream = File.OpenRead(path); return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant(); }
    private static bool Same(string left, string right) => left.Replace('\\', '/').Equals(right.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
    private static void Require(bool condition, string message)
    { _checks++; if (!condition) throw new InvalidOperationException("FAIL addon transaction: " + message); }
    private static async Task RejectAsync(Func<Task> action)
    {
        _checks++;
        try { await action(); }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or ArgumentException or OperationCanceledException) { return; }
        throw new InvalidOperationException("Expected the addon transaction to reject this unsafe input.");
    }
}

internal sealed class PinnedReviewedReleaseHandler : DelegatingHandler
{
    public PinnedReviewedReleaseHandler() : base(new HttpClientHandler { AllowAutoRedirect = false }) { }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.RequestUri?.AbsoluteUri == OptiPatcherReleaseService.LatestReleaseUrl)
            request.RequestUri = new Uri("https://api.github.com/repos/optiscaler/OptiPatcher/releases/tags/v0.42");
        return base.SendAsync(request, token);
    }
}
