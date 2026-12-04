using DlssgManager.Core;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Every executable/plugin used here is inert file data. No upstream/game binary is loaded or executed.
var root = Path.Combine(Path.GetTempPath(), "DLSSG-OptiPatcherTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var checks = 0;
void Require(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    checks++;
    Console.WriteLine("PASS " + name);
}
async Task Reject(Func<Task> action, string name)
{
    var rejected = false;
    try { await action(); }
    catch (Exception error) when (error is InvalidDataException or ArgumentException or IOException or InvalidOperationException or JsonException or KeyNotFoundException) { rejected = true; }
    Require(rejected, name);
}
string Metadata(string tag = "rolling", string name = "OptiPatcher.asi", long size = 120320,
    string hash = OptiPatcherReleaseService.ReviewedRollingSha256, string? url = null, bool draft = false, bool prerelease = false,
    long asset = 2) => JsonSerializer.Serialize(new
    {
        tag_name = tag, id = 1, draft, prerelease, published_at = DateTimeOffset.UnixEpoch,
        html_url = OptiPatcherReleaseService.RepositoryUrl + "/releases/tag/" + tag,
        assets = new[] { new { id = asset, name, size, digest = "sha256:" + hash,
            browser_download_url = url ?? OptiPatcherReleaseService.RepositoryUrl + "/releases/download/" + tag + "/" + name } }
    });
try
{
    var rolling = OptiPatcherReleaseService.ParseLatestRelease(Metadata());
    var stable = OptiPatcherReleaseService.ParseLatestRelease(Metadata("v0.42", "OptiPatcher_v0.42.asi", 107520, OptiPatcherReleaseService.ReviewedVersionedSha256));
    Require(rolling.Version == "rolling" && stable.Version == "v0.42", "versioned and rolling official identities stay distinct");
    Require(OptiPatcherReleaseService.ReviewedFiles(rolling) is { Count: 2 } files && files[0].Size == 120320 && files[1].Path == "LICENSE",
        "rolling recipe pins ASI and travelling MIT licence");
    Require(OptiPatcherReleaseService.ReviewedFiles(stable)![0].Size == 107520, "historical versioned recipe remains valid for recovery");
    Require(OptiPatcherReleaseService.ReviewedFiles(rolling with { Sha256 = new string('a', 64) }) is null, "same tag replacement is unreviewed without exact bytes");
    Require(OptiPatcherReleaseService.ReviewedFiles(rolling with { DownloadUrl = "https://example.com/OptiPatcher.asi" }) is null, "reviewed hash never permits foreign download provenance");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata(draft: true))), "draft release rejected");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata(prerelease: true))), "prerelease rejected");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata(url: "http://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi"))), "HTTP asset rejected");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata(tag: "../main"))), "traversal release identity rejected");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata(name: "../OptiPatcher.asi"))), "traversal asset name rejected");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata(size: OptiPatcherReleaseService.MaximumAssetBytes + 1))), "oversized download rejected before fetching");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata(hash: "invalid"))), "invalid official digest rejected");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata().Replace("sha256:", "sha512:"))), "wrong digest algorithm rejected");
    await Reject(() => Task.FromResult(OptiPatcherReleaseService.ParseLatestRelease(Metadata().Replace("\"assets\":[", "\"assets\":[{},"))), "malformed asset rejected");

    var fake = new PackageHandler();
    using var client = new HttpClient(fake);
    using var service = new OptiPatcherReleaseService(Path.Combine(root, "cache"), client);
    var first = await service.EnsureLatestAsync();
    Require(first.State == UpdateState.Downloaded && first.Package is { SupportedLayout: false, Files.Count: 0 }, "future ASI downloaded only as blocked opaque data");
    Require(first.Package!.Checks.Any(c => c.Code == "opti_patcher_package_layout" && c.Level == CheckLevel.Blocked), "unknown recipe has an explicit addon-only block");
    Require(fake.LicenseRequests == 0 && !Directory.EnumerateFileSystemEntries(first.Package.Directory).Any(), "unknown ASI is never extracted, loaded or accompanied by unreviewed scripts");
    Require((await service.EnsureLatestAsync()).State == UpdateState.UpToDate, "unchanged release reuses revalidated cache");
    using (var offline = new OptiPatcherReleaseService(Path.Combine(root, "cache"), new HttpClient(new OfflineHandler())))
        Require((await offline.EnsureLatestAsync()).State == UpdateState.OfflineCache, "offline cache is distinct from latest-release confirmation");
    fake.Generation++;
    var replacement = await service.EnsureLatestAsync();
    Require(replacement.State == UpdateState.Downloaded && replacement.Package!.Release.Version == first.Package.Release.Version
        && replacement.Package.Release.AssetId != first.Package.Release.AssetId, "same-tag replacement asset triggers a new verified download");
    var current = replacement.Package!;
    await File.WriteAllTextAsync(Path.Combine(current.Directory, "foreign.asi"), "not executable");
    Require(await service.LoadCachedAsync() is null, "extra cached plugin invalidates opaque package");
    var recovered = await service.EnsureLatestAsync();
    Require(recovered.State == UpdateState.Downloaded && recovered.Package is not null, "damaged cache is isolated and recovered without overwriting prior data");
    var raw = Path.Combine(Path.GetDirectoryName(recovered.Package!.Directory)!, "release.asi");
    await File.AppendAllTextAsync(raw, "tampering");
    Require(await service.LoadCachedAsync() is null, "cached ASI size and digest are rechecked");
    Require((await service.EnsureLatestAsync()).State == UpdateState.Downloaded, "tampered ASI is replaced by authenticated inert data");
    await Reject(() => OptiPatcherReleaseService.ValidatePackageAsync(current with { SupportedLayout = true }), "caller cannot forge support for a future recipe");
    var forgedDirectory = Path.Combine(root, "forged");
    Directory.CreateDirectory(forgedDirectory);
    await File.WriteAllTextAsync(Path.Combine(forgedDirectory, "OptiPatcher.asi"), "inert");
    await File.WriteAllTextAsync(Path.Combine(forgedDirectory, "LICENSE"), "fake licence");
    var forged = new OptiPatcherPackage(rolling, forgedDirectory, OptiPatcherReleaseService.ReviewedFiles(rolling)!, true, []);
    await Reject(() => OptiPatcherReleaseService.ValidatePackageAsync(forged), "caller cannot spoof a reviewed manifest over unreviewed file bytes");
    await Reject(() => OptiPatcherReleaseService.ValidatePackageAsync(forged with { Files = [] }), "missing payload inventory rejected");
    await Reject(() => OptiPatcherReleaseService.ValidatePackageAsync(forged with { Files = [new("../OptiPatcher.asi", 120320, rolling.Sha256), new("LICENSE", 1067, OptiPatcherReleaseService.LicenseSha256)] }), "forged file traversal never crosses the package boundary");
    var cancel = new CancellationTokenSource(); cancel.Cancel();
    var canceled = false;
    try { await service.EnsureLatestAsync(cancellationToken: cancel.Token); }
    catch (OperationCanceledException) { canceled = true; }
    Require(canceled, "explicit cancellation propagates");
    using (var redirected = new OptiPatcherReleaseService(Path.Combine(root, "redirected"), new HttpClient(new RedirectHandler())))
        Require((await redirected.EnsureLatestAsync()).State == UpdateState.Failed, "foreign redirect is blocked before downloading anything");
    using (var huge = new OptiPatcherReleaseService(Path.Combine(root, "huge-metadata"), new HttpClient(new OversizedMetadataHandler())))
        Require((await huge.EnsureLatestAsync()).State == UpdateState.Failed, "release metadata has a bounded read limit");
    for (var mode = 0; mode < 3; mode++)
    {
        using var malformed = new OptiPatcherReleaseService(Path.Combine(root, "broken-" + mode), new HttpClient(new BrokenDownloadHandler(mode)));
        Require((await malformed.EnsureLatestAsync()).State == UpdateState.Failed, "download framing/length limit " + mode);
    }
    var downloadingRoot = Path.Combine(root, "cancel-download");
    using (var downloading = new OptiPatcherReleaseService(downloadingRoot, new HttpClient(new SlowDownloadHandler())))
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var stopped = false;
        try { await downloading.EnsureLatestAsync(cancellationToken: stop.Token); }
        catch (OperationCanceledException) { stopped = true; }
        Require(stopped && !Directory.EnumerateDirectories(downloadingRoot, ".staging-*").Any(), "cancellation during download leaves no promoted or partial package");
    }
    fake.WrongDigest = true;
    fake.Generation++;
    Require((await service.EnsureLatestAsync()).State == UpdateState.Failed, "download digest mismatch is rejected");
    Require(!Directory.EnumerateDirectories(Path.Combine(root, "cache"), ".staging-*").Any(), "failed staging is safely cleaned within the dedicated cache");

    var game = Path.Combine(root, "synthetic-game"); Directory.CreateDirectory(game);
    var exe = Path.Combine(game, "FarFarWest-Win64-Shipping.exe");
    File.Copy(Environment.ProcessPath!, exe);
    GameScan Scan(string path, IReadOnlyList<CheckResult>? checks = null) => new(game, path, [], null, null, ModState.NotInstalled, null, checks ?? []) { Provider = ModProvider.OptiScaler };
    var match = OptiPatcherSupport.Assess(Scan(exe), "v0.42");
    Require(match.ExecutableRecognized && match.CanInstall, "exact reviewed executable is an x64 candidate");
    Require(match.Checks.Any(c => c.Code == "opti_patcher_version" && c.Level == CheckLevel.Warning), "recognized filename never certifies the current game build or runtime patch success");
    var ds2 = Path.Combine(game, "ds2.exe"); File.Copy(exe, ds2);
    Require(OptiPatcherSupport.Assess(Scan(ds2), "rolling").CanInstall && !OptiPatcherSupport.Assess(Scan(ds2), "v0.42").CanInstall, "catalog follows the exact reviewed plugin version");
    var generic = Path.Combine(game, "Game-Win64-Shipping.exe"); File.Copy(exe, generic);
    Require(!OptiPatcherSupport.Assess(Scan(generic)).ExecutableRecognized, "ambiguous generic UE executable is not accepted");
    var wrong = Path.Combine(game, "FarFarWest-Win64-Shipping-copy.exe"); File.Copy(exe, wrong);
    Require(!OptiPatcherSupport.Assess(Scan(wrong)).ExecutableRecognized, "filename substring is not accepted");
    Require(!OptiPatcherSupport.Assess(Scan(exe) with { Provider = ModProvider.Anr }).CanInstall, "addon cannot target ANR or SM86");
    Require(!OptiPatcherSupport.Assess(Scan(exe), "v0.99").CanInstall, "unknown plugin recipe cannot inherit the latest catalog");
    var patcherOptions = new ModOptions { Provider = ModProvider.OptiScaler, Engine = "OptiScaler", OptiPatcherEnabled = true, OptiSpoofing = "true" };
    Require(OptiScalerSupport.EvaluateOptions(null, patcherOptions, null).Any(check => check.Code == "opti_patcher_spoof" && check.Level == CheckLevel.Blocked),
        "forced spoofing is blocked immediately in UI-facing option checks");
    Require(!OptiScalerSupport.EvaluateOptions(null, patcherOptions with { OptiSpoofing = "auto" }, null).Any(check => check.Code == "opti_patcher_spoof" && check.Level == CheckLevel.Blocked),
        "automatic spoofing remains eligible for OptiPatcher's runtime decision");
    Require(OptiScalerSupport.EvaluateOptions(null, patcherOptions with { OptiSpoofing = "auto", OptiSharpness = "" }, null)
        .Any(check => check.Code == "opti_adv_invalid" && check.Level == CheckLevel.Blocked), "incomplete sharpness text produces a blocking check rather than a global parsing exception");
    Require(!OptiPatcherSupport.Assess(Scan(exe, [new("anticheat", CheckLevel.Blocked)])).CanInstall, "anti-cheat block is preserved");
    Require(!OptiPatcherSupport.Assess(Scan(Environment.ProcessPath!)).CanInstall, "outside-root executable is rejected");
    var online = Path.Combine(game, "ffxiv_dx11.exe"); File.Copy(exe, online);
    Require(!OptiPatcherSupport.Assess(Scan(online)).CanInstall, "known online-only title remains blocked even without an anti-cheat filename");
    await File.WriteAllTextAsync(exe, "not a PE file");
    Require(!OptiPatcherSupport.Assess(Scan(exe)).CanInstall, "recognized filename cannot hide a missing or invalid x64 PE");

    if (args.Contains("--live"))
    {
        using var live = new OptiPatcherReleaseService(Path.Combine(root, "live-official-data"));
        var result = await live.EnsureLatestAsync();
        Require(result.Package is { SupportedLayout: true }, "actual official ASI and licence match the reviewed recipe: " + result.Detail);
        await OptiPatcherReleaseService.ValidatePackageAsync(result.Package!);
        if (result.PendingRelease is not null)
        {
            Require(result.Package!.Release.Version == "v0.42" && result.PendingRelease.Sha256 != result.Package.Release.Sha256,
                "fresh cache selects the exact reviewed version while an unknown upstream ASI is pending");
            File.Delete(Path.Combine(root, "live-official-data", "usable.json"));
            using var offline = new OptiPatcherReleaseService(Path.Combine(root, "live-official-data"), new HttpClient(new OfflineHandler()));
            var restored = await offline.EnsureLatestAsync();
            Require(restored.State == UpdateState.OfflineCache && restored.Package?.Release == result.Package.Release
                && restored.PendingRelease == result.PendingRelease, "offline v0.8.0 orphaned reviewed ASI recovered without a pointer");
            var exact = await offline.LoadCachedForReleaseAsync(result.Package.Release);
            Require(exact?.Directory == restored.Package?.Directory, "exact recorded ASI and license remain available for repair");
        }
        Require((await live.LoadCachedAsync()) is { SupportedLayout: true, Files.Count: 2 }, "actual plugin cache validates offline without loading the ASI");
        Require((await live.EnsureLatestAsync()).State == UpdateState.UpToDate, "actual official latest asset identity is unchanged");
    }
    Console.WriteLine($"All {checks} OptiPatcher release/cache/catalog checks passed.");
}
finally
{
    var resolved = Path.GetFullPath(root);
    if (resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()) + "DLSSG-OptiPatcherTests-", StringComparison.OrdinalIgnoreCase)) Directory.Delete(resolved, true);
}

sealed class PackageHandler : HttpMessageHandler
{
    public int Generation { get; set; }
    public int LicenseRequests { get; private set; }
    public bool WrongDigest { get; set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var data = Encoding.UTF8.GetBytes("inert-unreviewed-ASI-data-" + Generation);
        if (request.RequestUri!.AbsolutePath.EndsWith("/latest", StringComparison.Ordinal))
        {
            var value = new
            {
                tag_name = "v99", id = 20, draft = false, prerelease = false, published_at = DateTimeOffset.UnixEpoch,
                html_url = OptiPatcherReleaseService.RepositoryUrl + "/releases/tag/v99",
                assets = new[] { new { id = 30 + Generation, name = "OptiPatcher_v99.asi", size = data.Length,
                    digest = "sha256:" + (WrongDigest ? new string('f', 64) : Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()),
                    browser_download_url = OptiPatcherReleaseService.RepositoryUrl + "/releases/download/v99/OptiPatcher_v99.asi" } }
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) });
        }
        if (request.RequestUri.Host == "raw.githubusercontent.com") LicenseRequests++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
    }
}
sealed class OfflineHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => throw new HttpRequestException("offline fixture");
}
sealed class RedirectHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri("https://example.com/OptiPatcher.asi");
        return Task.FromResult(response);
    }
}
sealed class OversizedMetadataHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 1024 * 1024 + 1)) });
}
sealed class BrokenDownloadHandler(int mode) : HttpMessageHandler
{
    public static HttpResponseMessage Metadata()
    {
        var data = Encoding.UTF8.GetBytes("inert-unreviewed-ASI-data-0");
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
        {
            tag_name = "v99", id = 20, draft = false, prerelease = false, published_at = DateTimeOffset.UnixEpoch,
            html_url = OptiPatcherReleaseService.RepositoryUrl + "/releases/tag/v99",
            assets = new[] { new { id = 30, name = "OptiPatcher_v99.asi", size = data.Length,
                digest = "sha256:" + Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(),
                browser_download_url = OptiPatcherReleaseService.RepositoryUrl + "/releases/download/v99/OptiPatcher_v99.asi" } }
        })) };
    }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.RequestUri!.AbsolutePath.EndsWith("/latest", StringComparison.Ordinal)) return Task.FromResult(Metadata());
        HttpContent content = mode switch
        {
            0 => new ByteArrayContent(new byte[2]),
            1 => new ByteArrayContent(new byte[2]),
            _ => new StreamContent(new MemoryStream(new byte[128]))
        };
        if (mode == 1) content.Headers.ContentLength = Encoding.UTF8.GetByteCount("inert-unreviewed-ASI-data-0");
        if (mode == 2) content.Headers.ContentLength = null;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }
}
sealed class SlowDownloadHandler : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.RequestUri!.AbsolutePath.EndsWith("/latest", StringComparison.Ordinal)) return BrokenDownloadHandler.Metadata();
        await Task.Delay(Timeout.Infinite, token);
        return new HttpResponseMessage(HttpStatusCode.OK);
    }
}
