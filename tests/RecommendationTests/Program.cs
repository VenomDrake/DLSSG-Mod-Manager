using DlssgManager.Core;

int passed = 0;
void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    passed++;
}

var rtx = new GpuInfo("NVIDIA GeForce RTX 3090", "610.12", 8.6, true);
var amd = new GpuInfo("AMD Radeon RX 7900 XT", "32.0.1", null, false);
var arc = new GpuInfo("Intel Arc A770", "", null, false);
var hardware = new HardwareInfo([rtx, amd, arc], true, true, null, []);
var ready = new RecommendationComponents(true, true);
var scan = new GameScan("X:/Game", "X:/Game/Game.exe", [], "dlssg.dll", "310.9.16", ModState.NotInstalled, null,
    [new("game_scan", CheckLevel.Pass), new("render_exe", CheckLevel.Pass), new("exe_x64", CheckLevel.Pass), new("anticheat", CheckLevel.Warning)])
{
    NativeFrameGenerationPath = "dlssg.dll", NativeFrameGenerationVersion = "310.9.16.0",
    TemporalUpscalerPath = "xess.dll", GraphicsApi = "DX12"
};
TechnologyRecommendation Fg(GameScan game, GpuInfo? selected, HardwareInfo? pc = null, RecommendationComponents? components = null) =>
    TechnologyRecommendation.Evaluate(game, pc ?? hardware, selected, components ?? ready, RecommendationGoal.FrameGeneration);
TechnologyRecommendation Sr(GameScan game, GpuInfo selected) =>
    TechnologyRecommendation.Evaluate(game, hardware, selected, ready, RecommendationGoal.Upscaling);
GameScan Add(string code, CheckLevel level) => scan with { Checks = scan.Checks.Append(new(code, level)).ToArray() };

Require(Fg(scan, null) == new TechnologyRecommendation(null, "rec_adapter"), "Do not pick an adapter on mixed-GPU PCs.");
var absent = new GpuInfo("Not a detected adapter", "", null, true);
Require(Fg(scan, absent).Provider is null, "Reject stale adapter selection.");
Require(Fg(scan, rtx).Provider == ModProvider.Sm86, "Select SM86 for suitable DX12 RTX 30 systems.");
Require(Fg(scan with { GraphicsApi = "Vulkan" }, rtx).Provider == ModProvider.Anr, "Prefer ANR to SM86 for Vulkan on RTX 30.");
foreach (bool? hags in new bool?[] { null, false })
    Require(Fg(scan, rtx, hardware with { HagsConfigured = hags }).Provider == ModProvider.Anr, "HAGS is specific to SM86.");
var old = rtx with { DriverVersion = "579.9" };
Require(Fg(scan, old, hardware with { Gpus = [old] }).Provider == ModProvider.Anr, "Respect SM86 driver branch.");
Require(Fg(scan with { NativeFrameGenerationVersion = "3.7.1" }, rtx).Provider == ModProvider.Anr, "SM86 runtime generation matters.");
Require(Fg(Add("runtime_multiple", CheckLevel.Warning), rtx).Provider != ModProvider.Sm86, "Mixed runtime versions cannot establish SM86 recipe.");
Require(Fg(scan, amd).Provider == ModProvider.Anr, "ANR matches Radeon with native FG.");
Require(Fg(scan, arc).Provider == ModProvider.OptiScaler, "Use a reviewed OptiFG path for Intel Arc.");
Require(Fg(scan with { GraphicsApi = "Vulkan" }, arc).ReasonKey == "rec_opti_vulkan", "Vulkan requires a different FG path.");
Require(Fg(scan with { GraphicsApi = "DX11" }, amd).Provider is null, "Do not recommend FG on native DX11.");
var modern = new GpuInfo("NVIDIA GeForce RTX 5070 Ti", "610.00", null, false);
Require(Fg(scan, modern, hardware with { Gpus = [modern] }).ReasonKey == "rec_native", "Direct native FG users to the game.");
Require(Fg(scan with { NativeFrameGenerationPath = null }, modern, hardware with { Gpus = [modern] }).Provider == ModProvider.OptiScaler,
    "An RTX 50 alone does not establish a native game FG integration.");
Require(Fg(scan with { GraphicsApi = "Unknown" }, rtx).ReasonKey == "rec_api", "Ambiguous API needs confirmation.");
Require(Fg(scan with { NativeFrameGenerationPath = null }, amd).Provider == ModProvider.OptiScaler, "Offer temporal-input DX12 OptiFG.");
Require(Fg(scan, amd, components: new(false, true)).Provider == ModProvider.OptiScaler, "Prefer viable components.");
Require(Fg(scan with { TemporalUpscalerPath = null }, amd, components: new(false, true)).NoteKey == "rec_components", "Flag ANR prerequisites.");
Require(Fg(scan, arc, components: new(true, false)).NoteKey == "rec_components", "Flag OptiScaler prerequisites.");
Require(Sr(scan with { GraphicsApi = "DX11" }, amd).Provider == ModProvider.OptiScaler, "DX11 upscaling is distinct from FG.");
Require(Sr(scan with { GraphicsApi = "Unknown" }, amd) is { Provider: ModProvider.OptiScaler, ApiUnconfirmed: true },
    "A dynamic API with verified temporal input allows tentative upscaling advice.");
Require(Sr(scan with { TemporalUpscalerPath = null }, rtx).ReasonKey == "opti_input_unverified", "Do not guess about embedded temporal inputs.");
Require(Fg(scan with { RenderingExe = null }, rtx).Provider is null, "Wait for rendering EXE selection.");
Require(Fg(scan, rtx, hardware with { WindowsSupported = false }).ReasonKey == "rec_windows", "Windows prerequisite is shared.");
Require(Fg(scan, null, hardware with { Gpus = [] }).ReasonKey == "rec_no_gpu", "Missing hardware does not prove incompatibility.");
Require(Fg(scan with { Checks = [] }, amd).ReasonKey == "support_reason_scan", "No advice from incomplete evidence.");
Require(Fg(Add("anticheat", CheckLevel.Blocked), rtx).ReasonKey == "support_reason_anticheat", "Anti-cheat blocks before suggesting any provider.");
Require(Fg(scan with { RenderingExe = Path.Combine("X:/Game", "ffxiv_dx11.exe") }, amd).Provider is null, "Known online-only title has no mod suggestion.");
foreach (string code in new[] { "game_closed", "proxy_conflict", "mod_record", "disk_space", "unexpected_safety_block" })
{
    Require(Fg(Add(code, CheckLevel.Blocked), rtx).Provider is null, $"Preserve {code}.");
    Require(Sr(Add(code, CheckLevel.Blocked), rtx).Provider is null, $"Preserve {code} for upscaling.");
}
Require(Fg(Add("game_closed", CheckLevel.Blocked), rtx).ReasonKey == "block_close",
    "Show the remedy rather than a positive check label for a running game.");
foreach (string code in new[] { "package_ready", "game_dlssg", "runtime_generation", "opti_input_unverified" })
    Require(Sr(Add(code, CheckLevel.Blocked), amd).Provider == ModProvider.OptiScaler, $"Current-provider {code} is not cross-provider evidence.");

// Scan the same inert PE fixtures through all providers, without executing any of them.
var root = Directory.CreateTempSubdirectory("dlssg-advisor-");
try
{
    var fixture = Path.Combine(AppContext.BaseDirectory, "nvngx_dlssg.dll");
    File.Copy(fixture, Path.Combine(root.FullName, "Render.exe"));
    var native = Path.Combine(root.FullName, "nvngx_dlssg.dll");
    var temporal = Path.Combine(root.FullName, "libxess.dll");
    File.Copy(fixture, native);
    File.Copy(fixture, temporal);
    foreach (var provider in Enum.GetValues<ModProvider>())
    {
        var scanned = await new GameScanner().ScanAsync(root.FullName, provider: provider);
        Require(scanned.TemporalUpscalerPath == temporal && scanned.NativeFrameGenerationPath == native
            && scanned.NativeFrameGenerationVersion == "310.9.16.0", $"Scanner evidence does not depend on selected {provider}.");
        Require(scanned.RuntimePath == (provider == ModProvider.OptiScaler ? temporal : native), "Keep existing package-specific RuntimePath semantics.");
    }
    File.WriteAllText(temporal, "not a temporal x64 PE");
    var invalid = await new GameScanner().ScanAsync(root.FullName);
    Require(invalid.TemporalUpscalerPath is null, "Ignore a renamed non-PE upscaler.");
}
finally { root.Delete(true); }
Console.WriteLine($"{passed} recommendation checks passed.");
