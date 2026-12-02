namespace DlssgManager.Core;

public sealed partial class InstallService
{
    // Inventory the exact roots replaced by the existing transaction, including files
    // left there by an older release. An inactive loader or removed plug-in must appear.
    private static async Task<List<InstalledFile>> ReadPreviewFilesAsync(string directory, IEnumerable<string> roots, CancellationToken token)
    {
        var live = await ReadLiveInventoryAsync(directory, roots.Where(path => !SameRelative(path, RecordName)), token);
        return live.Files.Select(file => new InstalledFile(file.Path, file.Size, file.Sha256)).ToList();
    }

    private static List<MaintenanceFileChange> GameFileChanges(IEnumerable<InstalledFile> before, IEnumerable<InstalledFile> after)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var oldFiles = before.ToDictionary(file => Normalize(file.Path), file => file.Sha256, comparer);
        var newFiles = after.ToDictionary(file => Normalize(file.Path), file => file.Sha256, comparer);
        var changes = new List<MaintenanceFileChange>();
        foreach (var path in oldFiles.Keys.Union(newFiles.Keys, comparer).OrderBy(path => path, comparer))
        {
            var oldHash = oldFiles.GetValueOrDefault(path);
            var newHash = newFiles.GetValueOrDefault(path);
            if (comparer.Equals(oldHash, newHash)) continue;
            var kind = oldHash is null ? MaintenanceChangeKind.Add : newHash is null ? MaintenanceChangeKind.Remove : MaintenanceChangeKind.Replace;
            changes.Add(new(path, kind, oldHash, newHash));
        }
        return changes;
    }

    private static void CheckPreviewSnapshot(Snapshot snapshot, IReadOnlyList<InstalledFile>? approvedFiles)
    {
        if (approvedFiles is null) return;
        var captured = snapshot.Files.Where(file => !SameRelative(file.Path, RecordName))
            .Select(file => new InstalledFile(file.Path, file.Size, file.Sha256));
        if (GameFileChanges(approvedFiles, captured).Count > 0) throw new IOException("maint_stale");
    }
}
