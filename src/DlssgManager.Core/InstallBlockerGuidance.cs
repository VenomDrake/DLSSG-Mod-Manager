namespace DlssgManager.Core;

public enum BlockerAction { None, RetryPackage, CheckManager, Folder, Executable, Analyze, Settings, Diagnostics, Hardware, Graphics, Driver, Recommend }
public sealed record InstallBlocker(string TitleKey, string HelpKey, BlockerAction Action, bool FailedCheckTitle = false, string? FormatValue = null);

/// <summary>Explains the existing install gate. Warnings and offline use of a verified cache do not become blockers.</summary>
public static class InstallBlockerGuidance
{
    public static IReadOnlyList<InstallBlocker> Explain(GameScan? scan, IEnumerable<CheckResult> checks, ReleasePackage? package,
        PackageIssue packageIssue, bool hardwareChecked, ModProvider? selectedProvider = null, PackageIssue pluginIssue = PackageIssue.None)
    {
        if (scan is null) return [];
        if (selectedProvider.HasValue && scan.Provider != selectedProvider)
            return [new("support_reason_scan", "", BlockerAction.Analyze)];
        var blocked = checks.Where(c => c.Level == CheckLevel.Blocked).Select(c => c.Code).Distinct().ToList();
        var result = new List<InstallBlocker>();
        if (blocked.Contains("anticheat") || blocked.Contains("opti_patcher_online"))
            result.Add(new(blocked.Contains("anticheat") ? "support_reason_anticheat" : "opti_patcher_online", "block_online", BlockerAction.None));

        if (package is not null && package.Provider == scan.Provider && (!package.SupportedLayout || blocked.Contains("package_layout") || blocked.Contains("opti_package_layout")))
            result.Add(new("package_recipe_unreviewed", "package_recipe_help", BlockerAction.CheckManager, FormatValue: package.Release.Version));
        else if (package is null || package.Provider != scan.Provider || blocked.Contains("package_ready"))
            result.Add(PackageUnavailable(packageIssue));
        if (!hardwareChecked) result.Add(new("hardware_pending", "", BlockerAction.Hardware));

        bool partialScan = blocked.Contains("game_scan") || blocked.Contains("game_path");
        bool unknownPlugin = blocked.Contains("opti_patcher_missing") || blocked.Contains("opti_patcher_package_layout") || blocked.Contains("opti_patcher_recipe");
        foreach (var code in blocked)
        {
            // These flags are consequences of a primary failure. Avoid presenting them as independent causes.
            if (code is "anticheat" or "opti_patcher_online" or "package_ready" or "package_layout" or "opti_package_layout") continue;
            if (partialScan && code is ("game_dlssg" or "render_exe" or "opti_input_unverified")) continue;
            if (unknownPlugin && code == "opti_patcher_game") continue;
            if (code == "opti_patcher_prechecks" && scan.Checks.Any(c => c.Level == CheckLevel.Blocked)) continue;
            if (code == "opti_patcher_recipe" && (blocked.Contains("opti_patcher_missing") || blocked.Contains("opti_patcher_package_layout"))) continue;
            var advice = code switch
            {
                "opti_patcher_missing" when pluginIssue is PackageIssue.Verification or PackageIssue.LocalAccess =>
                    new InstallBlocker("opti_patcher_title", PackageUnavailable(pluginIssue).TitleKey, BlockerAction.RetryPackage),
                "game_dlssg" when scan.TemporalUpscalerPath is not null && scan.RenderingExe is not null
                    && !blocked.Contains("anticheat") && !blocked.Contains("exe_x64") && !blocked.Contains("exe_inspection") =>
                    new InstallBlocker("support_reason_no_runtime", "block_try_upscaling", BlockerAction.Recommend),
                _ => ForCheck(code, scan)
            };
            if (!result.Contains(advice)) result.Add(advice);
        }
        return result;
    }

    private static InstallBlocker PackageUnavailable(PackageIssue issue) => new(issue switch
    {
        PackageIssue.Verification => "block_package_invalid",
        PackageIssue.LocalAccess => "block_package_access",
        _ => "block_package_missing"
    }, "", BlockerAction.RetryPackage);

    internal static InstallBlocker ForCheck(string code, GameScan scan)
    {
        InstallBlocker Failed(string hint, BlockerAction action) => new(code, hint, action, FailedCheckTitle: true);
        return code switch
        {
            "package_hash" => PackageUnavailable(PackageIssue.Verification),
            "game_scan" or "game_path" => new("support_reason_scan", "", BlockerAction.Folder),
            "render_exe" => scan.Executables.Count == 0 ? new("support_reason_no_exe", "", BlockerAction.Folder)
                : new("support_reason_exe", "", BlockerAction.Executable),
            "exe_inspection" => Failed("block_game_files", BlockerAction.Executable),
            "exe_x64" => new("support_reason_architecture", "support_reason_exe", BlockerAction.Executable),
            "game_dlssg" => new("support_reason_no_runtime", "block_game_files", BlockerAction.Folder),
            "runtime_generation" or "anr_runtime" => new(string.IsNullOrWhiteSpace(scan.RuntimeVersion) || scan.RuntimeVersion.Trim() == "?"
                ? "support_reason_runtime_unknown" : "support_reason_runtime", "block_game_files", BlockerAction.Analyze),
            "opti_input_unverified" => new(code, "block_game_files", BlockerAction.Folder),
            "windows_x64" => new("block_windows", "", BlockerAction.None),
            "gpu_supported" or "anr_gpu_supported" or "opti_gpu" => Failed("block_gpu", BlockerAction.Diagnostics),
            "driver_r580" => Failed("block_driver", BlockerAction.Driver),
            "anr_vulkan_loader" => Failed("block_vulkan", BlockerAction.Diagnostics),
            "hags_configured" => Failed("hags_help", BlockerAction.Graphics),
            "anr_vc_runtime" or "opti_vc_runtime" => Failed("block_vc", BlockerAction.Hardware),
            "pkg_prevent_downgrade" => new(code, "", BlockerAction.Diagnostics),
            "game_closed" => new("block_close", "", BlockerAction.Analyze),
            "disk_space" => Failed("block_disk", BlockerAction.Analyze),
            "target_readonly" => Failed("block_access", BlockerAction.Analyze),
            "proxy_conflict" or "opti_conflict" or "anr_addon" => Failed("block_conflict", BlockerAction.Diagnostics),
            "mod_modified" or "mod_record" => Failed("block_changed", BlockerAction.Diagnostics),
            "opti_patcher_missing" => new(code, "block_plugin", BlockerAction.RetryPackage),
            "opti_patcher_recipe" or "opti_patcher_package_layout" => new("opti_patcher_unknown", "block_plugin", BlockerAction.CheckManager),
            "opti_patcher_foreign" or "opti_patcher_game" or "opti_patcher_provider" or "opti_patcher_spoof" or
                "opti_patcher_executable" or "opti_patcher_package_integrity" => new(code, "block_plugin", BlockerAction.Settings),
            "opti_patcher_prechecks" => new(code, "block_unknown", BlockerAction.Diagnostics),
            "opti_fg_pair" or "opti_dlss_gpu" or "opti_dlss_runtime" or "opti_xess_dx11_gpu" or
                "opti_fg_api" or "opti_native_fg" or "opti_adv_invalid" or "opti_adv_fsr4_api" or "opti_adv_fsr4_backend" or
                "opti_adv_fsr4_gpu" or "opti_adv_fsr4_model" or "opti_adv_hudfix" => new(code, "block_options", BlockerAction.Settings),
            _ => new("support_install_blocked", "block_unknown", BlockerAction.Diagnostics)
        };
    }
}
