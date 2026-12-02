namespace DlssgManager.Core;

public sealed partial class InstallService
{
    public const string OptiPatcherRelativePath = "OptiScaler/plugins/OptiPatcher.asi";
    public const string OptiPatcherLicenseRelativePath = "OptiScaler/plugins/OptiPatcher.LICENSE.txt";
    private static readonly string[] OptiPatcherInstalledPaths = [OptiPatcherRelativePath, OptiPatcherLicenseRelativePath];
    private static bool IsOptiPatcherInstalledFile(string path) =>
        OptiPatcherInstalledPaths.Contains(Normalize(path), StringComparer.OrdinalIgnoreCase);

    private static bool OptiPatcherIdentityMatches(InstallationRecord previous, ModOptions options, OptiPatcherPackage? package)
    {
        if (!options.OptiPatcherEnabled) return previous.OptiPatcherRelease is null;
        var old = previous.OptiPatcherRelease;
        var current = package?.Release;
        return old is not null && current is not null && old.Version == current.Version && old.ReleaseId == current.ReleaseId &&
            old.AssetId == current.AssetId && string.Equals(old.Sha256, current.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsValidOptiPatcherRecord(InstallationRecord record)
    {
        if (!record.Options.OptiPatcherEnabled)
            return record.OptiPatcherRelease is null && !record.Files.Any(file => IsOptiPatcherInstalledFile(file.Path));
        if (record.Provider != ModProvider.OptiScaler || record.OptiPatcherRelease is null) return false;
        var reviewed = OptiPatcherReleaseService.ReviewedFiles(record.OptiPatcherRelease);
        if (reviewed is null || reviewed.Count != 2) return false;
        foreach (var (source, destination) in new[] { ("OptiPatcher.asi", OptiPatcherRelativePath), ("LICENSE", OptiPatcherLicenseRelativePath) })
        {
            var expected = reviewed.SingleOrDefault(file => SameRelative(file.Path, source));
            var actual = record.Files.SingleOrDefault(file => SameRelative(file.Path, destination));
            if (expected is null || actual is null || actual.Size != expected.Size ||
                !string.Equals(actual.Sha256, expected.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    private static async Task ValidateOptiPatcherRequestAsync(GameScan scan, ModOptions options, OptiPatcherPackage? package, CancellationToken token)
    {
        if (!options.OptiPatcherEnabled) return;
        if (options.Provider != ModProvider.OptiScaler || package is null)
            throw new InvalidOperationException("Download and verify the OptiPatcher package before enabling this optional OptiScaler component.");
        await OptiPatcherReleaseService.ValidatePackageAsync(package, token);
        var assessment = OptiPatcherSupport.Assess(scan, package.Release.Version);
        if (!assessment.CanInstall)
            throw new InvalidOperationException("OptiPatcher is not approved for this executable or the game's checks are blocked. Analyse the game again.");
    }

    /// <summary>Off preserves an unrelated user's ASI configuration. Turning our managed addon off disables its loader explicitly.</summary>
    public static string ConfigureOptiPatcherIni(string source, bool enabled, bool disablePreviouslyManaged = false)
    {
        if (!enabled && !disablePreviouslyManaged) return source;
        var headers = source.Replace("\r", "").Split('\n').Select(line => line.Trim())
            .Where(line => line.StartsWith('[') && line.IndexOf(']') > 0 &&
                line[1..line.IndexOf(']')].Trim().Equals("Plugins", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (headers.Length > 1 || headers.Any(line => !line.Equals("[Plugins]", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The OptiScaler plugin configuration has ambiguous sections.");
        _ = GetIniValue(source, "Plugins", "LoadAsiPlugins");
        _ = GetIniValue(source, "Plugins", "Path");
        var text = SetIniValue(source, "Plugins", "LoadAsiPlugins", enabled ? "true" : "false");
        return enabled ? SetIniValue(text, "Plugins", "Path", "auto") : text;
    }

    private static void ValidateForeignOptiPatcherPlugins(string directory)
    {
        var plugins = Child(directory, "OptiScaler/plugins");
        EnsureNoReparse(plugins);
        if (File.Exists(plugins)) throw new IOException("The OptiScaler plugin path is a file, not a directory.");
        if (!Directory.Exists(plugins)) return;
        var count = 0;
        foreach (var entry in Directory.EnumerateFileSystemEntries(plugins))
        {
            if (++count > 4096) throw new IOException("The OptiScaler plugin directory contains too many entries to check safely.");
            EnsureNoReparse(entry);
            if (!Path.GetExtension(entry).Equals(".asi", StringComparison.OrdinalIgnoreCase)) continue;
            if (!SamePath(entry, Child(directory, OptiPatcherRelativePath)) || Directory.Exists(entry))
                throw new IOException("Enabling OptiPatcher would also load an unmanaged ASI plugin. Keep the existing installation unchanged and review: " + Path.GetFileName(entry));
        }
    }

    private static void ValidateOptiPatcherCollisions(string directory, ModOptions options, InstallationRecord? previous)
    {
        if (!options.OptiPatcherEnabled) return;
        ValidateForeignOptiPatcherPlugins(directory);
        foreach (var path in OptiPatcherInstalledPaths)
            if (Exists(Child(directory, path)) && (previous is null || !previous.Files.Any(file => SameRelative(file.Path, path))))
                throw new IOException("An unmanaged OptiPatcher file already exists and will not be overwritten: " + path);
    }

    public static IReadOnlyList<CheckResult> EvaluateOptiPatcherConflicts(string renderingDirectory, InstallationRecord? previous)
    {
        try
        {
            var directory = ValidateGameDirectory(renderingDirectory);
            ValidateOptiPatcherCollisions(directory, new ModOptions { Provider = ModProvider.OptiScaler, OptiPatcherEnabled = true }, previous);
            return [];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        { return [new("opti_patcher_foreign", CheckLevel.Blocked, error.Message)]; }
    }

    private static async Task<List<InstalledFile>> StageOptiPatcherAsync(OptiPatcherPackage package, string stage, CancellationToken token)
    {
        await OptiPatcherReleaseService.ValidatePackageAsync(package, token);
        var files = new List<InstalledFile>();
        foreach (var (sourceName, destinationName) in new[] { ("OptiPatcher.asi", OptiPatcherRelativePath), ("LICENSE", OptiPatcherLicenseRelativePath) })
        {
            var file = package.Files.Single(item => SameRelative(item.Path, sourceName));
            var source = Child(package.Directory, file.Path);
            var target = Child(stage, destinationName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await VerifyFileAsync(source, file.Size, file.Sha256, token);
            await CopyFileAsync(source, target, token);
            await VerifyFileAsync(target, file.Size, file.Sha256, token);
            files.Add(await InventoryFileAsync(stage, destinationName, token));
        }
        return files;
    }

    private static async Task ValidateOptiPatcherActivationAsync(string directory, IEnumerable<InstalledFile> files, CancellationToken token)
    {
        ValidateForeignOptiPatcherPlugins(directory);
        foreach (var path in OptiPatcherInstalledPaths)
        {
            var file = files.Single(item => SameRelative(item.Path, path));
            await VerifyFileAsync(Child(directory, path), file.Size, file.Sha256, token);
        }
        var iniPath = Child(directory, "OptiScaler.ini");
        if (!File.Exists(iniPath) || new FileInfo(iniPath).Length > 1024 * 1024) throw new InvalidDataException("The plugin configuration is missing or oversized.");
        var ini = await File.ReadAllTextAsync(iniPath, token);
        ValidateOptiPatcherIniRouting(ini);
    }

    private static void ValidateOptiPatcherIniRouting(string ini)
    {
        if (!string.Equals(GetIniValue(ini, "Libraries", "OptiDllPath"), "OptiScaler", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(GetIniValue(ini, "Plugins", "Path"), "auto", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(GetIniValue(ini, "Plugins", "LoadAsiPlugins"), "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The verified OptiPatcher loader configuration changed before activation.");
    }

    private static bool SnapshotHasOptiPatcher(Snapshot snapshot) => snapshot.Files.Any(file => SameRelative(file.Path, OptiPatcherRelativePath));

    private static async Task ValidateSnapshotOptiPatcherAsync(string directory, Snapshot snapshot, CancellationToken token)
    {
        if (!SnapshotHasOptiPatcher(snapshot)) return;
        ValidateForeignOptiPatcherPlugins(directory);
        var path = Child(directory, snapshot.RelativeDirectory + "/original/" + RecordName);
        if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("The addon backup has no valid installation record.");
        await using var stream = File.OpenRead(path);
        var record = await System.Text.Json.JsonSerializer.DeserializeAsync<InstallationRecord>(stream, Json, token)
            ?? throw new InvalidDataException("The addon backup record is empty.");
        await ValidateBackupAddonFilesAsync(record, snapshot.Files, Child(directory, snapshot.RelativeDirectory + "/original/OptiScaler.ini"), token);
    }

    private static async Task ValidateBackupAddonFilesAsync(InstallationRecord record, IReadOnlyList<SnapshotFile> files,
        string iniPath, CancellationToken token)
    {
        if (record.Options is null || record.Files is null || record.Files.Count > 4096 ||
            record.Files.Any(file => file is null || string.IsNullOrWhiteSpace(file.Path) || file.Size < 0 || !IsSha256(file.Sha256)) ||
            record.Provider != ModProvider.OptiScaler || !IsValidOptiPatcherRecord(record))
            throw new InvalidDataException("The addon backup is not bound to a reviewed OptiPatcher payload.");
        foreach (var ownPath in OptiPatcherInstalledPaths)
        {
            var declared = record.Files.Single(file => SameRelative(file.Path, ownPath));
            var backup = files.SingleOrDefault(file => SameRelative(file.Path, ownPath));
            if (backup is null || backup.Size != declared.Size || !string.Equals(backup.Sha256, declared.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The addon backup differs from its reviewed installation inventory.");
        }
        if (!File.Exists(iniPath) || new FileInfo(iniPath).Length > 1024 * 1024)
            throw new InvalidDataException("The addon backup configuration is missing or oversized.");
        ValidateOptiPatcherIniRouting(await File.ReadAllTextAsync(iniPath, token));
    }
}
