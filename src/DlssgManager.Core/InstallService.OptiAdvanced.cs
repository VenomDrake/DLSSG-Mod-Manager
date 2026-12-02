using System.Globalization;

namespace DlssgManager.Core;

public sealed partial class InstallService
{
    /// <summary>Validate the manager's reviewed v0.9.5 advanced controls, including malformed persisted records.</summary>
    public static void ValidateOptiScalerAdvancedOptions(ModOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        static bool TriState(string? value) => value is "auto" or "true" or "false";
        if (!TriState(options.OptiFsr4Upgrade) || !TriState(options.OptiXeSSBuildPipelines) ||
            !TriState(options.OptiXeSSCreateHeaps) || !TriState(options.OptiCas) || !TriState(options.OptiHudFix) ||
            options.OptiFsr4Model is not ("auto" or "1" or "2" or "3") ||
            options.OptiFsr4Preset is not ("auto" or "0" or "1" or "2" or "3" or "4" or "5") ||
            !OptiScalerAdvancedSupport.TrySharpness(options.OptiSharpness, out _))
            throw new ArgumentException("One or more advanced OptiScaler options are invalid or unsupported.", nameof(options));
        if (options.OptiFsr4Upgrade == "false" &&
            (options.OptiFsr4Model != "auto" || options.OptiFsr4Preset != "auto"))
            throw new ArgumentException("FSR4 model/preset overrides require automatic or enabled FSR4 upgrade.", nameof(options));
        if (options.OptiHudFix == "true" &&
            (options.OptiFgInput != "upscaler" || options.OptiFgOutput is not ("fsrfg" or "xefg")))
            throw new ArgumentException("HUD correction requires OptiFG upscaler input with FSR FG or XeSS FG output.", nameof(options));
    }

    /// <summary>Apply only the exposed stable settings, preserving all other INI sections and values.</summary>
    public static string ConfigureOptiScalerAdvancedIni(string source, ModOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateOptiScalerAdvancedOptions(options);
        var sharpness = options.OptiSharpness == "auto" ? "auto" :
            decimal.Parse(options.OptiSharpness, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)
                .ToString("0.###", CultureInfo.InvariantCulture);
        var changes = new (string Section, string Key, string Value)[]
        {
            ("FSR", "Fsr4Update", options.OptiFsr4Upgrade),
            ("FSR", "Fsr4ForceEnableInt8", options.OptiFsr4Model),
            ("FSR", "Fsr4Preset", options.OptiFsr4Preset),
            ("XeSS", "BuildPipelines", options.OptiXeSSBuildPipelines),
            ("XeSS", "CreateHeaps", options.OptiXeSSCreateHeaps),
            ("CAS", "Enabled", options.OptiCas),
            ("Sharpness", "OverrideSharpness", sharpness == "auto" ? "auto" : "true"),
            ("Sharpness", "Sharpness", sharpness),
            ("OptiFG", "HUDFix", options.OptiHudFix),
            // A previous DisableHUDFix=true would otherwise silently defeat an explicit HUDFix=true.
            ("OptiFG", "DisableHUDFix", options.OptiHudFix == "true" ? "false" : "auto")
        };
        foreach (var section in changes.Select(change => change.Section).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var headers = source.Replace("\r\n", "\n").Split('\n').Select(line => line.Trim())
                .Where(line => line.StartsWith('[') && line.IndexOf(']') > 0 &&
                    line[1..line.IndexOf(']')].Trim().Equals(section, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (headers.Length > 1 || headers.Any(line => !line.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("The OptiScaler configuration has duplicate or ambiguous advanced sections.");
        }
        var text = source;
        foreach (var (section, key, value) in changes)
        {
            _ = GetIniValue(text, section, key);
            text = SetIniValue(text, section, key, value);
        }
        return text;
    }
}
