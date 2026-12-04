using System.Text.Json;

namespace DlssgManager.Core;

internal static class Sm86Recipe
{
    private const string Runtime = "dlssg_sm86/runtime/nvngx_dlssg.dll";
    private const string Backend = "dlssg_sm86/backend/sm86_backend.dll";
    private const string Kernels = "dlssg_sm86/kernels/fg_kernels.dll";
    private const string SrRuntime = "dlssg_sm86/sr/nvngx_dlss.dll";
    private static readonly string[] Proxies = ["alternatives/winmm.dll", "alternatives/dbghelp.dll",
        "alternatives/dinput8.dll", "alternatives/dxgi.dll", "alternatives/d3d12.dll"];
    private static readonly string[] RrFiles = ["dlssg_sm86/rr/nvngx_dlssd.dll", "dlssg_sm86/rr/rr_kernels.dll"];

    // SM86 currently publishes its driver floor and GPU matrix in the English README,
    // not in a machine-readable requirements file. Keep the compatibility check on
    // the relevant declarations so unrelated documentation changes can roll forward.
    private const string Requirements = "**Requirements**: Windows 10 / 11 x64, DirectX 12, **NVIDIA R580 or newer driver (CUDA 13.0+; older drivers disable FG & RR)**. No CUDA Toolkit or Python needed.";
    private const string MatrixHeader = "| Feature | Capabilities | RTX 30 (SM86) | RTX 20 (SM75) | RTX 40 / 50 | Shipped Default |";

    public static async Task<bool> MatchesAsync(string directory, JsonElement manifest, JsonElement bundle,
        IReadOnlyList<PackageFile> files, CancellationToken token)
    {
        var inventory = files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        if (!inventory.TryGetValue("README.en.md", out var readme) || readme.Size > 1024 * 1024
            || inventory["dlssg_sm86.ini"].Size > 128 * 1024 || !Proxies.All(inventory.ContainsKey))
            return false;
        if (!HasOnlyFields(manifest, "project", "configuration", "runtime_model", "created_at", "bundle", "build_checks", "gpu_validation", "files")
            || !HasOnlyFields(bundle, "version", "runtime_model", "runtime_version", "runtime_sha256", "runtime_packaged", "release_assets_required",
                "runtime_path", "backend_path", "kernel_pack_path", "sr_runtime_sha256", "sr_runtime_version")
            || !IsString(manifest, "configuration", "Release") || !IsString(manifest, "runtime_model", "310.9.16")
            || !IsString(bundle, "runtime_model", "310.9.16") || !IsString(bundle, "runtime_version", "310.9.16.0")
            || !IsString(bundle, "sr_runtime_version", "310.9.16.0")
            || !IsString(bundle, "runtime_path", Runtime) || !IsString(bundle, "backend_path", Backend)
            || !IsString(bundle, "kernel_pack_path", Kernels)
            || !IsString(bundle, "runtime_sha256", inventory[Runtime].Sha256, StringComparison.OrdinalIgnoreCase)
            || !IsString(bundle, "sr_runtime_sha256", inventory[SrRuntime].Sha256, StringComparison.OrdinalIgnoreCase)
            || !IsTrue(bundle, "runtime_packaged") || !IsTrue(bundle, "release_assets_required")
            || !manifest.TryGetProperty("build_checks", out var build) || build.ValueKind != JsonValueKind.Object || !IsTrue(build, "passed"))
            return false;

        // The two older manuals have a different format. These are their reviewed
        // file digests, already bound to this exact verified package inventory.
        var legacy = readme.Sha256 is "e98bc3810f3bd26f28278173ed7ed81761da6feafb68f4e8c8307159b0f21147"
            or "1cbcab85eb7406e7d91de5b74a316fd9b3a280425f68396c5ee948a0235bebb5";
        var payload = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "version.dll", "dlssg_sm86.ini", Runtime, Backend, Kernels, SrRuntime,
            "dlssg_sm86/sr/sr_kernels.dll", "dlssg_sm86/xefg/xefg_kernels.dll"
        };
        payload.UnionWith(Proxies);
        if (!legacy) payload.UnionWith(RrFiles);
        if (!payload.All(inventory.ContainsKey) || inventory.Values.Any(file => !payload.Contains(file.Path) && !IsDocumentation(file.Path)))
            return false;
        if (!legacy && !HardwareRequirementsMatch(await File.ReadAllLinesAsync(Path.Combine(directory, readme.Path), token).ConfigureAwait(false)))
            return false;
        var ini = await File.ReadAllLinesAsync(Path.Combine(directory, "dlssg_sm86.ini"), token).ConfigureAwait(false);
        return SettingsMatch(ini, legacy);
    }

    private static bool IsDocumentation(string path)
    {
        if (path.Equals("validation.json", StringComparison.OrdinalIgnoreCase)) return true;
        // StagePackageAsync deploys everything under dlssg_sm86. A new entry there
        // always needs review, even if its extension resembles documentation.
        return (!path.Contains('/') || path.StartsWith("docs/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("alternatives/README.md", StringComparison.OrdinalIgnoreCase))
            && Path.GetExtension(path).ToLowerInvariant() is ".md" or ".html" or ".txt";
    }

    private static bool HardwareRequirementsMatch(string[] lines)
    {
        var header = Array.IndexOf(lines, MatrixHeader);
        var requirements = Array.IndexOf(lines, Requirements);
        if (header < 0 || header + 3 >= lines.Length || requirements <= header + 3
            || Array.LastIndexOf(lines, MatrixHeader) != header
            || lines.Count(line => line.StartsWith("**Requirements**", StringComparison.Ordinal)) != 1
            || lines.Skip(requirements + 1).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line)) is not (null or "---"))
            return false;
        var dlss = lines[header + 2].Split('|', StringSplitOptions.TrimEntries);
        var xess = lines[header + 3].Split('|', StringSplitOptions.TrimEntries);
        return dlss.Length == 8 && dlss[1] == "**DLSS Frame Gen (DLSS-G)**"
            && dlss[2] == "2X / 3X / 4X / 5X / 6X, bundled 310.9.16.0 runtime, Presets A / B / C (FG Lite)"
            && dlss[3] == "✅ Full" && dlss[4] == "✅ Full"
            && xess.Length == 8 && xess[1] == "**XeSS Frame Gen (XeSS-FG)**"
            && xess[2] == "Optional engine (2X–4X), custom CUDA backend"
            && xess[3] == "✅ Optional" && xess[4] == "✅ Forward JIT";
    }

    private static bool SettingsMatch(string[] ini, bool legacy)
    {
        var remaining = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["General.Enabled"] = ["0", "1"], ["FrameGeneration.Engine"] = ["DLSS", "XeSS"],
            ["FrameGeneration.MaxGeneratedFrames"] = ["0", "1", "2", "3", "4", "5"],
            ["DLSSG.Optimized"] = ["0", "1", "2", "3"], ["DLSSG.Preset"] = ["A", "B", "C"],
            ["XeSSFG.FlowResolution"] = ["Coarse", "Middle", "Fine", "CoarseAt4K"], ["XeSSFG.UseHudless"] = ["Auto", "0", "1"],
            ["Logging.Level"] = ["0", "1", "2", "3"], ["Logging.Directory"] = [@"dlssg_sm86\logs"],
            ["Runtime.Mode"] = ["Bundled"], ["SuperResolution.Mode"] = ["Off", "M-INT8", "L-INT8", "M-FP16", "L-FP16"]
        };
        if (!legacy)
        {
            remaining.Add("DLSSG.Mode", ["Quality", "Performance"]);
            remaining.Add("XeSSFG.Mode", ["Quality", "Performance"]);
            remaining.Add("RayReconstruction.Mode", ["Off"]);
        }
        var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var section = "";
        foreach (var raw in ini)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1].Trim();
                if (!sections.Add(section)) return false;
                continue;
            }
            var split = line.IndexOf('=');
            if (split <= 0 || !remaining.Remove(section + "." + line[..split].Trim(), out var values)
                || !values.Contains(line[(split + 1)..].Trim(), StringComparer.OrdinalIgnoreCase)) return false;
        }
        return remaining.Count == 0;
    }

    private static bool IsString(JsonElement obj, string name, string expected, StringComparison comparison = StringComparison.Ordinal) =>
        obj.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
        && string.Equals(property.GetString(), expected, comparison);

    private static bool IsTrue(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.True;

    private static bool HasOnlyFields(JsonElement obj, params string[] fields)
    {
        var allowed = new HashSet<string>(fields, StringComparer.Ordinal);
        return obj.EnumerateObject().All(property => allowed.Remove(property.Name));
    }
}
