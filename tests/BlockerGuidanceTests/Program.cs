using System.Net;
using System.Text;
using System.Text.Json;
using DlssgManager.Core;

int passed = 0;
void Require(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
    passed++;
}

var release = new ReleaseInfo("0.4.2", 1, 2, "mod.zip", "", 4, "", DateTimeOffset.UtcNow, "");
var verified = new ReleasePackage(release, "cache", [], true, []);
var scan = new GameScan("Game", "Game.exe", [], null, null, ModState.NotInstalled, null, []);
CheckResult Block(string code) => new(code, CheckLevel.Blocked);
IReadOnlyList<InstallBlocker> Explain(GameScan game, ReleasePackage? package, PackageIssue issue = PackageIssue.None, bool hw = true) =>
    InstallBlockerGuidance.Explain(game, game.Checks, package, issue, hw);

Require(InstallBlockerGuidance.Explain(null, [Block("package_ready")], null, PackageIssue.Unavailable, false).Count == 0,
    "No blockers for a game the user has not selected.");
foreach (var code in new[] { "driver_r580", "anticheat", "package_ready", "hags_configured" })
    Require(Explain(scan with { Checks = [new(code, CheckLevel.Warning)] }, verified).Count == 0, "A warning became a blocker.");
Require(Explain(scan, verified, PackageIssue.Unavailable).Count == 0, "A verified offline cache must remain usable.");
var packageFailures = new[] { (PackageIssue.Unavailable, "block_package_missing"), (PackageIssue.LocalAccess, "block_package_access"),
    (PackageIssue.Verification, "block_package_invalid") };
foreach (var (issue, title) in packageFailures)
{
    var blocker = Explain(scan with { Checks = [Block("package_ready")] }, null, issue).Single();
    Require(blocker.TitleKey == title && blocker.Action == BlockerAction.RetryPackage, "Missing package reason or action is incorrect.");
}
var unreviewed = Explain(scan with { Checks = [Block("package_layout"), Block("package_ready"), Block("game_closed")] },
    verified with { SupportedLayout = false });
Require(unreviewed.Count == 2 && unreviewed[0].Action == BlockerAction.CheckManager && unreviewed[0].FormatValue == release.Version
        && unreviewed.All(b => b.Action != BlockerAction.RetryPackage), "Unreviewed package produced duplicate or misleading retry.");
var multi = Explain(scan with { Checks = [Block("game_scan"), Block("game_dlssg"), Block("render_exe"), Block("anticheat"),
    Block("disk_space"), Block("target_readonly"), Block("proxy_conflict"), Block("unexpected_future_check")] }, verified);
Require(multi[0].TitleKey == "support_reason_anticheat" && multi.Any(b => b.Action == BlockerAction.Folder)
    && multi.Any(b => b.HelpKey == "block_disk") && multi.Any(b => b.HelpKey == "block_access") && multi.Any(b => b.HelpKey == "block_conflict"),
    "Critical or fourth/later blockers were hidden.");
Require(multi.All(b => b.TitleKey is not ("support_reason_no_runtime" or "support_reason_no_exe")), "Incomplete scan misreported missing game files.");
Require(multi.Any(b => b.HelpKey == "block_unknown" && b.Action == BlockerAction.Diagnostics), "Future blocker has no safe next step.");
Require(Explain(scan with { Checks = [Block("opti_patcher_missing"), Block("opti_patcher_recipe"), Block("opti_patcher_game")] }, verified).Count == 1,
    "Absent optional package must not assert unsupported game.");
Require(Explain(scan with { Checks = [Block("opti_adv_fsr4_gpu"), Block("opti_patcher_spoof")] }, verified)
    .All(b => b.Action == BlockerAction.Settings), "Invalid options should point to settings.");
Require(Explain(scan, verified, hw: false).Single().Action == BlockerAction.Hardware, "Unchecked hardware is a silent blocker.");

var upscalingOnly = scan with { TemporalUpscalerPath = "libxess.dll", Checks = [Block("game_dlssg")] };
Require(Explain(upscalingOnly, verified).Single().Action == BlockerAction.Recommend, "Alternative evidence should open the upscaling advisor.");
Require(Explain(upscalingOnly with { Checks = [Block("game_dlssg"), Block("anticheat")] }, verified)
    .All(b => b.Action != BlockerAction.Recommend), "A protected game must not invite alternative mod recommendations.");
Require(Explain(scan with { Checks = [Block("game_dlssg")] }, verified).Single().Action == BlockerAction.Folder,
    "No upscaling evidence must keep the original file guidance.");
Require(InstallBlockerGuidance.Explain(scan, [Block("opti_patcher_missing"), Block("opti_patcher_game")], verified, PackageIssue.None, true,
    pluginIssue: PackageIssue.Verification).Single().HelpKey == "block_package_invalid", "Corrupt optional plugin reported as missing.");
var cache = Path.Combine(Path.GetTempPath(), "dlssg-guidance-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(cache);
    var fileAsCache = Path.Combine(cache, "not-a-directory");
    await File.WriteAllTextAsync(fileAsCache, "test");
    using (var denyNetwork = new HttpClient(new Respond(_ => throw new InvalidOperationException("Unexpected network request."))))
    using (var wrongCache = new ReleaseService(fileAsCache, denyNetwork))
    {
        var result = await wrongCache.EnsureLatestAsync();
        Require(result.Issue == PackageIssue.LocalAccess && result.Package is null, "Unreadable cache misreported as download failure.");
    }
    const string version = "0.4.2";
    const string assetName = "dlssg-release-0.4.2-x64.zip";
    var source = ReleaseService.RepositoryUrl;
    var manifest = new
    {
        id = 100, draft = false, prerelease = false, tag_name = version, published_at = DateTimeOffset.UtcNow,
        html_url = source + "/releases/tag/" + version,
        assets = new[] { new { id = 200, name = assetName, size = 4, digest = "sha256:" + new string('a', 64),
            browser_download_url = source + "/releases/download/" + version + "/" + assetName } }
    };
    using (var badDigest = new HttpClient(new Respond(request => new(HttpStatusCode.OK)
           { Content = request.RequestUri!.AbsoluteUri == ReleaseService.LatestReleaseUrl
               ? new StringContent(JsonSerializer.Serialize(manifest)) : new ByteArrayContent([1, 2, 3, 4]) })))
    using (var updater = new ReleaseService(Path.Combine(cache, "hash"), badDigest))
    {
        var result = await updater.EnsureLatestAsync();
        Require(result.State == UpdateState.Failed && result.Issue == PackageIssue.Verification
            && result.Detail.Contains("SHA-256") && result.Package is null, "Incorrect SHA-256 must explain rejection as a verification failure.");
    }
    var latest = ManagerUpdateService.LatestReleaseUrl;
    string Metadata(string tag, bool draft = false) => JsonSerializer.Serialize(new
    {
        draft, prerelease = false, tag_name = tag, html_url = $"https://github.com/{ManagerUpdateService.Repository}/releases/tag/{tag}", assets = Array.Empty<object>()
    });
    foreach (var (body, status, isCurrent) in new[] { (Metadata("v0.7.0"), HttpStatusCode.OK, true),
        (Metadata("v0.6.0"), HttpStatusCode.OK, true), (Metadata("v0.8.0"), HttpStatusCode.OK, false),
        (Metadata("v0.7.0", true), HttpStatusCode.OK, false), ("{}", HttpStatusCode.NotFound, false), ("bad metadata", HttpStatusCode.OK, false) })
    {
        using var http = new HttpClient(new Respond(request =>
        {
            Require(request.RequestUri!.AbsoluteUri == latest, "Manager check used wrong URL.");
            return new(status) { Content = new StringContent(body) };
        }));
        using var updater = new ManagerUpdateService(cache, http);
        var decision = await updater.CheckStatusAsync("0.7.0");
        Require(decision.IsCurrent == isCurrent && decision.Available is null, "Incorrect no-offer status.");
    }
    foreach (var provider in Enum.GetValues<ModProvider>())
    {
        foreach (bool offline in new[] { true, false })
        {
            using var http = new HttpClient(new Respond(_ => offline ? throw new HttpRequestException("offline")
                : new(HttpStatusCode.OK) { Content = new StringContent("invalid metadata", Encoding.UTF8, "application/json") }));
            var providerCache = Path.Combine(cache, provider.ToString());
            using var sm86 = new ReleaseService(providerCache, http);
            using var anr = new AnrReleaseService(providerCache, http);
            using var opti = new OptiScalerReleaseService(providerCache, http);
            var outcome = provider switch { ModProvider.Sm86 => await sm86.EnsureLatestAsync(), ModProvider.Anr => await anr.EnsureLatestAsync(),
                _ => await opti.EnsureLatestAsync() };
            Require(outcome.State == UpdateState.Failed && outcome.Package is null &&
                outcome.Issue == (offline ? PackageIssue.Unavailable : PackageIssue.Verification), "Wrong package failure category: " + provider);
        }
    }
}
finally { if (Directory.Exists(cache)) Directory.Delete(cache, true); }
Console.WriteLine($"{passed} actionable blocker checks passed.");

sealed class Respond(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var response = respond(request);
        response.RequestMessage = request;
        return Task.FromResult(response);
    }
}
