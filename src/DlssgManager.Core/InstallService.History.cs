using System.Security.Cryptography;
using System.Text.Json;

namespace DlssgManager.Core;

public sealed record BackupHistoryEntry(string Id, DateTimeOffset CreatedAt, ModProvider? Provider,
    string? Version, string? State, string Operation);
public sealed record BackupRestorePreview(string BackupId, string Fingerprint, IReadOnlyList<MaintenanceFileChange> Changes);

public sealed partial class InstallService
{
    private sealed record HistoryStep(BackupHistoryEntry Entry, InstallationRecord Current, InstallationRecord? Previous, Snapshot Backup);
    private sealed record RestoreSource(SnapshotFile File, string Directory);
    private sealed record HistoryPlan(BackupRestorePreview Preview, InstallationRecord Current, Snapshot Live,
        Snapshot Target, IReadOnlyList<RestoreSource> Sources);
    private static readonly StringComparer HistoryNames = StringComparer.OrdinalIgnoreCase;

    public async Task<IReadOnlyList<BackupHistoryEntry>> ListBackupHistoryAsync(string renderingDirectory, CancellationToken token = default)
    {
        var directory = ValidateGameDirectory(renderingDirectory);
        var steps = await ReadHistoryAsync(directory, null, token);
        return steps.Select(s => s.Entry).ToArray();
    }

    private async Task<List<HistoryStep>> ReadHistoryAsync(string directory, string? selected, CancellationToken token)
    {
        if (File.Exists(Child(directory, JournalName)))
            throw new InvalidOperationException("maint_pending");
        var record = await ReadRecordAsync(directory, token);
        var visited = new HashSet<string>(HistoryNames);
        var steps = new List<HistoryStep>();
        while (record is not null)
        {
            token.ThrowIfCancellationRequested();
            var id = Normalize(record.HistoryBackupDirectory ?? record.BackupDirectory);
            if (!visited.Add(id) || steps.Count >= 1024) throw new InvalidDataException("The backup history contains a cycle or is too long.");
            var backup = await LoadSnapshotAsync(directory, id, token, verifyPayload: selected is not null);
            var recordRoot = backup.Roots.SingleOrDefault(r => SameRelative(r.Path, RecordName));
            if (recordRoot is null || recordRoot.Directory)
                throw new InvalidDataException("The backup does not identify the previous installation.");
            var previous = recordRoot.Existed
                ? await ReadValidatedRecordFileAsync(directory, Child(directory, id + "/original/" + RecordName), token)
                : null;
            if (previous is not null && !SamePath(previous.RenderingExe, record.RenderingExe))
                throw new InvalidDataException("A backup refers to a different game executable.");
            var when = backup.CreatedAt ?? new DateTimeOffset(File.GetLastWriteTimeUtc(Child(directory, id + "/snapshot.json")));
            var operation = record.Operation switch
            {
                "repair" => "repair",
                "disable" => "disable",
                _ when previous is null => "install",
                _ when previous.Provider != record.Provider => "switch",
                _ when previous.Version != record.Version || previous.AssetId != record.AssetId || previous.PackageSha256 != record.PackageSha256 => "update",
                _ => "settings"
            };
            var entry = new BackupHistoryEntry(id, when, previous?.Provider, previous?.Version, previous?.State, operation);
            steps.Add(new(entry, record, previous, backup));
            if (selected is not null && SameRelative(id, selected)) return steps;
            record = previous;
        }
        if (selected is not null) throw new InvalidOperationException("The selected backup no longer belongs to the current installation.");
        return steps;
    }

    public async Task<BackupRestorePreview> PreviewRestoreAsync(string renderingDirectory, string backupId, CancellationToken token = default)
        => (await BuildHistoryPlanAsync(ValidateGameDirectory(renderingDirectory), backupId, token)).Preview;

    // A disable backup may contain only a proxy or INI. Overlay each captured root, newest first,
    // until the desired point is reached. Files outside those roots retain their live contents.
    private async Task<HistoryPlan> BuildHistoryPlanAsync(string directory, string id, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(id) || !IsBackupRelative(id)) throw new InvalidDataException("Invalid backup selection.");
        var steps = await ReadHistoryAsync(directory, id, token);
        var current = steps[0].Current;
        var roots = new Dictionary<string, (SnapshotRoot Root, Snapshot? Backup)>(HistoryNames);
        foreach (var step in steps)
        {
            foreach (var root in step.Backup.Roots) roots[Normalize(root.Path)] = (root, step.Backup);
            // Old releases kept the pre-install pointer on disable and did not store the disable point.
            if (step.Current.State == "Disabled" && step.Current.HistoryBackupDirectory is null &&
                !(step.Current.Provider == ModProvider.Anr && step.Current.ExternalOptiScaler))
            {
                var disabled = step.Current.Proxy + ".disabled";
                if (!step.Backup.Roots.Any(r => SameRelative(r.Path, disabled)))
                    roots[disabled] = (new(disabled, false, false), step.Backup);
            }
        }
        ValidateUnexpectedProxyRoots(directory, ProxyNames.Concat(ProxyNames.Select(name => name + ".disabled")), current);
        var previous = steps[^1].Previous;
        if (current.Options.OptiPatcherEnabled || previous?.Options.OptiPatcherEnabled == true)
        {
            // An activation or rollback validates the entire loader, even for an old partial disable snapshot.
            foreach (var path in OptiPatcherInstalledPaths.Append("OptiScaler.ini"))
                roots.TryAdd(path, (new(path, false, false), null));
        }
        var live = await ReadLiveInventoryAsync(directory, roots.Keys, token);
        var liveFiles = live.Files.ToDictionary(f => Normalize(f.Path), HistoryNames);
        var owned = current.Files.ToDictionary(f => Normalize(f.Path), HistoryNames);
        var desired = new Dictionary<string, RestoreSource>(HistoryNames);
        var targetRoots = new List<SnapshotRoot>();
        var directories = new HashSet<string>(HistoryNames);
        foreach (var (name, value) in roots.OrderBy(kv => kv.Key, HistoryNames))
        {
            var root = value.Backup is null ? live.Roots.Single(r => SameRelative(r.Path, name)) : value.Root;
            var source = value.Backup ?? live;
            var baseDirectory = value.Backup is null ? directory : Child(directory, source.RelativeDirectory + "/original");
            foreach (var f in source.Files.Where(f => UnderHistoryRoot(f.Path, name)))
                desired.Add(Normalize(f.Path), new(f, baseDirectory));
            foreach (var d in source.Directories.Where(d => UnderHistoryRoot(d, name))) directories.Add(Normalize(d));

            // Logs, saves and other user additions inside a managed directory are not owned by the manager.
            foreach (var file in live.Files.Where(f => UnderHistoryRoot(f.Path, name) && !SameRelative(f.Path, name)))
            {
                if (owned.ContainsKey(file.Path) || desired.ContainsKey(file.Path)) continue;
                if (root.Existed && !root.Directory) throw new IOException("A user file conflicts with the backup: " + file.Path);
                desired.Add(file.Path, new(file, directory));
                root = new(name, true, true);
                for (var parent = Normalize(Path.GetDirectoryName(file.Path)!); !SameRelative(parent, name); parent = Normalize(Path.GetDirectoryName(parent)!))
                    directories.Add(parent);
            }
            targetRoots.Add(root);
        }
        var changes = new List<MaintenanceFileChange>();
        foreach (var name in liveFiles.Keys.Union(desired.Keys, HistoryNames).Order(HistoryNames))
        {
            liveFiles.TryGetValue(name, out var before);
            desired.TryGetValue(name, out var source);
            var after = source?.File;
            if (string.Equals(before?.Sha256, after?.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
            if (before is not null && !SameRelative(name, RecordName) &&
                (!owned.TryGetValue(name, out var declared) || !HistoryNames.Equals(declared.Sha256, before.Sha256)))
                throw new IOException("A file was changed outside the manager and would be overwritten: " + name);
            changes.Add(new(name, before is null ? MaintenanceChangeKind.Add : after is null ? MaintenanceChangeKind.Remove : MaintenanceChangeKind.Replace,
                before?.Sha256, after?.Sha256));
        }
        var target = new Snapshot("", targetRoots, desired.Values.Select(s => s.File).OrderBy(f => f.Path, HistoryNames).ToArray(),
            directories.Order(HistoryNames).ToArray());
        // Partial backups inherit untouched runtime files. Validate those files too before reactivating a loader.
        if (previous is not null)
        {
            foreach (var expected in previous.Files.Where(f => !IsMutableConfiguration(f.Path)))
            {
                if (!target.Roots.Any(r => UnderHistoryRoot(expected.Path, r.Path)))
                    await VerifyFileAsync(Child(directory, expected.Path), expected.Size, expected.Sha256, token);
                else if (desired.TryGetValue(Normalize(expected.Path), out var archived))
                {
                    if (archived.File.Size != expected.Size || !HistoryNames.Equals(archived.File.Sha256, expected.Sha256))
                        throw new InvalidDataException("A backup differs from its recorded installation: " + expected.Path);
                }
                else if (steps[^1].Entry.Operation != "repair")
                    throw new InvalidDataException("The selected backup is missing a required managed file: " + expected.Path);
            }
            if (previous.Options.OptiPatcherEnabled)
                ValidateOptiPatcherCollisions(directory, previous.Options, current);
        }
        if (SnapshotHasOptiPatcher(target))
        {
            if (previous is null || !desired.TryGetValue("OptiScaler.ini", out var ini))
                throw new InvalidDataException("The addon backup has no managed configuration.");
            await ValidateBackupAddonFilesAsync(previous, target.Files, Child(ini.Directory, ini.File.Path), token);
        }
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { directory, id = steps[^1].Entry.Id, live, target })));
        return new(new(steps[^1].Entry.Id, fingerprint, changes), current, live, target, desired.Values.ToArray());
    }

    private static bool UnderHistoryRoot(string path, string root) => SameRelative(path, root) ||
        Normalize(path).StartsWith(Normalize(root) + "/", StringComparison.OrdinalIgnoreCase);

    private static async Task<Snapshot> ReadLiveInventoryAsync(string directory, IEnumerable<string> names, CancellationToken token)
    {
        var roots = new List<SnapshotRoot>();
        var files = new List<SnapshotFile>();
        var directories = new List<string>();
        foreach (var root in names.Order(HistoryNames))
        {
            token.ThrowIfCancellationRequested();
            var absolute = Child(directory, root);
            var isDirectory = Directory.Exists(absolute);
            roots.Add(new(root, isDirectory || File.Exists(absolute), isDirectory));
            if (isDirectory)
                directories.AddRange(EnumerateTreeDirectories(absolute).Select(d => Normalize(Path.GetRelativePath(directory, d))));
            IEnumerable<string> paths = isDirectory ? EnumerateTreeFiles(absolute) : File.Exists(absolute) ? [absolute] : [];
            foreach (var path in paths)
            {
                var file = await InventoryFileAsync(directory, Normalize(Path.GetRelativePath(directory, path)), token);
                files.Add(new(file.Path, file.Size, file.Sha256));
            }
        }
        return new("", roots, files.OrderBy(f => f.Path, HistoryNames).ToArray(), directories.Order(HistoryNames).ToArray());
    }

    public async Task<InstallOutcome> RestoreBackupAsync(string renderingDirectory, BackupRestorePreview preview,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var directory = ValidateGameDirectory(renderingDirectory);
        using var operationLock = AcquireLock(directory);
        // A new recovery journal invalidates the previously approved restore plan.
        var plan = await BuildHistoryPlanAsync(directory, preview.BackupId, cancellationToken);
        if (!string.Equals(preview.Fingerprint, plan.Preview.Fingerprint, StringComparison.Ordinal) ||
            !plan.Preview.Changes.SequenceEqual(preview.Changes))
            throw new IOException("maint_stale");
        EnsureGameClosed(plan.Current.RenderingExe, directory);
        EnsureDiskSpace(directory, checked(plan.Live.Files.Sum(f => f.Size) + plan.Target.Files.Sum(f => f.Size) * 2 + 16L * 1024 * 1024));
        progress?.Report(new("restore_backup", 10));
        var stage = ".dlssg-manager-stage-" + Guid.NewGuid().ToString("N");
        try
        {
            var target = plan.Target with { RelativeDirectory = stage };
            foreach (var source in plan.Sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = source.File;
                var staged = Child(directory, stage + "/original/" + file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                await CopyFileAsync(Child(source.Directory, file.Path), staged, cancellationToken);
                await VerifyFileAsync(staged, file.Size, file.Sha256, cancellationToken);
            }
            if (SnapshotHasOptiPatcher(target))
            {
                ValidateOptiPatcherCollisions(directory, new ModOptions { Provider = ModProvider.OptiScaler, OptiPatcherEnabled = true }, plan.Current);
                await ValidateSnapshotOptiPatcherAsync(directory, target, cancellationToken);
            }
            var undo = await CreateSnapshotAsync(directory, plan.Live.Roots.Select(r => r.Path), cancellationToken);
            await ValidateSnapshotOptiPatcherAsync(directory, undo, cancellationToken);
            progress?.Report(new("install_commit", 75));
            ValidateUnexpectedProxyRoots(directory, ProxyNames.Concat(ProxyNames.Select(name => name + ".disabled")), plan.Current);
            await VerifySnapshotSourceAsync(directory, plan.Live, cancellationToken);
            await VerifySnapshotSourceAsync(directory, undo, cancellationToken);
            EnsureGameClosed(plan.Current.RenderingExe, directory);
            cancellationToken.ThrowIfCancellationRequested();
            await WriteJournalAsync(directory, undo, stage, cancellationToken, plan.Current.RenderingExe);
            try
            {
                await ApplySnapshotAsync(directory, target, undo.RelativeDirectory, cancellationToken, undoFailedDisplacement: true);
                var restored = await ReadRecordAsync(directory, cancellationToken);
                File.Delete(Child(directory, JournalName));
                return new(restored, "restore_done", true);
            }
            catch (Exception error)
            {
                if (File.Exists(Child(directory, JournalName))) await RollBackOrThrowAsync(directory, undo, error);
                throw;
            }
        }
        finally { CleanupStage(directory, stage); }
    }
}
