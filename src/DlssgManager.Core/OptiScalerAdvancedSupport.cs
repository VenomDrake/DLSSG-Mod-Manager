using System.Globalization;
using System.Text.RegularExpressions;

namespace DlssgManager.Core;

/// <summary>Conservative checks for the exact advanced controls in reviewed OptiScaler v0.9.5.</summary>
public static partial class OptiScalerAdvancedSupport
{
    private enum AmdFamily { Unknown, Rdna2, Rdna3, Rdna4, Apu }

    public static bool TrySharpness(string? value, out decimal? sharpness)
    {
        sharpness = null;
        if (value == "auto") return true;
        if (value is null || value.Length is < 1 or > 6 || !SharpnessFormat().IsMatch(value) ||
            !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ||
            number is < 0 or > 1.3m) return false;
        sharpness = number;
        return true;
    }

    /// <summary>Explicit models bypass an upstream support check, so do not offer them on ambiguous/unsupported adapters.</summary>
    public static IReadOnlyList<string> AvailableFsr4Models(HardwareInfo? hardware)
    {
        var models = new List<string> { "auto" };
        if (hardware is null) return models;
        var adapters = hardware.Gpus.Where(gpu => OptiScalerSupport.IsCandidateGpu(gpu.Name)).ToArray();
        if (adapters.Length == 0) return models;
        var families = adapters.Select(gpu => Classify(gpu.Name)).ToArray();
        if (families.All(family => family is AmdFamily.Rdna3 or AmdFamily.Rdna4)) models.Add("1");
        if (families.All(family => family == AmdFamily.Rdna2)) models.Add("2");
        if (families.All(family => family == AmdFamily.Apu)) models.Add("3");
        return models;
    }

    public static IReadOnlyList<CheckResult> EvaluateOptions(HardwareInfo? hardware, ModOptions options, GameScan? scan)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Provider != ModProvider.OptiScaler) return [];
        var checks = new List<CheckResult>();
        try { InstallService.ValidateOptiScalerAdvancedOptions(options); }
        catch (ArgumentException) { return [new("opti_adv_invalid", CheckLevel.Blocked)]; }

        var api = scan?.GraphicsApi ?? "Unknown";
        var activeUpscaler = api switch
        {
            "DX11" => options.OptiDx11Upscaler,
            "DX12" => options.OptiDx12Upscaler,
            "Vulkan" => options.OptiVulkanUpscaler,
            _ => "unknown"
        };
        var explicitFsr4 = options.OptiFsr4Upgrade == "true" || options.OptiFsr4Model != "auto" || options.OptiFsr4Preset != "auto";
        if (explicitFsr4)
        {
            var nativeDx11 = api == "DX11" && activeUpscaler != "fsr31_12";
            checks.Add(new("opti_adv_fsr4_api", nativeDx11 ? CheckLevel.Blocked : api == "Unknown" ? CheckLevel.Warning : CheckLevel.Pass, api));
            var backend = activeUpscaler is "fsr31" or "fsr31_12";
            var unknown = activeUpscaler is "auto" or "unknown";
            checks.Add(new("opti_adv_fsr4_backend", backend ? CheckLevel.Pass : unknown ? CheckLevel.Warning : CheckLevel.Blocked, activeUpscaler));
            if (hardware is not null)
            {
                var candidates = hardware.Gpus.Where(gpu => OptiScalerSupport.IsCandidateGpu(gpu.Name)).ToArray();
                var familyKnown = candidates.Any(gpu => Classify(gpu.Name) != AmdFamily.Unknown);
                checks.Add(new("opti_adv_fsr4_gpu", familyKnown ? CheckLevel.Warning : CheckLevel.Blocked,
                    string.Join(" / ", candidates.Select(gpu => gpu.Name))));
                if (options.OptiFsr4Model != "auto")
                    checks.Add(new("opti_adv_fsr4_model", AvailableFsr4Models(hardware).Contains(options.OptiFsr4Model)
                        ? CheckLevel.Warning : CheckLevel.Blocked, options.OptiFsr4Model));
                if (candidates.Length > 1)
                    checks.Add(new("opti_adv_multi_gpu", CheckLevel.Warning));
                // WMI's Windows driver build is not an Adrenalin marketing version. Never convert it into a false prerequisite pass.
                checks.Add(new("opti_adv_fsr4_driver", CheckLevel.Warning,
                    string.Join(" / ", candidates.Where(gpu => Classify(gpu.Name) != AmdFamily.Unknown)
                        .Select(gpu => gpu.Name + " · " + gpu.DriverVersion))));
            }
        }
        if (options.OptiXeSSBuildPipelines != "auto" || options.OptiXeSSCreateHeaps != "auto")
            checks.Add(new("opti_adv_xess_pipeline", CheckLevel.Info,
                "BuildPipelines=" + options.OptiXeSSBuildPipelines + "; CreateHeaps=" + options.OptiXeSSCreateHeaps));
        if (options.OptiCas == "true") checks.Add(new("opti_adv_cas", CheckLevel.Warning));
        if (options.OptiSharpness != "auto")
        {
            _ = TrySharpness(options.OptiSharpness, out var sharpness);
            var xess = activeUpscaler.StartsWith("xess", StringComparison.Ordinal);
            // Auto uses the filter on XeSS. An explicit false disables it; other
            // backends may use their own sharpening with a lower maximum.
            var uncertain = xess && options.OptiCas == "false" || sharpness > 1m && options.OptiCas != "true" && !xess;
            checks.Add(new("opti_adv_sharpness", uncertain ? CheckLevel.Warning : CheckLevel.Info,
                options.OptiSharpness));
        }
        if (options.OptiHudFix == "true")
            checks.Add(new("opti_adv_hudfix", api is "DX11" or "Vulkan" ? CheckLevel.Blocked : CheckLevel.Warning, api));
        return checks;
    }

    private static AmdFamily Classify(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !name.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return AmdFamily.Unknown;
        if (Rdna4Name().IsMatch(name)) return AmdFamily.Rdna4;
        if (Rdna3Name().IsMatch(name)) return AmdFamily.Rdna3;
        if (Rdna2Name().IsMatch(name)) return AmdFamily.Rdna2;
        if (ApuName().IsMatch(name)) return AmdFamily.Apu;
        return AmdFamily.Unknown;
    }

    [GeneratedRegex(@"^(?:0|1)(?:\.\d{1,3})?$", RegexOptions.CultureInvariant)]
    private static partial Regex SharpnessFormat();
    [GeneratedRegex(@"\bRX\s+90\d{2}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Rdna4Name();
    [GeneratedRegex(@"\bRX\s+(?:79|78|77|76)\d{2}\b|\bRadeon\s+80\d{2}S\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Rdna3Name();
    [GeneratedRegex(@"\b(?:RX\s+6\d{3}|PRO\s+W6\d{3})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Rdna2Name();
    [GeneratedRegex(@"\bRadeon\s+[78]\d{2}M\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApuName();
}
