using System.Text.RegularExpressions;

namespace DlssgManager.Core;

public enum RecommendationGoal { FrameGeneration, Upscaling }

public sealed record RecommendationComponents(bool AnrReady, bool OptiScalerReady)
{
    public static RecommendationComponents Inspect(HardwareInfo hardware)
    {
        var anrChecks = AnrSupport.AdaptHardware(hardware).Checks;
        var optiChecks = OptiScalerSupport.AdaptHardware(hardware).Checks;
        return new(anrChecks.Any(c => c.Code == "anr_vc_runtime" && c.Level == CheckLevel.Pass)
            && anrChecks.Any(c => c.Code == "anr_vulkan_loader" && c.Level == CheckLevel.Pass),
            optiChecks.Any(c => c.Code == "opti_vc_runtime" && c.Level == CheckLevel.Pass));
    }
}

/// <summary>Advice for the scanned game. Selecting a suggestion uses the normal provider checks before installation.</summary>
public sealed record TechnologyRecommendation(ModProvider? Provider, string ReasonKey, string? NoteKey = null)
{
    public bool ApiUnconfirmed { get; init; }

    public static TechnologyRecommendation Evaluate(GameScan scan, HardwareInfo? hardware, GpuInfo? gameGpu,
        RecommendationComponents components, RecommendationGoal goal)
    {
        bool Passed(string code) => scan.Checks.Any(c => c.Code == code && c.Level == CheckLevel.Pass);
        bool Blocked(string code) => scan.Checks.Any(c => c.Code == code && c.Level == CheckLevel.Blocked);
        if (Blocked("anticheat")) return new(null, "support_reason_anticheat");
        if (string.Equals(Path.GetFileName(scan.RenderingExe), "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase))
            return new(null, "ui_online_warning_short");
        if (!Passed("game_scan") || Blocked("exe_inspection")) return new(null, "support_reason_scan");
        if (scan.RenderingExe is null || !Passed("render_exe"))
            return new(null, scan.Executables.Count > 0 ? "support_reason_exe" : "support_reason_no_exe");
        if (!Passed("exe_x64")) return new(null, "support_reason_architecture");

        // The current package and its provider-specific input checks may not apply to a different technology.
        // All other scan blockers still apply. New safety checks fail closed by default.
        var commonBlock = scan.Checks.FirstOrDefault(c => c.Level == CheckLevel.Blocked && c.Code is not
            ("game_dlssg" or "runtime_generation" or "anr_runtime" or "opti_input_unverified" or "package_ready"));
        if (commonBlock is not null)
        {
            var guidance = InstallBlockerGuidance.ForCheck(commonBlock.Code, scan);
            return new(null, string.IsNullOrEmpty(guidance.HelpKey) ? guidance.TitleKey : guidance.HelpKey);
        }
        if (scan.ModState == ModState.UnknownConflict) return new(null, "block_conflict");
        if (hardware is null || hardware.Gpus.Count == 0) return new(null, "rec_no_gpu");
        if (!hardware.WindowsSupported) return new(null, "rec_windows");
        if (gameGpu is null || !hardware.Gpus.Contains(gameGpu)) return new(null, "rec_adapter");
        bool knownApi = scan.GraphicsApi is "DX12" or "DX11" or "Vulkan";
        bool hasUpscaler = scan.TemporalUpscalerPath is not null;
        bool optiGpu = OptiScalerSupport.IsCandidateGpu(gameGpu.Name);
        if (goal == RecommendationGoal.Upscaling)
        {
            if (!optiGpu) return new(null, "opti_no_gpu");
            if (!hasUpscaler) return new(null, "opti_input_unverified");
            return Opti("rec_opti_image", components) with { ApiUnconfirmed = !knownApi };
        }

        if (!knownApi) return new(null, "rec_api");
        bool native = scan.NativeFrameGenerationPath is not null && scan.GraphicsApi is "DX12" or "Vulkan";
        if (native && gameGpu.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(gameGpu.Name, @"\bRTX\s+(40|50)\d{2}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return new(null, "rec_native");
        if (native && scan.GraphicsApi == "DX12"
            && HardwareService.IsSupportedSm86Gpu(gameGpu.Name, gameGpu.ComputeCapability)
            && scan.NativeFrameGenerationVersion?.StartsWith("310.", StringComparison.Ordinal) == true
            && !scan.Checks.Any(c => c.Code == "runtime_multiple")
            && hardware.HagsConfigured == true && int.TryParse(gameGpu.DriverVersion.Split('.')[0], out int branch)
            && branch >= 580 && !hardware.Checks.Any(c => c.Code == "driver_r580" && c.Level == CheckLevel.Blocked))
            return new(ModProvider.Sm86, "rec_sm86");
        var anrCandidate = native && AnrSupport.IsSupportedGpu(gameGpu.Name);
        if (anrCandidate && components.AnrReady) return new(ModProvider.Anr, "rec_anr");
        if (optiGpu && hasUpscaler && scan.GraphicsApi == "DX12") return Opti("rec_opti_frames", components);
        if (optiGpu && hasUpscaler && native && scan.GraphicsApi == "Vulkan") return Opti("rec_opti_vulkan", components);
        if (anrCandidate) return new(ModProvider.Anr, "rec_anr", "rec_components");
        return new(null, "rec_no_frames");
    }

    private static TechnologyRecommendation Opti(string reason, RecommendationComponents components) =>
        new(ModProvider.OptiScaler, reason, components.OptiScalerReady ? null : "rec_components");
}
