using System.Globalization;
using System.Text.Json;
using DlssgManager.Core;

var checks = 0;
var normal = new ModOptions { Provider = ModProvider.OptiScaler, Engine = "OptiScaler", Proxy = "dxgi.dll" };
const string ini = """
; untouched user comment
[FSR]
Fsr4Update=true
Fsr4ForceEnableInt8=3
Fsr4Preset=5
CustomFsrKey=keep me
[XeSS]
BuildPipelines=false
CreateHeaps=true
NetworkModel=4
[CAS]
Enabled=true
MotionSharpness=0.4
[Sharpness]
OverrideSharpness=true
Sharpness=0.9
[OptiFG]
HUDFix=true
DisableHUDFix=true
HUDLimit=2
[UserPlugin]
PrivateSetting=original
""";
var configured = InstallService.ConfigureOptiScalerAdvancedIni(ini, normal);
Require(configured.Contains("Fsr4ForceEnableInt8=auto"), "Auto does not force any model");
Require(configured.Contains("Fsr4Preset=auto") && configured.Contains("BuildPipelines=auto") && configured.Contains("CreateHeaps=auto"), "upstream defaults remain automatic");
Require(configured.Contains("OverrideSharpness=auto") && configured.Contains("Sharpness=auto") && configured.Contains("HUDFix=auto"), "defaults do not enable new sharpening or HUD correction");
foreach (var value in new[] { "; untouched user comment", "CustomFsrKey=keep me", "NetworkModel=4", "MotionSharpness=0.4", "HUDLimit=2", "PrivateSetting=original" })
    Require(configured.Contains(value), "unexposed settings preserved: " + value);
Require(InstallService.ConfigureOptiScalerAdvancedIni(configured, normal) == configured, "repeated configuration is idempotent");
Require(InstallService.ConfigureOptiScalerIni(ini, normal with { OptiSharpness = "0.7" }).Contains("Sharpness=0.7"), "normal OptiScaler configuration applies the advanced controls");
Throws<ArgumentException>(() => InstallService.ConfigureOptiScalerIni(ini, normal with { OptiFsr4Model = "4" }), "normal configuration validates advanced values before use");
var roundTrip = JsonSerializer.Deserialize<ModOptions>(JsonSerializer.Serialize(normal))!;
Require(roundTrip == normal, "new record values persist through JSON");
var oldRecord = JsonSerializer.Deserialize<ModOptions>("{\"Provider\":2,\"Engine\":\"OptiScaler\"}")!;
Require(oldRecord.OptiFsr4Model == "auto" && oldRecord.OptiSharpness == "auto" && oldRecord.OptiHudFix == "auto", "old records gain safe automatic defaults");

foreach (var token in new[] { "auto", "true", "false" })
{
    var result = InstallService.ConfigureOptiScalerAdvancedIni("", normal with
    { OptiFsr4Upgrade = token, OptiXeSSBuildPipelines = token, OptiXeSSCreateHeaps = token, OptiCas = token });
    Require(result.Contains("Fsr4Update=" + token) && result.Contains("CreateHeaps=" + token), "tri-state INI token " + token);
}
foreach (var model in new[] { "auto", "1", "2", "3" })
    Require(InstallService.ConfigureOptiScalerAdvancedIni("", normal with { OptiFsr4Model = model }).Contains("Fsr4ForceEnableInt8=" + model), "model round-trip " + model);
foreach (var preset in new[] { "auto", "0", "1", "2", "3", "4", "5" })
    Require(InstallService.ConfigureOptiScalerAdvancedIni("", normal with { OptiFsr4Preset = preset }).Contains("Fsr4Preset=" + preset), "internal preset round-trip " + preset);
foreach (var sharpness in new[] { "0", "0.01", "0.3", "1", "1.3", "1.300" })
{
    var result = InstallService.ConfigureOptiScalerAdvancedIni("", normal with { OptiSharpness = sharpness });
    Require(result.Contains("OverrideSharpness=true"), "numeric sharpness enables its paired override " + sharpness);
}
var culture = CultureInfo.CurrentCulture;
try
{
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("it-IT");
    Require(InstallService.ConfigureOptiScalerAdvancedIni("", normal with { OptiSharpness = "0.300" }).Contains("Sharpness=0.3"), "INI decimal is invariant under Italian culture");
}
finally { CultureInfo.CurrentCulture = culture; }
foreach (var sharpness in new string?[] { null, "", "0,3", "1.31", "2", "-0.1", "NaN", "Infinity", "1e0", "+1", " 0.3", "0.3 ", "0.3\nInjected=true", "00.3", "0.1234" })
    Throws<ArgumentException>(() => InstallService.ConfigureOptiScalerAdvancedIni(ini, normal with { OptiSharpness = sharpness! }), "reject malformed sharpness " + sharpness);
foreach (var bad in new ModOptions[]
{
    normal with { OptiFsr4Upgrade = "TRUE" }, normal with { OptiFsr4Model = "0" }, normal with { OptiFsr4Model = "4" },
    normal with { OptiFsr4Preset = "6" }, normal with { OptiXeSSBuildPipelines = "yes" }, normal with { OptiXeSSCreateHeaps = "yes" },
    normal with { OptiCas = null! }, normal with { OptiHudFix = "false\nOtherKey=true" },
    normal with { OptiFsr4Upgrade = "false", OptiFsr4Model = "2" },
    normal with { OptiFsr4Upgrade = "false", OptiFsr4Preset = "0" },
    normal with { OptiHudFix = "true" },
    normal with { OptiHudFix = "true", OptiFgInput = "nukems", OptiFgOutput = "nukems" }
})
{
    Throws<ArgumentException>(() => InstallService.ConfigureOptiScalerAdvancedIni(ini, bad), "invalid option set rejected");
    Require(OptiScalerAdvancedSupport.EvaluateOptions(null, bad, null).Any(check => check.Level == CheckLevel.Blocked), "invalid options surface a blocking UI check");
}
foreach (var section in new[] { "FSR", "XeSS", "CAS", "Sharpness", "OptiFG" })
{
    Throws<InvalidDataException>(() => InstallService.ConfigureOptiScalerAdvancedIni("[" + section + "]\n[" + section.ToLowerInvariant() + "]\n", normal), "duplicate sections rejected " + section);
    Throws<InvalidDataException>(() => InstallService.ConfigureOptiScalerAdvancedIni("[" + section + "] ; ambiguous header\n", normal), "ambiguous header rejected " + section);
}
foreach (var pair in new[] { ("FSR", "Fsr4Update"), ("FSR", "Fsr4ForceEnableInt8"), ("FSR", "Fsr4Preset"), ("XeSS", "BuildPipelines"), ("XeSS", "CreateHeaps"), ("CAS", "Enabled"), ("Sharpness", "Sharpness"), ("Sharpness", "OverrideSharpness"), ("OptiFG", "HUDFix"), ("OptiFG", "DisableHUDFix") })
    Throws<InvalidDataException>(() => InstallService.ConfigureOptiScalerAdvancedIni("[" + pair.Item1 + "]\n" + pair.Item2 + "=false\n" + pair.Item2.ToLowerInvariant() + "=true\n", normal), "duplicate owned key rejected " + pair);

var fsr = normal with { OptiDx12Upscaler = "fsr31", OptiFsr4Upgrade = "true" };
var dx12 = Scan("DX12");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("NVIDIA GeForce RTX 3090"), normal, dx12).Count == 0, "default advanced options leave NVIDIA path available");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 580"), normal, dx12).Count == 0, "default advanced options leave older AMD fallback available");
foreach (var name in new[] { "AMD Radeon RX 9070 XT", "AMD Radeon RX 7900 XTX", "AMD Radeon RX 6800 XT", "AMD Radeon PRO W6800", "AMD Radeon 780M" })
{
    var result = OptiScalerAdvancedSupport.EvaluateOptions(Hardware(name), fsr, dx12);
    Require(result.All(check => check.Level != CheckLevel.Blocked), "reviewed AMD family may request FSR4 with runtime review " + name);
    Require(result.Any(check => check.Code == "opti_adv_fsr4_driver" && check.Level == CheckLevel.Warning), "Windows driver string is never mistaken for a passed Adrenalin prerequisite " + name);
}
foreach (var name in new[] { "NVIDIA GeForce RTX 3090", "Intel Arc A770", "AMD Radeon RX 580", "AMD Radeon RX 640", "AMD Radeon RX 5500 XT", "AMD Radeon Graphics", "AMD Radeon RX 7400" })
    Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware(name), fsr, dx12).Any(check => check.Code == "opti_adv_fsr4_gpu" && check.Level == CheckLevel.Blocked), "unsupported/uncertain FSR4 architecture blocked " + name);
Require(OptiScalerAdvancedSupport.AvailableFsr4Models(Hardware("AMD Radeon RX 7900 XTX")).SequenceEqual(new[] { "auto", "1" }), "RDNA3 only reviewed manual INT8 model");
Require(OptiScalerAdvancedSupport.AvailableFsr4Models(Hardware("AMD Radeon RX 9070 XT")).SequenceEqual(new[] { "auto", "1" }), "RDNA4 auto preserves native FP8 selection");
Require(OptiScalerAdvancedSupport.AvailableFsr4Models(Hardware("AMD Radeon RX 6800 XT")).SequenceEqual(new[] { "auto", "2" }), "RDNA2 manual model");
Require(OptiScalerAdvancedSupport.AvailableFsr4Models(Hardware("AMD Radeon 780M")).SequenceEqual(new[] { "auto", "3" }), "known APU manual Lite model");
Require(OptiScalerAdvancedSupport.AvailableFsr4Models(Hardware("AMD Radeon RX 7900 XTX", "Intel UHD Graphics 770")).SequenceEqual(new[] { "auto" }), "ambiguous active-adapter systems cannot force a support-bypassing model");
Require(OptiScalerAdvancedSupport.AvailableFsr4Models(null).SequenceEqual(new[] { "auto" }), "unknown hardware offers automatic model only");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 6800 XT"), fsr with { OptiFsr4Model = "1" }, dx12).Any(check => check.Code == "opti_adv_fsr4_model" && check.Level == CheckLevel.Blocked), "model-family mismatch blocked");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 6800 XT"), fsr with { OptiFsr4Model = "2" }, dx12).All(check => check.Level != CheckLevel.Blocked), "matching model remains a runtime warning");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 6800 XT"), fsr with { OptiDx11Upscaler = "fsr31" }, Scan("DX11")).Any(check => check.Code == "opti_adv_fsr4_api" && check.Level == CheckLevel.Blocked), "native DX11 FSR3 cannot provide the FSR4 path");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 6800 XT"), fsr, Scan("DX11")).Any(check => check.Code == "opti_adv_fsr4_api" && check.Level == CheckLevel.Blocked), "DX11 automatic backend cannot be assumed to provide FSR4 interop");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 6800 XT"), fsr with { OptiDx11Upscaler = "fsr31_12" }, Scan("DX11")).All(check => check.Level != CheckLevel.Blocked), "reviewed DX11-to-DX12 interop may request FSR4");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 6800 XT"), fsr with { OptiDx12Upscaler = "dlss" }, dx12).Any(check => check.Code == "opti_adv_fsr4_backend" && check.Level == CheckLevel.Blocked), "explicit FSR4 on known unrelated backend blocked");
Require(OptiScalerAdvancedSupport.EvaluateOptions(Hardware("AMD Radeon RX 6800 XT"), fsr, Scan("Unknown")).Any(check => check.Code == "opti_adv_fsr4_api" && check.Level == CheckLevel.Warning), "unknown API remains visibly unverified");

var hud = normal with { OptiFgInput = "upscaler", OptiFgOutput = "fsrfg", OptiHudFix = "true" };
Require(InstallService.ConfigureOptiScalerAdvancedIni(ini, hud).Contains("DisableHUDFix=false"), "explicit HUD fix clears its paired disable flag");
Require(OptiScalerAdvancedSupport.EvaluateOptions(null, hud, dx12).Single(check => check.Code == "opti_adv_hudfix").Level == CheckLevel.Warning, "HUD correction retains game-stability warning");
Require(OptiScalerAdvancedSupport.EvaluateOptions(null, hud, Scan("Vulkan")).Any(check => check.Code == "opti_adv_hudfix" && check.Level == CheckLevel.Blocked), "stable OptiFG HUD correction not advertised on Vulkan");
var sharp = normal with { OptiDx12Upscaler = "xess", OptiSharpness = "0.3" };
Require(OptiScalerAdvancedSupport.EvaluateOptions(null, sharp, dx12).Any(check => check.Code == "opti_adv_sharpness" && check.Level == CheckLevel.Info), "XeSS automatic CAS path may apply numeric sharpness");
Require(OptiScalerAdvancedSupport.EvaluateOptions(null, sharp with { OptiCas = "false" }, dx12).Any(check => check.Code == "opti_adv_sharpness" && check.Level == CheckLevel.Warning), "XeSS sharpness warns when CAS is explicitly disabled");
Require(OptiScalerAdvancedSupport.EvaluateOptions(null, sharp with { OptiCas = "true" }, dx12).Any(check => check.Code == "opti_adv_cas" && check.Level == CheckLevel.Warning), "CAS caveats retained");
Require(OptiScalerAdvancedSupport.EvaluateOptions(null, normal with { Provider = ModProvider.Sm86, OptiFsr4Model = "INVALID" }, dx12).Count == 0, "SM86 does not receive OptiScaler advanced checks");
Console.WriteLine($"PASS advanced OptiScaler: {checks} checks covering INI preservation, validation, migration, architecture/API checks and safe automatic defaults.");

void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); checks++; }
void Throws<T>(Action action, string message) where T : Exception
{
    try { action(); } catch (T) { checks++; return; }
    throw new InvalidOperationException(message);
}
static HardwareInfo Hardware(params string[] names) => new(names.Select(name => new GpuInfo(name, "32.0.23000.1000", null, true)).ToArray(), true, true, null, []);
static GameScan Scan(string api) => new("E:\\SyntheticGame", "E:\\SyntheticGame\\Game.exe", [], null, null, ModState.NotInstalled, null, []) { Provider = ModProvider.OptiScaler, GraphicsApi = api };
