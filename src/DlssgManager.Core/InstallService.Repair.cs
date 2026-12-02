using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DlssgManager.Core;

public enum MaintenanceChangeKind { Add, Replace, Remove }
public sealed record MaintenanceFileChange(string Path, MaintenanceChangeKind Kind, string? BeforeSha256, string? AfterSha256);
public enum IntegrityState { Intact, Missing, Modified, Unreadable }
public sealed record IntegrityEntry(string Path, IntegrityState State, string ExpectedSha256, string? ActualSha256);
public sealed record InstallationVerification(InstallationRecord? Record, IReadOnlyList<IntegrityEntry> Files)
{
    public bool IsIntact => Record is not null && Files.All(file => file.State == IntegrityState.Intact);
    public bool HasMissing => Files.Any(file => file.State == IntegrityState.Missing);
    public bool HasProtectedChanges => Files.Any(file => file.State is IntegrityState.Modified or IntegrityState.Unreadable);
}
public sealed record RepairPreview(bool CanRepair, string? BlockReason, IReadOnlyList<MaintenanceFileChange> Changes, string Fingerprint);

public sealed partial class InstallService
{
    private sealed record RepairSource(InstalledFile Expected, string? SourcePath, byte[]? Content);
    private sealed record RepairPlan(RepairPreview Preview, InstallationRecord? Record, IReadOnlyList<RepairSource> Sources);

    public async Task<InstallationVerification> VerifyInstallationAsync(string renderingDirectory, CancellationToken cancellationToken = default)
    {
        var directory = ValidateGameDirectory(renderingDirectory);
        var recordPath = Child(directory, RecordName);
        if (!Exists(recordPath)) return new(null, []);
        var record = await ReadValidatedRecordFileAsync(directory, recordPath, cancellationToken, inspectIndividualFiles: true);
        var files = new List<IntegrityEntry>(record.Files.Count);
        foreach (var file in record.Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? actual = null;
            IntegrityState state;
            try
            {
                var current = await InventoryFileAsync(directory, file.Path, cancellationToken);
                actual = current.Sha256;
                state = current.Size == file.Size && HashEquals(actual, file.Sha256) ? IntegrityState.Intact : IntegrityState.Modified;
            }
            catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                // A regular file occupying a parent directory also produces this exception.
                var parent = Path.GetDirectoryName(Child(directory, file.Path));
                while (parent is not null && !Exists(parent)) parent = Path.GetDirectoryName(parent);
                state = Directory.Exists(parent) ? IntegrityState.Missing : IntegrityState.Unreadable;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { state = IntegrityState.Unreadable; }
            files.Add(new(file.Path, state, file.Sha256, actual));
        }
        return new(record, files);
    }

    public async Task<RepairPreview> PreviewRepairAsync(GameScan scan, ReleasePackage? package,
        OptiPatcherPackage? addon = null, CancellationToken cancellationToken = default) =>
        (await PlanRepairAsync(scan, package, addon, cancellationToken)).Preview;

    private async Task<RepairPlan> PlanRepairAsync(GameScan scan, ReleasePackage? package, OptiPatcherPackage? addon, CancellationToken token)
    {
        static RepairPlan Block(string reason) => new(new(false, reason, [], ""), null, []);
        if (scan.RenderingDirectory is null || scan.RenderingExe is null) return Block("maint_no_record");
        var directory = ValidateGameDirectory(scan.RenderingDirectory);
        if (Exists(Child(directory, JournalName))) return Block("maint_pending");
        var report = await VerifyInstallationAsync(directory, token);
        var record = report.Record;
        if (record is null) return Block("maint_no_record");
        if (record.Provider != scan.Provider || !SamePath(record.RenderingExe, scan.RenderingExe)) return Block("maint_stale");
        if (record.Files.Count(f => IsProxyFile(f.Path)) != 1) return Block("mod_record");
        if (report.HasProtectedChanges) return Block("maint_protected");
        if (!report.HasMissing) return Block("maint_no_changes");
        var missingPaths = report.Files.Where(f => f.State == IntegrityState.Missing).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = record.Files.Where(f => missingPaths.Contains(f.Path)).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        // InspectMod reports missing configuration and external proxies as record errors, too.
        // Our validated record and full independent inventory establish which concrete files are missing.
        bool repairableCheck(CheckResult check) => check.Code is "package_ready" or "mod_modified" ||
            check.Code == "mod_record" && missing.Any(f => IsMutableConfiguration(f.Path) || record.ExternalOptiScaler && SameRelative(f.Path, record.Proxy));
        var fresh = await new GameScanner().ScanAsync(scan.Root, package, scan.RenderingExe, token, record.Provider);
        var blocker = scan.Checks.Concat(fresh.Checks).FirstOrDefault(c => c.Level == CheckLevel.Blocked && !repairableCheck(c));
        if (blocker is not null) return Block(blocker.Code);
        if (fresh.RenderingExe is null || !SamePath(fresh.RenderingExe, record.RenderingExe)) return Block("render_exe");
        try { ValidateUnexpectedProxyRoots(directory, ProxyNames.Concat(ProxyNames.Select(p => p + ".disabled")), record); }
        catch (IOException) { return Block("proxy_conflict"); }
        if (record.Provider == ModProvider.OptiScaler)
        {
            var optionsBlocker = OptiScalerSupport.EvaluateOptions(null, record.Options, fresh).FirstOrDefault(c => c.Level == CheckLevel.Blocked);
            if (optionsBlocker is not null) return Block(optionsBlocker.Code);
        }
        if (record.Options.OptiPatcherEnabled)
        {
            var validated = fresh with { Checks = fresh.Checks.Where(c => !repairableCheck(c)).ToArray() };
            var addonBlocker = OptiPatcherSupport.Assess(validated, record.OptiPatcherRelease!.Version).Checks
                .Concat(EvaluateOptiPatcherConflicts(directory, record)).FirstOrDefault(c => c.Level == CheckLevel.Blocked);
            if (addonBlocker is not null) return Block(addonBlocker.Code);
            // Rolling back to an active ASI must be verifiable with its license and loader configuration.
            if (!missingPaths.Contains(OptiPatcherRelativePath) &&
                (missingPaths.Contains("OptiScaler.ini") || missingPaths.Contains(OptiPatcherLicenseRelativePath))) return Block("maint_addon_backup");
        }
        var sources = await FindRepairSourcesAsync(directory, record, missing, package, addon, token);
        if (sources.Count != missing.Length) return Block("maint_no_source");
        var changes = missing.Select(f => new MaintenanceFileChange(f.Path, MaintenanceChangeKind.Add, null, f.Sha256)).ToArray();
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { record, changes }, Json)));
        return new(new(true, null, changes, fingerprint), record, sources);
    }

    private static bool HashEquals(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static async Task<List<RepairSource>> FindRepairSourcesAsync(string directory, InstallationRecord record, InstalledFile[] missing,
        ReleasePackage? package, OptiPatcherPackage? addon, CancellationToken token)
    {
        var sources = new List<RepairSource>();
        var needed = missing.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var samePackage = package is { SupportedLayout: true } && package.Provider == record.Provider && package.Variant == record.Variant &&
            !package.Checks.Any(c => c.Level == CheckLevel.Blocked) && package.Release.ReleaseId == record.ReleaseId &&
            package.Release.AssetId == record.AssetId && package.Release.Version == record.Version && HashEquals(package.Release.Sha256, record.PackageSha256);
        foreach (var file in missing)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                RepairSource? source = null;
                if (IsOptiPatcherInstalledFile(file.Path))
                {
                    if (addon is not null && OptiPatcherIdentityMatches(record, record.Options, addon))
                    {
                        await OptiPatcherReleaseService.ValidatePackageAsync(addon, token);
                        var name = SameRelative(file.Path, OptiPatcherRelativePath) ? "OptiPatcher.asi" : "LICENSE";
                        var path = Child(addon.Directory, name);
                        await VerifyFileAsync(path, file.Size, file.Sha256, token);
                        source = new(file, path, null);
                    }
                }
                else if (samePackage) source = await SourceFromPackageAsync(package!, record, file, token);
                if (source is null) continue;
                sources.Add(source);
                needed.Remove(file.Path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            { /* An exact verified backup can still provide this file. */ }
        }
        var cursor = record.HistoryBackupDirectory ?? record.BackupDirectory;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (needed.Count > 0 && seen.Count < 256 && seen.Add(cursor))
        {
            try
            {
                var snapshot = await LoadSnapshotAsync(directory, cursor, token, verifyPayload: false);
                var original = Child(directory, cursor + "/original");
                foreach (var file in needed.Values.ToArray())
                {
                    // A snapshot can contain the same proxy under its active or disabled name.
                    var entry = snapshot.Files.FirstOrDefault(e => e.Size == file.Size && HashEquals(e.Sha256, file.Sha256) &&
                        (SameRelative(e.Path, file.Path) || IsProxyFile(e.Path) && IsProxyFile(file.Path)));
                    if (entry is null) continue;
                    var path = Child(original, entry.Path);
                    await VerifyFileAsync(path, file.Size, file.Sha256, token);
                    sources.Add(new(file, path, null));
                    needed.Remove(file.Path);
                }
                if (needed.Count == 0 || !snapshot.Files.Any(f => SameRelative(f.Path, RecordName))) break;
                var parent = await ReadValidatedRecordFileAsync(directory, Child(original, RecordName), token);
                cursor = parent.HistoryBackupDirectory ?? parent.BackupDirectory;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { break; }
        }
        return sources;
    }

    private static async Task<RepairSource?> SourceFromPackageAsync(ReleasePackage package, InstallationRecord record, InstalledFile expected, CancellationToken token)
    {
        var relative = Normalize(expected.Path);
        bool proxy = SameRelative(relative, record.Proxy) || SameRelative(relative, record.Proxy + ".disabled");
        var nativePath = record.Provider switch
        {
            ModProvider.Sm86 when proxy => SameRelative(record.Proxy, "version.dll") ? record.Proxy : "alternatives/" + record.Proxy,
            ModProvider.Sm86 when relative.StartsWith("dlssg_sm86/", StringComparison.OrdinalIgnoreCase) || SameRelative(relative, "dlssg_sm86.ini") => relative,
            ModProvider.Anr when proxy && record.Variant == "full" => "game/dxgi.dll",
            ModProvider.Anr when SameRelative(relative, "OptiScaler.ini") && record.Variant == "full" => "game/OptiScaler.ini",
            ModProvider.Anr when relative.StartsWith(AnrProviderRoot + "/", StringComparison.OrdinalIgnoreCase) =>
                record.Variant == "full" ? "game/" + relative : "Apex Neural Rendering FG/" + relative[(AnrProviderRoot.Length + 1)..],
            ModProvider.OptiScaler when proxy => "OptiScaler.dll",
            ModProvider.OptiScaler => OptiScalerReleaseService.InstallableFiles.FirstOrDefault(f => SameRelative(OptiScalerDestination(f), relative)),
            _ => null
        };
        if (nativePath is null) return null;
        var native = package.Files.SingleOrDefault(f => SameRelative(f.Path, nativePath));
        if (native is null) return null;
        var path = Child(package.Directory, native.Path);
        if (native.Size == expected.Size && HashEquals(native.Sha256, expected.Sha256))
        {
            await VerifyFileAsync(path, expected.Size, expected.Sha256, token);
            return new(expected, path, null);
        }
        if (!IsMutableConfiguration(expected.Path) || native.Size > 1024 * 1024) return null;
        Func<string, string> configure;
        if (SameRelative(expected.Path, "dlssg_sm86.ini") && record.Provider == ModProvider.Sm86)
            configure = text => ConfigureIni(text, record.Options);
        else if (SameRelative(expected.Path, AnrIniPath) && record.Provider == ModProvider.Anr)
            configure = text => ConfigureAnrIni(text, record.Options);
        else if (SameRelative(expected.Path, "OptiScaler.ini") && record.Provider == ModProvider.OptiScaler)
            configure = text => ConfigureOptiScalerIni(ConfigureOptiPatcherIni(text, record.Options.OptiPatcherEnabled), record.Options);
        else if (SameRelative(expected.Path, "OptiScaler.ini") && record.Provider == ModProvider.Anr && record.Variant == "full")
            configure = ConfigureAnrRouting;
        else return null;
        await VerifyFileAsync(path, native.Size, native.Sha256, token);
        var bytes = Encoding.UTF8.GetBytes(configure(await File.ReadAllTextAsync(path, token)));
        return bytes.LongLength == expected.Size && HashEquals(Convert.ToHexString(SHA256.HashData(bytes)), expected.Sha256)
            ? new(expected, null, bytes) : null;
    }

    public async Task<InstallOutcome> RepairAsync(GameScan scan, ReleasePackage? package, OptiPatcherPackage? addon,
        RepairPreview confirmed, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!confirmed.CanRepair || scan.RenderingDirectory is null) throw new InvalidOperationException("maint_stale");
        var directory = ValidateGameDirectory(scan.RenderingDirectory);
        using var operationLock = AcquireLock(directory);
        var plan = await PlanRepairAsync(scan, package, addon, cancellationToken);
        if (!plan.Preview.CanRepair || plan.Preview.Fingerprint != confirmed.Fingerprint ||
            !plan.Preview.Changes.SequenceEqual(confirmed.Changes)) throw new InvalidOperationException(plan.Preview.BlockReason ?? "maint_stale");
        var record = plan.Record!;
        var roots = InstallationRoots(record, record.Proxy, record.Provider).Append(record.Proxy + ".disabled").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        EnsureGameClosed(record.RenderingExe, directory);
        EnsureDiskSpace(directory, checked(EstimateRootsBytes(directory, roots) * 2 + plan.Sources.Sum(s => s.Expected.Size) + 16L * 1024 * 1024));
        var stageRelative = ".dlssg-manager-stage-" + Guid.NewGuid().ToString("N");
        var stage = Child(directory, stageRelative);
        Directory.CreateDirectory(stage);
        try
        {
            progress?.Report(new("install_staging", 5));
            foreach (var source in plan.Sources)
            {
                var dest = Child(stage, source.Expected.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (source.Content is not null) await File.WriteAllBytesAsync(dest, source.Content, cancellationToken);
                else await CopyFileAsync(source.SourcePath!, dest, cancellationToken);
                await VerifyFileAsync(dest, source.Expected.Size, source.Expected.Sha256, cancellationToken);
            }
            progress?.Report(new("install_backup", 40));
            var snapshot = await CreateSnapshotAsync(directory, roots, cancellationToken);
            await ValidateSnapshotOptiPatcherAsync(directory, snapshot, cancellationToken);
            // Revalidate the inventory, sources, current game checks and transaction target after staging and backup.
            var final = await PlanRepairAsync(scan, package, addon, cancellationToken);
            if (!final.Preview.CanRepair || final.Preview.Fingerprint != confirmed.Fingerprint)
                throw new InvalidOperationException(final.Preview.BlockReason ?? "maint_stale");
            await VerifySnapshotSourceAsync(directory, snapshot, cancellationToken);
            EnsureGameClosed(record.RenderingExe, directory);
            var updated = record with { BackupDirectory = snapshot.RelativeDirectory, HistoryBackupDirectory = null, Operation = "repair", InstalledAt = DateTimeOffset.UtcNow };
            await WriteJsonAsync(Child(stage, RecordName), updated, cancellationToken);
            await WriteJournalAsync(directory, snapshot, stageRelative, cancellationToken, record.RenderingExe);
            var mutated = false;
            try
            {
                progress?.Report(new("install_commit", 75));
                cancellationToken.ThrowIfCancellationRequested();
                await VerifySnapshotSourceAsync(directory, snapshot, cancellationToken);
                EnsureGameClosed(record.RenderingExe, directory);
                var activeProxy = Child(directory, record.Proxy);
                var heldProxy = Child(stage, "existing-loader");
                if (File.Exists(activeProxy))
                {
                    File.Move(activeProxy, heldProxy);
                    mutated = true;
                }
                var loader = record.Files.Single(f => SameRelative(f.Path, record.Proxy) || SameRelative(f.Path, record.Proxy + ".disabled"));
                foreach (var source in plan.Sources.Where(s => !SameRelative(s.Expected.Path, loader.Path)))
                {
                    var dest = Child(directory, source.Expected.Path);
                    var parent = Path.GetDirectoryName(dest)!;
                    if (!Directory.Exists(parent))
                    {
                        mutated = true;
                        Directory.CreateDirectory(parent);
                    }
                    File.Move(Child(stage, source.Expected.Path), dest);
                    mutated = true;
                }
                var pendingLoader = File.Exists(heldProxy) ? heldProxy : Child(stage, loader.Path);
                var publishLoader = File.Exists(pendingLoader);
                foreach (var file in record.Files)
                {
                    var target = publishLoader && SameRelative(file.Path, loader.Path) ? pendingLoader : Child(directory, file.Path);
                    await VerifyFileAsync(target, file.Size, file.Sha256, CancellationToken.None);
                }
                ValidateUnexpectedProxyRoots(directory, ProxyNames.Concat(ProxyNames.Select(p => p + ".disabled")), record);
                if (record.Options.OptiPatcherEnabled) await ValidateOptiPatcherActivationAsync(directory, record.Files, CancellationToken.None);
                EnsureGameClosed(record.RenderingExe, directory);
                if (publishLoader)
                {
                    File.Move(pendingLoader, Child(directory, loader.Path));
                    mutated = true;
                }
                File.Move(Child(stage, RecordName), Child(directory, RecordName), true);
                File.Delete(Child(directory, JournalName));
            }
            catch (Exception error)
            {
                if (mutated)
                {
                    // A newly started game must close before a loader is restored. The journal
                    // and verified snapshot remain available if recovery has to run next time.
                    EnsureGameClosed(record.RenderingExe, directory);
                    await RollBackOrThrowAsync(directory, snapshot, error);
                }
                else File.Delete(Child(directory, JournalName));
                throw;
            }
            progress?.Report(new("maint_done", 100));
            return new(updated, "maint_done", true);
        }
        finally { CleanupStage(directory, stageRelative); }
    }
}
