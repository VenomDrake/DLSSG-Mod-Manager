using DlssgManager.Core;

// Text-only synthetic logs: no game, plugin, graphics driver or upstream binary is executed.
var root = Path.Combine(Path.GetTempPath(), "DLSSG-OptiPatcherLogs-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var path = Path.Combine(root, "OptiScaler.log");
var checks = 0;
const string Header = "[12:00:00.123456] [W] OptiScaler v0.9.5-final (90d9568) loaded\n";
const string OwnLoaded = "[12:00:01.123456] [I] Loaded: C:\\Game\\OptiScaler\\plugins\\OptiPatcher.asi\n";
const string OtherLoaded = "[12:00:02.123456] [I] Loaded: C:\\Game\\OptiScaler\\plugins\\Other.asi\n";
const string Success = "[12:00:03.123456] [I] Game patching is successful\n";
void Require(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    checks++;
    Console.WriteLine("PASS " + name);
}
LogVerification Parse(string text)
{
    File.WriteAllText(path, text);
    var result = OptiScalerLogReader.ReadLatest(root);
    Require(!result.FrameGenerationCreated && !result.Evaluated && result.GeneratedEvaluations is null,
        "patch/load diagnostics never certify generated frames");
    return result;
}
try
{
    Require(OptiScalerLogReader.ReadLatest(root) is { OptiPatcherLoaded: false, OptiPatcherPatched: false }, "missing log has no plugin evidence");
    Require(Parse(OwnLoaded + Success) is { ModLoaded: false, OptiPatcherLoaded: false, OptiPatcherPatched: false }, "plugin messages without the OptiScaler session header are not evidence");
    Require(Parse(Header + OwnLoaded) is { ModLoaded: true, OptiPatcherLoaded: true, OptiPatcherPatched: false, PartialLog: false }, "a complete load message proves loading only");
    Require(Parse(Header + OwnLoaded + Success) is { OptiPatcherLoaded: true, OptiPatcherPatched: true, PartialLog: false }, "exact reviewed load and following success confirm runtime patching only");
    Require(Parse(Header + OtherLoaded + Success) is { OptiPatcherLoaded: false, OptiPatcherPatched: false }, "another ASI's generic success does not confirm OptiPatcher");
    Require(Parse(Header + OwnLoaded + OtherLoaded + Success) is { OptiPatcherLoaded: true, OptiPatcherPatched: false }, "interleaved ASI loading invalidates attribution");
    Require(Parse(Header + OwnLoaded + OtherLoaded.Replace("[I]", "[D]") + Success).OptiPatcherPatched == false, "non-info foreign ASI load also breaks attribution");
    Require(Parse(Header + OwnLoaded + OtherLoaded.Replace("Loaded: ", "Loaded late: ") + Success).OptiPatcherPatched == false,
        "late-loaded foreign ASI success cannot be attributed to OptiPatcher");
    Require(Parse(Header + OwnLoaded.Replace("OptiPatcher.asi", "NotOptiPatcher.asi") + Success).OptiPatcherLoaded == false, "basename substring cannot masquerade as the managed plugin");
    Require(Parse(Header + OwnLoaded.Replace("OptiPatcher.asi", "OptiPatcher.asi.disabled") + Success).OptiPatcherLoaded == false, "disabled filename is not a loaded plugin");
    Require(Parse(Header + OwnLoaded.Replace("plugins\\OptiPatcher.asi", "OptiPatcher.asi\\Other.asi") + Success).OptiPatcherLoaded == false, "a folder named after the plugin is not the plugin basename");
    Require(Parse(Header + OwnLoaded.Replace("OptiPatcher.asi", "OPTIPATCHER.ASI") + Success).OptiPatcherPatched, "Windows plugin basename matching is case-insensitive");
    Require(Parse(Header + OwnLoaded.Replace('\\', '/') + Success).OptiPatcherPatched, "normalized slash-separated source path is accepted");
    Require(!Parse(Header + OwnLoaded.Replace("[I]", "[D]") + Success).OptiPatcherLoaded, "a debug line containing the load text is not the reviewed info message");
    Require(!Parse(Header + OwnLoaded + Success.Replace("[I]", "[D]")).OptiPatcherPatched, "debug success text is not a runtime confirmation");
    Require(!Parse(Header + OwnLoaded + Success.Replace("Game patching", "Example: Game patching")).OptiPatcherPatched, "success message must match the source message exactly");
    foreach (var level in new[] { "E", "C", "F" })
    {
        var result = Parse(Header + OwnLoaded + Success + $"[12:00:04.123456] [{level}] Current session failure\n");
        Require(result.OptiPatcherLoaded && !result.OptiPatcherPatched && result.Errors.Count == 1, level + " error invalidates a prior patch confirmation");
    }
    Require(!Parse(Header + "[12:00:00.223456] [E] Initial failure\n" + OwnLoaded + Success).OptiPatcherPatched,
        "session errors cannot be cleared by a later plugin success");
    Require(Parse(Header + OwnLoaded + Success + "[12:00:04.123456] [W] Informational warning\n").OptiPatcherPatched,
        "warnings remain visible context without inventing a patch failure");
    Require(Parse(Header + OwnLoaded + Success + Header) is { OptiPatcherLoaded: false, OptiPatcherPatched: false }, "new final session resets old plugin evidence");
    Require(Parse(Header + OwnLoaded + Success + "[12:00:04.123456] [E] Failure\n" + Header + OwnLoaded + Success).OptiPatcherPatched,
        "a new complete session can recover from earlier session errors");
    Require(Parse(Header + OwnLoaded + Success.TrimEnd('\n')) is { OptiPatcherLoaded: true, OptiPatcherPatched: false, PartialLog: true }, "unfinished success line is never accepted");
    Require(Parse(Header + OwnLoaded + Success + "[12:00:04.123456] [E] Pending") is { OptiPatcherPatched: false, PartialLog: true }, "unfinished trailing error cannot hide behind an earlier success");
    Require(Parse(Header + OwnLoaded + Success + new string('x', 128 * 1024 + 1) + "\n") is
        { ModLoaded: false, OptiPatcherLoaded: false, OptiPatcherPatched: false, PartialLog: true }, "oversized line discards uncertain session and plugin context");
    Require(Parse(new string('x', 128 * 1024 + 1) + "\n" + Header + OwnLoaded + Success).OptiPatcherPatched,
        "a later complete header restores fully bounded current-session evidence");
    Require(Parse(Header + string.Concat(Enumerable.Repeat("ignored bounded line\n", 450000)) + OwnLoaded + Success) is
        { OptiPatcherPatched: false, PartialLog: true }, "tail without its omitted session header cannot certify patch success");
    Require(Parse("12:00:00.123456\tW\tOptiScaler v0.9.5-final loaded\n" +
        "12:00:01.123456\tI\tLoaded: C:\\Game\\OptiScaler\\plugins\\OptiPatcher.asi\n" +
        "12:00:03.123456\tI\tGame patching is successful\n").OptiPatcherPatched, "tab-delimited upstream log format is supported");
    Require(OptiScalerLogReader.ReadLatest(root, Path.Combine(Path.GetDirectoryName(root)!, "Other.exe")) is
        { OptiPatcherLoaded: false, OptiPatcherPatched: false }, "cross-game executable lookup cannot reuse another game's log");
    Console.WriteLine($"All {checks} OptiPatcher log checks passed.");
}
finally
{
    var resolved = Path.GetFullPath(root);
    if (resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()) + "DLSSG-OptiPatcherLogs-", StringComparison.OrdinalIgnoreCase)) Directory.Delete(resolved, true);
}
