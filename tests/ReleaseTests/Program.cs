using DlssgManager.Core;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net;

// Offline adversarial and lifecycle tests. Optional --live additionally downloads
// and verifies the official GitHub release; no game directory is ever touched.
var testRoot = Path.Combine(AppContext.BaseDirectory, "testdata-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(testRoot);
var tests = 0;
void Require(bool value, string label)
{
    if (!value) throw new Exception(label);
    Console.WriteLine("PASS " + label);
    tests++;
}

foreach (var bad in new[] { "../outside", "folder/../outside", "C:/outside", "file:stream", "CON.dll", "folder./file", "foo\\..\\bar", "/rooted", "foo//bar" })
{
    var rejected = false;
    try { ReleaseService.ResolveSafePackagePath(testRoot, bad); }
    catch (InvalidDataException) { rejected = true; }
    Require(rejected, "reject unsafe path " + bad);
}

var fixture = BuildArchive();
using var client = new HttpClient(new FakeHandler(fixture));
using var updater = new ReleaseService(Path.Combine(testRoot, "cache"), client);
var first = await updater.EnsureLatestAsync();
Require(first.State == UpdateState.Downloaded && first.Package?.SupportedLayout == true, "verified initial download");
var second = await updater.EnsureLatestAsync();
Require(second.State == UpdateState.UpToDate, "same release identity yields up-to-date");
Require(second.Package!.Files.Count == 18, "manifest files verified");

using var offlineClient = new HttpClient(new OfflineHandler());
using var offline = new ReleaseService(Path.Combine(testRoot, "cache"), offlineClient);
Require((await offline.EnsureLatestAsync()).State == UpdateState.OfflineCache, "offline cache is not called latest");
await File.WriteAllTextAsync(Path.Combine(second.Package.Directory, "version.dll"), "tampered");
Require(await updater.LoadCachedAsync() is null, "tampered file invalidates cache");
Require((await updater.EnsureLatestAsync()).State == UpdateState.Downloaded, "tampered cache recovered with fresh verified package");

var latest = (await updater.LoadCachedAsync())!;
var changed = latest.Release with { AssetId = latest.Release.AssetId + 1 };
Require(!ReleaseService.SameAsset(latest.Release, changed), "asset replacement detected with same version");
Require(!ReleaseService.SameAsset(latest.Release, latest.Release with { ReleaseId = latest.Release.ReleaseId + 1 }), "release replacement detected with same version");
Require(!ReleaseService.SameAsset(latest.Release, latest.Release with { Sha256 = new string('a', 64) }), "digest change detected with same release and asset IDs");

var evilZip = Path.Combine(testRoot, "evil.zip");
using (var zip = ZipFile.Open(evilZip, ZipArchiveMode.Create))
{
    using var writer = new StreamWriter(zip.CreateEntry("../escape.dll").Open());
    writer.Write("evil");
}
var evilRejected = false;
try { await ReleaseService.ExtractVerifiedArchiveAsync(evilZip, Path.Combine(testRoot, "evil")); }
catch (InvalidDataException) { evilRejected = true; }
Require(evilRejected && !Directory.Exists(Path.Combine(testRoot, "evil")), "traversal rejected before extraction starts");

var duplicateZip = Path.Combine(testRoot, "duplicate.zip");
using (var zip = ZipFile.Open(duplicateZip, ZipArchiveMode.Create))
{
    zip.CreateEntry("Version.dll");
    zip.CreateEntry("version.dll");
}
var duplicateRejected = false;
try { await ReleaseService.ExtractVerifiedArchiveAsync(duplicateZip, Path.Combine(testRoot, "duplicate")); }
catch (InvalidDataException) { duplicateRejected = true; }
Require(duplicateRejected, "case duplicate rejected");

using (var canceled = new CancellationTokenSource())
{
    canceled.Cancel();
    var stopped = false;
    try { await updater.EnsureLatestAsync(cancellationToken: canceled.Token); }
    catch (OperationCanceledException) { stopped = true; }
    Require(stopped, "cancellation is not treated as offline");
}

// The reviewed 0.4.2 package keeps the runtime/install layout, and adds a root
// HTML configurator. It is verified as data and never opened or executed.
using (var reviewedClient = new HttpClient(new FakeHandler(BuildArchive("0.4.2", includeConfigurator: true), "0.4.2")))
using (var reviewedUpdater = new ReleaseService(Path.Combine(testRoot, "reviewed-042"), reviewedClient))
{
    var reviewed = await reviewedUpdater.EnsureLatestAsync();
    Require(reviewed.State == UpdateState.Downloaded && reviewed.Package is { SupportedLayout: true },
        "reviewed 0.4.2 package passes the explicit compatibility recipe");
    Require(reviewed.Package!.Files.Any(f => f.Path == "dlssg_sm86ini_Configurator.html"),
        "new root HTML configurator is verified in the package inventory as data");
    Require((await reviewedUpdater.EnsureLatestAsync()).State == UpdateState.UpToDate
        && (await reviewedUpdater.LoadCachedAsync()) is { SupportedLayout: true },
        "reviewed 0.4.2 remains supported after cache verification");
}

// A new tag can be used as soon as its verified package satisfies the complete
// installation and hardware contract, including after an offline restart.
using (var futureClient = new HttpClient(new FakeHandler(BuildArchive("0.4.4", mutation: "new_default"), "0.4.4")))
using (var futureUpdater = new ReleaseService(Path.Combine(testRoot, "future"), futureClient))
{
    var future = await futureUpdater.EnsureLatestAsync();
    Require(future.State == UpdateState.Downloaded && future.Package is { SupportedLayout: true }
        && future.Package.Checks.Any(c => c.Code == "package_layout" && c.Level == CheckLevel.Pass),
        "compatible future patch automatically passes the installation recipe");
    Require((await futureUpdater.LoadCachedAsync()) is { SupportedLayout: true }, "compatible future package remains usable from cache");
}
foreach (var mutation in new[] { "driver", "gpu", "frame_limit", "additional_requirement", "new_setting", "missing_ini_key", "duplicate_section", "runtime_path",
    "external_runtime", "runtime_digest", "new_dependency", "missing_rr", "missing_proxy", "manifest_requirement" })
{
    using var changedClient = new HttpClient(new FakeHandler(BuildArchive("0.4.4", mutation: mutation), "0.4.4"));
    using var changedUpdater = new ReleaseService(Path.Combine(testRoot, "incompatible-" + mutation), changedClient);
    var changedPackage = await changedUpdater.EnsureLatestAsync();
    Require(changedPackage.Package is { SupportedLayout: false } && changedPackage.Package.Checks.Any(c =>
        c.Code == "package_hash" && c.Level == CheckLevel.Pass), "verified incompatible candidate is isolated: " + mutation);
}
using (var changedModelClient = new HttpClient(new FakeHandler(BuildArchive(runtimeModel: "310.10.0"))))
using (var changedModelUpdater = new ReleaseService(Path.Combine(testRoot, "changed-model"), changedModelClient))
{
    Require((await changedModelUpdater.EnsureLatestAsync()).Package is { SupportedLayout: false },
        "changed runtime model under same version has no compatibility recipe");
}
using (var changedVersionClient = new HttpClient(new FakeHandler(BuildArchive(runtimeVersion: "310.10.0.0"))))
using (var changedVersionUpdater = new ReleaseService(Path.Combine(testRoot, "changed-runtime"), changedVersionClient))
{
    Require((await changedVersionUpdater.EnsureLatestAsync()).Package is { SupportedLayout: false },
        "changed runtime version under same release has no compatibility recipe");
}
foreach (var (model, version) in new[] { ("310.10.0", "310.9.16.0"), ("310.9.16", "310.10.0.0") })
using (var changedRuntimeClient = new HttpClient(new FakeHandler(BuildArchive("0.4.2", model, version), "0.4.2")))
using (var changedRuntimeUpdater = new ReleaseService(Path.Combine(testRoot, "changed-042-" + Guid.NewGuid().ToString("N")), changedRuntimeClient))
{
    var changedRuntime = await changedRuntimeUpdater.EnsureLatestAsync();
    Require(changedRuntime.Package is { SupportedLayout: false },
        "reviewed 0.4.2 refuses changed bundled runtime requirements: " + model + " / " + version + "; " + changedRuntime.State + "; " + changedRuntime.Detail);
}

if (args.Contains("--live"))
{
    using var live = new ReleaseService(Path.Combine(testRoot, "live"));
    var liveFirst = await live.EnsureLatestAsync(new Progress<OperationProgress>(p =>
    {
        if (p.Stage != "downloading_package") Console.WriteLine(p.Stage + " " + p.Detail);
    }));
    Require(liveFirst.State == UpdateState.Downloaded && liveFirst.Package is not null, "live official release verifies");
    Require(liveFirst.Package!.SupportedLayout, "a verified official package is usable: " + liveFirst.Package.Release.Version);
    var liveSecond = await live.EnsureLatestAsync();
    Require(liveSecond.State == UpdateState.UpToDate && liveSecond.Package?.Release == liveFirst.Package.Release &&
        liveSecond.PendingRelease == liveFirst.PendingRelease, "the second check reuses the same verified package and pending status");
}
Console.WriteLine($"{tests} release checks passed.");

static byte[] BuildArchive(string version = "0.4.1", string runtimeModel = "310.9.16", string runtimeVersion = "310.9.16.0",
    bool includeConfigurator = false, string mutation = "")
{
    const string runtime = "dlssg_sm86/runtime/nvngx_dlssg.dll";
    const string srRuntime = "dlssg_sm86/sr/nvngx_dlss.dll";
    const string backend = "dlssg_sm86/backend/sm86_backend.dll";
    const string kernels = "dlssg_sm86/kernels/fg_kernels.dll";
    var paths = new List<string>
    {
        "version.dll", "dlssg_sm86.ini", backend, kernels, runtime, srRuntime, "dlssg_sm86/sr/sr_kernels.dll",
        "dlssg_sm86/xefg/xefg_kernels.dll", "LICENSE.md", "THIRD_PARTY_NOTICES.txt", "README.en.md",
        "alternatives/winmm.dll", "alternatives/dbghelp.dll", "alternatives/dinput8.dll", "alternatives/dxgi.dll", "alternatives/d3d12.dll",
        "dlssg_sm86/rr/nvngx_dlssd.dll", "dlssg_sm86/rr/rr_kernels.dll"
    };
    var readme = """
        | Feature | Capabilities | RTX 30 (SM86) | RTX 20 (SM75) | RTX 40 / 50 | Shipped Default |
        |---|---|---|---|---|---|
        | **DLSS Frame Gen (DLSS-G)** | 2X / 3X / 4X / 5X / 6X, bundled 310.9.16.0 runtime, Presets A / B / C (FG Lite) | ✅ Full | ✅ Full | ✅ PTX path | fixture |
        | **XeSS Frame Gen (XeSS-FG)** | Optional engine (2X–4X), custom CUDA backend | ✅ Optional | ✅ Forward JIT | fixture | fixture |

        **Requirements**: Windows 10 / 11 x64, DirectX 12, **NVIDIA R580 or newer driver (CUDA 13.0+; older drivers disable FG & RR)**. No CUDA Toolkit or Python needed.
        """;
    var ini = """
        [General]
        Enabled=1
        [FrameGeneration]
        Engine=DLSS
        MaxGeneratedFrames=3
        [DLSSG]
        Optimized=1
        Preset=A
        Mode=Quality
        [XeSSFG]
        FlowResolution=Middle
        UseHudless=Auto
        Mode=Quality
        [Logging]
        Level=1
        Directory=dlssg_sm86\logs
        [Runtime]
        Mode=Bundled
        [SuperResolution]
        Mode=Off
        [RayReconstruction]
        Mode=Off
        """;
    if (includeConfigurator) paths.Add("dlssg_sm86ini_Configurator.html");
    switch (mutation)
    {
        case "new_default": ini = ini.Replace("MaxGeneratedFrames=3", "MaxGeneratedFrames=1"); break;
        case "driver": readme = readme.Replace("R580", "R600"); break;
        case "gpu": readme = readme.Replace("✅ Full", "Unsupported"); break;
        case "frame_limit": readme = readme.Replace("2X–4X", "2X"); break;
        case "additional_requirement": readme += "\nRTX 30 requires R600."; break;
        case "new_setting": ini += "\n[Requirements]\nMinDriver=600"; break;
        case "missing_ini_key": ini = ini.Replace("Engine=DLSS", ""); break;
        case "duplicate_section": ini += "\n[Runtime]"; break;
        case "new_dependency": paths.Add("runtime-installer.exe"); break;
        case "missing_rr": paths.Remove("dlssg_sm86/rr/rr_kernels.dll"); break;
        case "missing_proxy": paths.Remove("alternatives/dxgi.dll"); break;
    }
    var files = paths.ToDictionary(p => p, p => Encoding.UTF8.GetBytes(p switch
        { "dlssg_sm86.ini" => ini, "README.en.md" => readme, _ => "fixture-" + p }));
    string Digest(string path) => Convert.ToHexString(SHA256.HashData(files[path]));
    using var stream = new MemoryStream();
    using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
    {
        foreach (var (path, data) in files)
        {
            using var output = zip.CreateEntry(path).Open();
            output.Write(data);
        }
        using var manifest = zip.CreateEntry("manifest.json").Open();
        var metadata = JsonSerializer.SerializeToNode(new
        {
            project = "dlssg", configuration = "Release", runtime_model = runtimeModel, build_checks = new { passed = true },
            bundle = new { version, runtime_model = runtimeModel, runtime_version = runtimeVersion, sr_runtime_version = runtimeVersion,
                runtime_sha256 = mutation == "runtime_digest" ? new string('0', 64) : Digest(runtime),
                sr_runtime_sha256 = Digest(srRuntime), kernel_pack_path = kernels, backend_path = backend,
                runtime_path = mutation == "runtime_path" ? "external.dll" : runtime,
                runtime_packaged = mutation != "external_runtime", release_assets_required = true },
            files = files.Select(f => new { path = f.Key, size = f.Value.Length, sha256 = Digest(f.Key) })
        })!;
        if (mutation == "manifest_requirement") metadata["requirements"] = "New installation prerequisite";
        JsonSerializer.Serialize(manifest, metadata);
    }
    return stream.ToArray();
}

sealed class FakeHandler(byte[] fixture, string version = "0.4.1") : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };
        if (request.RequestUri!.AbsoluteUri == ReleaseService.LatestReleaseUrl)
            response.Content = new StringContent(JsonSerializer.Serialize(new
            {
                id = 10, draft = false, prerelease = false, tag_name = version, published_at = "2026-10-27T06:27:00Z",
                html_url = ReleaseService.RepositoryUrl + "/releases/tag/" + version,
                assets = new[]
                {
                    new
                    {
                        id = 20, name = "dlssg-release-" + version + "-x64.zip", size = fixture.Length,
                        digest = "sha256:" + Convert.ToHexString(SHA256.HashData(fixture)),
                        browser_download_url = ReleaseService.RepositoryUrl + "/releases/download/" + version + "/dlssg-release-" + version + "-x64.zip"
                    }
                }
            }));
        else response.Content = new ByteArrayContent(fixture);
        return Task.FromResult(response);
    }
}

sealed class OfflineHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        throw new HttpRequestException("offline fixture");
}
