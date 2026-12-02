using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DlssgManager.Core;

var service = new InstallService();
var scratch = Path.Combine(AppContext.BaseDirectory, "test-artifacts", "history-" + Guid.NewGuid().ToString("N"));
var options = new ModOptions();
var location = Path.Combine(scratch, "HistoryGame");
Directory.CreateDirectory(location);
var exe = Path.Combine(location, "HistoryGameFixture.exe");
File.Copy(Environment.ProcessPath!, exe);
File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "nvngx_dlssg.dll"), Path.Combine(location, "nvngx_dlssg.dll"));
var scanner = new GameScanner();
var checks = 0;
void Require(bool condition, string description)
{
    if (!condition) throw new Exception("FAIL " + description);
    checks++;
}
async Task<T> Expect<T>(Func<Task> action) where T : Exception
{
    try { await action(); } catch (T error) { checks++; return error; }
    throw new Exception("Expected " + typeof(T).Name);
}
string At(string name) => Path.Combine(location, name);
var pkg1 = MakePackage("0.4.1", 1);
var pkg2 = MakePackage("0.4.2", 2);
async Task Install(ReleasePackage package, int multiplier) => await service.InstallAsync(
    await scanner.ScanAsync(location, package, exe), package, options with { Multiplier = multiplier });
Require((await service.ListBackupHistoryAsync(location)).Count == 0, "fresh history is empty");
await Install(pkg1, 2);
var first = (await service.ListBackupHistoryAsync(location)).Single();
Require(first.Provider is null && first.Operation == "install", "original state has no managed provider");
var manifest = At(first.Id + "/snapshot.json");
var oldManifest = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
oldManifest.Remove("CreatedAt");
File.WriteAllText(manifest, oldManifest.ToJsonString());
var oldTime = new DateTime(2024, 3, 5, 6, 0, 0, DateTimeKind.Utc);
File.SetLastWriteTimeUtc(manifest, oldTime);
var oldRecord = JsonNode.Parse(File.ReadAllText(At(InstallService.RecordName)))!.AsObject();
oldRecord.Remove("Operation"); oldRecord.Remove("HistoryBackupDirectory");
File.WriteAllText(At(InstallService.RecordName), oldRecord.ToJsonString());
Require((await service.ListBackupHistoryAsync(location)).Single().CreatedAt.UtcDateTime == oldTime, "legacy manifest date");
await Install(pkg2, 2);
await Install(pkg2, 3);
await service.DisableAsync(location);
var history = await service.ListBackupHistoryAsync(location);
Require(history.Select(h => h.Operation).SequenceEqual(["disable","settings","update","install"]), "reachable history includes deactivate");
var last = await service.PreviewRestoreAsync(location, history[0].Id);
Require(last.Changes.Any(c => c.Path == "version.dll" && c.Kind == MaintenanceChangeKind.Add) &&
    last.Changes.Any(c => c.Path == "version.dll.disabled" && c.Kind == MaintenanceChangeKind.Remove), "disabled snapshot restores selected loader");
await service.RestoreBackupAsync(location, last);
Require((await service.ReadRecordAsync(location)) is { State:"Installed", Options.Multiplier:3 }, "restored most recent state");
await Expect<InvalidOperationException>(() => service.PreviewRestoreAsync(location, history[0].Id));

var note = At("dlssg_sm86/user/custom/notes.txt");
Directory.CreateDirectory(Path.GetDirectoryName(note)!);
File.WriteAllText(note, "my notes");
var old = history.Single(h => h.Operation == "update");
var preview = await service.PreviewRestoreAsync(location, old.Id);
Require(preview.Changes.All(c => !c.Path.Contains("notes.txt")), "user additions absent from change list");
Require(preview.Changes.Any(c => c.Path == "version.dll" && c.Kind == MaintenanceChangeKind.Replace), "selected version replacement");
File.AppendAllText(note, "!");
await Expect<IOException>(() => service.RestoreBackupAsync(location, preview));
Require((await service.ReadRecordAsync(location))?.Version == "0.4.2", "stale preview leaves current files");
preview = await service.PreviewRestoreAsync(location, old.Id);
using (var cancel = new CancellationTokenSource())
{
    await Expect<OperationCanceledException>(() => service.RestoreBackupAsync(location, preview,
        new ProgressNow(p => { if (p.Stage == "restore_backup") cancel.Cancel(); }), cancel.Token));
}
Require((await service.ReadRecordAsync(location))?.Options.Multiplier == 3, "cancel leaves whole chain untouched");
var originalProxy = File.ReadAllBytes(At("version.dll"));
File.WriteAllText(At("version.dll"), "edited by another tool");
await Expect<IOException>(() => service.PreviewRestoreAsync(location, old.Id));
Require(File.ReadAllText(At("version.dll")) == "edited by another tool", "modified owned file protected");
File.WriteAllBytes(At("version.dll"), originalProxy);
var middle = At(old.Id + "/original/version.dll");
var archivedProxy = File.ReadAllBytes(middle);
File.WriteAllText(middle, "bad archive");
await Expect<IOException>(() => service.RestoreBackupAsync(location, preview));
Require((await service.ReadRecordAsync(location))?.Options.Multiplier == 3, "corrupt older payload cannot partly restore newer points");
File.WriteAllBytes(middle, archivedProxy);
if (OperatingSystem.IsWindows())
{
    FileStream? blocked = null;
    try
    {
        await Expect<IOException>(() => service.RestoreBackupAsync(location, preview, new ProgressNow(p =>
        {
            if (p.Stage == "install_commit")
                blocked = File.Open(At("version.dll"), FileMode.Open, FileAccess.Read, FileShare.Read);
        })));
        Require((await service.ReadRecordAsync(location)) is { Version:"0.4.2", Options.Multiplier:3 } &&
            File.Exists(At("dlssg_sm86.ini")) && !File.Exists(At(".dlssg-manager.transaction.json")), "locked game loader undoes earlier displacements");
    }
    finally { blocked?.Dispose(); }
    try
    {
        await Expect<IOException>(() => service.RestoreBackupAsync(location, preview, new ProgressNow(p =>
        {
            if (p.Stage == "install_commit")
            {
                var stage = Directory.GetDirectories(location, ".dlssg-manager-stage-*").Single();
                blocked = File.Open(Path.Combine(stage, "original/version.dll"), FileMode.Open, FileAccess.Read, FileShare.None);
            }
        })));
        Require((await service.ReadRecordAsync(location)) is { Version:"0.4.2", Options.Multiplier:3 } &&
            File.ReadAllBytes(At("version.dll")).SequenceEqual(originalProxy) && !File.Exists(At(".dlssg-manager.transaction.json")),
            "mid-copy failure restores exact previous installation and clears journal");
    }
    finally { blocked?.Dispose(); }
}
await service.RestoreBackupAsync(location, preview);
Require((await service.ReadRecordAsync(location)) is { Version:"0.4.1", Options.Multiplier:2 } && File.ReadAllText(note) == "my notes!",
    "one selected restore recovers older version and user additions");
Require((await service.ListBackupHistoryAsync(location)).Single().Id == first.Id, "branch now reflects restored record");

var kernel = "dlssg_sm86/kernels/fg_kernels.dll";
File.Delete(At(kernel));
var scan = await scanner.ScanAsync(location, pkg1, exe);
var repair = await service.PreviewRepairAsync(scan, pkg1);
Require(repair.CanRepair, "fixture eligible for repair: " + repair.BlockReason);
await service.RepairAsync(scan, pkg1, null, repair);
var repaired = (await service.ListBackupHistoryAsync(location)).First();
Require(repaired.Operation == "repair" && File.Exists(At(kernel)), "repair snapshot reachable");
var undoRepair = await service.PreviewRestoreAsync(location, repaired.Id);
Require(undoRepair.Changes.Any(c => c.Path == kernel && c.Kind == MaintenanceChangeKind.Remove), "pre-repair missing file preview");
await service.RestoreBackupAsync(location, undoRepair);
Require(!File.Exists(At(kernel)) && File.ReadAllText(note) == "my notes!", "before-repair state keeps unrelated user file");
await service.RestoreBackupAsync(location, await service.PreviewRestoreAsync(location, first.Id));
Require(await service.ReadRecordAsync(location) is null && (await service.ListBackupHistoryAsync(location)).Count == 0, "original unmanaged state");
Require(File.ReadAllText(note) == "my notes!" && File.Exists(exe) && !File.Exists(At("version.dll")), "fresh installation undo keeps unrelated files in place");
Console.WriteLine($"PASS backup history: {checks} checks");

ReleasePackage MakePackage(string version, int id)
{
    var dir = Path.Combine(scratch, "package-" + version);
    var paths = new[] { "version.dll", "dlssg_sm86.ini", "dlssg_sm86/backend/sm86_backend.dll", "dlssg_sm86/kernels/fg_kernels.dll", "dlssg_sm86/runtime/nvngx_dlssg.dll" };
    var files = new List<PackageFile>();
    foreach (var name in paths)
    {
        var path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name.EndsWith(".ini") ? "[General]\nEnabled=1\n[FrameGeneration]\nEngine=DLSS\nMaxGeneratedFrames=3\n[Runtime]\nMode=Bundled\n" : version + name);
        var bytes = File.ReadAllBytes(path);
        files.Add(new(name, bytes.LongLength, Convert.ToHexString(SHA256.HashData(bytes))));
    }
    return new(new(version, id, id, "fixture.zip", "https://github.com/sdli1995/dlssg_for_sm86/releases/download/" + version + "/fixture.zip",
        100, new string('a',64), DateTimeOffset.UtcNow, "https://github.com/sdli1995/dlssg_for_sm86/releases/tag/" + version),
        dir, files, true, [new("package_hash", CheckLevel.Pass)]);
}
internal sealed class ProgressNow(Action<OperationProgress> callback) : IProgress<OperationProgress>
{
    public void Report(OperationProgress progress) => callback(progress);
}
