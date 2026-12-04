using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DlssgManager.Core;

public sealed record OptiPatcherPackage(ReleaseInfo Release, string Directory, IReadOnlyList<PackageFile> Files,
    bool SupportedLayout, IReadOnlyList<CheckResult> Checks) : IReleasePayload;
public sealed record OptiPatcherUpdateResult(UpdateState State, OptiPatcherPackage? Package, string Detail = "")
{
    public PackageIssue Issue { get; init; }
    public ReleaseInfo? PendingRelease { get; init; }
}

/// <summary>Downloads reviewed ASI files as inert data. No plugin, script, game or installer is executed.</summary>
public sealed class OptiPatcherReleaseService : IDisposable
{
    public const string RepositoryUrl = "https://github.com/optiscaler/OptiPatcher";
    public const string LatestReleaseUrl = "https://api.github.com/repos/optiscaler/OptiPatcher/releases/latest";
    public const string ReviewedRollingCommit = "a8a75e092db9ca54abe72a8e94efa5a2eb9529fa";
    public const string ReviewedRollingBuildDate = "2026-11-29";
    public const string ReviewedVersionedCommit = "5ec46fc7a1ac1aad0ac0aa8dcf71065ce43950fc";
    public const string ReviewedRollingSha256 = "6ec03313f1e2bcc92ea8b83360636076269101e3eaf379548318aaca22e6000f";
    public const string ReviewedVersionedSha256 = "2a6e033aeda72d63281889480b2380da830530cf6e1e448e2056d451ade75f1b";
    public const string LicenseSha256 = "886806761aff7c3ad36c23b7eabbf46860039c277cba25dda49232ca4e84d05b";
    public const long LicenseSize = 1067;
    public const long MaximumAssetBytes = 8 * 1024 * 1024;
    private const int MaximumMetadataBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private static readonly HashSet<string> TrustedHosts = new(StringComparer.OrdinalIgnoreCase)
    { "github.com", "api.github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com", "github-releases.githubusercontent.com", "raw.githubusercontent.com" };
    private readonly string _cacheRoot;
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private bool _disposed;
    private sealed record CacheState(ReleaseInfo Release, string PackageKey);

    public OptiPatcherReleaseService(string cacheRoot, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheRoot);
        _cacheRoot = Path.GetFullPath(cacheRoot);
        _ownsClient = httpClient is null;
        _client = httpClient ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<OptiPatcherUpdateResult> EnsureLatestAsync(IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            progress?.Report(new("checking_update"));
            var result = await CreateCache(cancellationToken).RefreshAsync(
                () => ReadLatestAsync(cancellationToken),
                (release, pointer) => DownloadPackageAsync(release, pointer, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
            return new(result.State, result.Package, result.Detail) { Issue = result.Issue, PendingRelease = result.PendingRelease };
        }
        finally { _operationLock.Release(); }
    }

    private VerifiedReleaseCache<OptiPatcherPackage> CreateCache(CancellationToken cancellationToken)
        => new(_cacheRoot, ReviewedReleaseAssets.OptiPatcher,
            pointer => ReadPointerAsync(Path.Combine(_cacheRoot, pointer), cancellationToken),
            release => LoadCachedForReleaseAsync(release, cancellationToken));

    private async Task<ReleaseInfo> ReadLatestAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await SendTrustedAsync(new Uri(LatestReleaseUrl), timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return ParseLatestRelease(await ReadLimitedAsync(response.Content, MaximumMetadataBytes, timeout.Token).ConfigureAwait(false));
    }

    private async Task<OptiPatcherPackage> DownloadPackageAsync(ReleaseInfo release, string pointer, IProgress<OperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        string? stage = null;
        try
        {
            EnsureDirectory(_cacheRoot);
            stage = Path.Combine(_cacheRoot, ".staging-" + Guid.NewGuid().ToString("N"));
            EnsureDirectory(stage);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                await DownloadAsync(new Uri(release.DownloadUrl), Path.Combine(stage, "release.asi"), release.Size,
                    release.Sha256, timeout.Token).ConfigureAwait(false);
                var packageDirectory = Path.Combine(stage, "package");
                EnsureDirectory(packageDirectory);
                if (TryGetReviewedRecipe(release, out var recipe))
                {
                    File.Copy(Path.Combine(stage, "release.asi"), Path.Combine(packageDirectory, "OptiPatcher.asi"));
                    await DownloadAsync(new Uri($"https://raw.githubusercontent.com/optiscaler/OptiPatcher/{recipe.Commit}/LICENSE"),
                        Path.Combine(packageDirectory, "LICENSE"), LicenseSize, LicenseSha256, timeout.Token).ConfigureAwait(false);
                }
                progress?.Report(new("verifying_package", null, "OptiPatcher " + release.Version));
                var package = await ValidatePackageAsync(packageDirectory, release, cancellationToken).ConfigureAwait(false);
                var key = $"{release.ReleaseId}-{release.AssetId}-{release.Sha256[..16].ToLowerInvariant()}-{Guid.NewGuid():N}";
                if (pointer == "usable.json" && !package.SupportedLayout) throw new InvalidDataException("The fallback package did not pass its recipe checks.");
                var json = JsonSerializer.Serialize(new CacheState(release, key), JsonOptions);
                await VerifiedCacheFiles.WriteAsync(Path.Combine(stage, "cache-state.json"), json, cancellationToken).ConfigureAwait(false);
                var packages = Path.Combine(_cacheRoot, "packages");
                EnsureDirectory(packages);
                var destination = Path.Combine(packages, key);
                RejectAncestors(destination);
                Directory.Move(stage, destination);
                stage = null;
                await VerifiedCacheFiles.WriteAsync(Path.Combine(_cacheRoot, pointer), json, cancellationToken).ConfigureAwait(false);
                progress?.Report(new("download_complete", 100, release.Version));
                return package with { Directory = Path.Combine(destination, "package") };
            }
        }
        finally { if (stage is not null) DeleteOwnStage(stage); }
    }

    public Task<OptiPatcherPackage?> LoadCachedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return CreateCache(cancellationToken).LoadAsync();
    }

    private async Task<OptiPatcherPackage?> ReadPointerAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var state = await VerifiedCacheFiles.ReadAsync<CacheState>(path, JsonOptions, cancellationToken).ConfigureAwait(false);
            return await ValidateCacheAsync(state, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error) when (VerifiedCacheFiles.IsDataError(error)) { return null; }
    }

    public async Task<OptiPatcherPackage?> LoadCachedForReleaseAsync(ReleaseInfo release, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            if (release.ReleaseId <= 0 || release.AssetId <= 0 || release.Sha256 is null
                || !Regex.IsMatch(release.Sha256, @"\A[a-fA-F0-9]{64}\z")) return null;
            ValidateRelease(release);
            var packages = Path.Combine(_cacheRoot, "packages");
            VerifiedCacheFiles.CheckPath(packages);
            if (!Directory.Exists(packages)) return null;
            foreach (var directory in Directory.EnumerateDirectories(packages, VerifiedCacheFiles.Key(release) + "-*"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var item = await ValidateCacheAsync(new(release, Path.GetFileName(directory)), cancellationToken).ConfigureAwait(false);
                    if (item is not null) return item;
                }
                catch (Exception error) when (error is not OperationCanceledException && VerifiedCacheFiles.IsDataError(error)) { }
            }
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error) when (VerifiedCacheFiles.IsDataError(error)) { return null; }
    }

    private async Task<OptiPatcherPackage?> ValidateCacheAsync(CacheState? state, CancellationToken cancellationToken)
    {
        if (state?.Release is null || state.PackageKey is null ||
            !Regex.IsMatch(state.PackageKey, @"^\d+-\d+-[a-f0-9]{16}-[a-f0-9]{32}$", RegexOptions.CultureInvariant)) return null;
        ValidateRelease(state.Release);
        var prefix = $"{state.Release.ReleaseId}-{state.Release.AssetId}-{state.Release.Sha256[..16].ToLowerInvariant()}-";
        if (!state.PackageKey.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var container = Path.Combine(_cacheRoot, "packages", state.PackageKey);
        RejectAncestors(container);
        await VerifyFileAsync(Path.Combine(container, "release.asi"), state.Release.Size, state.Release.Sha256, cancellationToken).ConfigureAwait(false);
        return await ValidatePackageAsync(Path.Combine(container, "package"), state.Release, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OptiPatcherPackage> ValidatePackageAsync(string directory, ReleaseInfo release, CancellationToken cancellationToken = default)
    {
        ValidateRelease(release);
        RejectAncestors(directory);
        if (!Directory.Exists(directory)) throw new InvalidDataException("The OptiPatcher package directory is missing.");
        var supported = TryGetReviewedRecipe(release, out var recipe);
        var files = new List<PackageFile>();
        foreach (var path in EnumerateFlatFiles(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            files.Add(new(Path.GetFileName(path), new FileInfo(path).Length, await HashAsync(path, cancellationToken).ConfigureAwait(false)));
        }
        if (supported)
        {
            var package = new OptiPatcherPackage(release, Path.GetFullPath(directory), files, true, []);
            await ValidatePackageAsync(package, cancellationToken).ConfigureAwait(false);
        }
        else if (files.Count != 0) throw new InvalidDataException("An unreviewed OptiPatcher download must remain opaque.");
        return new(release, Path.GetFullPath(directory), files, supported,
            [new("opti_patcher_package_integrity", supported ? CheckLevel.Pass : CheckLevel.Info, release.Sha256),
             new("opti_patcher_package_layout", supported ? CheckLevel.Pass : CheckLevel.Blocked,
                 supported ? release.Version + " · " + recipe.Commit : release.Version)]);
    }

    /// <summary>Installation boundary: ignores caller-supplied support flags unless both exact reviewed payload hashes revalidate.</summary>
    public static async Task ValidatePackageAsync(OptiPatcherPackage package, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ValidateRelease(package.Release);
        if (!package.SupportedLayout || !TryGetReviewedRecipe(package.Release, out var recipe))
            throw new InvalidDataException("This OptiPatcher release has not been reviewed for installation.");
        RejectAncestors(package.Directory);
        var paths = EnumerateFlatFiles(package.Directory).ToArray();
        if (paths.Length != 2 || package.Files is null || package.Files.Count != 2 ||
            package.Files.Any(file => file is null || file.Path is null || file.Sha256 is null) ||
            package.Files.Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 2)
            throw new InvalidDataException("The OptiPatcher package must contain exactly its reviewed plugin and licence.");
        foreach (var (name, size, hash) in new[] { ("OptiPatcher.asi", recipe.Size, recipe.Sha256), ("LICENSE", LicenseSize, LicenseSha256) })
        {
            var declared = package.Files.SingleOrDefault(f => f.Path.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (declared is null || declared.Size != size || !declared.Sha256.Equals(hash, StringComparison.OrdinalIgnoreCase)
                || !paths.Any(p => Path.GetFileName(p).Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("The OptiPatcher file inventory does not match the reviewed recipe.");
            await VerifyFileAsync(Path.Combine(package.Directory, name), size, hash, cancellationToken).ConfigureAwait(false);
        }
        if (!DetectionPe.Read(Path.Combine(package.Directory, "OptiPatcher.asi")).X64)
            throw new InvalidDataException("The reviewed OptiPatcher plugin must be an x64 PE file.");
    }

    public static ReleaseInfo ParseLatestRelease(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Only published non-prerelease OptiPatcher releases are accepted.");
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var assets = root.GetProperty("assets").EnumerateArray().Where(a =>
            Regex.IsMatch(a.GetProperty("name").GetString() ?? "", @"^OptiPatcher(?:_v[0-9]+(?:\.[0-9]+)*)?\.asi$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray();
        if (assets.Length != 1) throw new InvalidDataException("Expected exactly one official OptiPatcher ASI asset.");
        var asset = assets[0];
        var digest = asset.GetProperty("digest").GetString() ?? "";
        if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The official ASI asset has no SHA-256 digest.");
        var release = new ReleaseInfo(tag, root.GetProperty("id").GetInt64(), asset.GetProperty("id").GetInt64(),
            asset.GetProperty("name").GetString()!, asset.GetProperty("browser_download_url").GetString()!, asset.GetProperty("size").GetInt64(),
            digest[7..].ToLowerInvariant(), root.GetProperty("published_at").GetDateTimeOffset(), root.GetProperty("html_url").GetString()!);
        ValidateRelease(release);
        return release;
    }

    public static string? ReviewedSourceCommit(string version) => version switch
    { "rolling" => ReviewedRollingCommit, "v0.42" => ReviewedVersionedCommit, _ => null };

    /// <summary>Exact immutable payload identities retained for install records and offline recovery.</summary>
    public static IReadOnlyList<PackageFile>? ReviewedFiles(ReleaseInfo release)
    {
        try
        {
            ValidateRelease(release);
            return TryGetReviewedRecipe(release, out var recipe)
                ? [new("OptiPatcher.asi", recipe.Size, recipe.Sha256), new("LICENSE", LicenseSize, LicenseSha256)] : null;
        }
        catch (Exception error) when (IsDataError(error)) { return null; }
    }

    private sealed record Recipe(long Size, string Sha256, string Commit);
    private static bool TryGetReviewedRecipe(ReleaseInfo release, out Recipe recipe)
    {
        recipe = release.Version switch
        {
            "rolling" when release.AssetName == "OptiPatcher.asi" => new(120320, ReviewedRollingSha256, ReviewedRollingCommit),
            "v0.42" when release.AssetName == "OptiPatcher_v0.42.asi" => new(107520, ReviewedVersionedSha256, ReviewedVersionedCommit),
            _ => new(0, "", "")
        };
        return recipe.Size > 0 && release.Size == recipe.Size && release.Sha256.Equals(recipe.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateRelease(ReleaseInfo release)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (release.ReleaseId <= 0 || release.AssetId <= 0 || release.Size is <= 0 or > MaximumAssetBytes
            || !Regex.IsMatch(release.Version ?? "", @"^[A-Za-z0-9][A-Za-z0-9._-]{0,80}$", RegexOptions.CultureInvariant)
            || !Regex.IsMatch(release.AssetName ?? "", @"^OptiPatcher(?:_v[0-9]+(?:\.[0-9]+)*)?\.asi$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || !Regex.IsMatch(release.Sha256 ?? "", "^[a-fA-F0-9]{64}$", RegexOptions.CultureInvariant))
            throw new InvalidDataException("Invalid OptiPatcher release identity.");
        var expectedDownload = RepositoryUrl + "/releases/download/" + release.Version + "/" + release.AssetName;
        var expectedRelease = RepositoryUrl + "/releases/tag/" + release.Version;
        if (!string.Equals(release.DownloadUrl, expectedDownload, StringComparison.Ordinal)
            || !string.Equals(release.ReleaseUrl, expectedRelease, StringComparison.Ordinal))
            throw new InvalidDataException("Only exact official OptiPatcher release URLs are accepted.");
    }

    private async Task DownloadAsync(Uri url, string path, long expectedSize, string sha256, CancellationToken token)
    {
        RejectAncestors(path);
        using var response = await SendTrustedAsync(url, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is { } length && length != expectedSize)
            throw new InvalidDataException("The OptiPatcher download length differs from its manifest.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, true))
        {
            var buffer = new byte[64 * 1024];
            long total = 0;
            int count;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                total += count;
                if (total > expectedSize) throw new InvalidDataException("The OptiPatcher download exceeds its manifest size.");
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            if (total != expectedSize) throw new InvalidDataException("The OptiPatcher download is incomplete.");
        }
        await VerifyFileAsync(path, expectedSize, sha256, token).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendTrustedAsync(Uri initial, CancellationToken token)
    {
        var target = initial;
        for (var redirects = 0; redirects < 6; redirects++)
        {
            if (target.Scheme != Uri.UriSchemeHttps || !TrustedHosts.Contains(target.Host) || !string.IsNullOrEmpty(target.UserInfo) || !target.IsDefaultPort)
                throw new InvalidDataException("Untrusted OptiPatcher download redirect.");
            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            request.Headers.UserAgent.ParseAdd("DLSSG-Mod-Manager/OptiPatcher");
            var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                return response;
            var location = response.Headers.Location;
            response.Dispose();
            if (location is null) throw new InvalidDataException("The download redirect has no destination.");
            target = location.IsAbsoluteUri ? location : new Uri(target, location);
        }
        throw new InvalidDataException("Too many OptiPatcher download redirects.");
    }

    private static async Task<string> ReadLimitedAsync(HttpContent content, int maximum, CancellationToken token)
    {
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var result = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (result.Length + read > maximum) throw new InvalidDataException("OptiPatcher release metadata exceeds accepted limits.");
            await result.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
        }
        return System.Text.Encoding.UTF8.GetString(result.ToArray());
    }

    private static async Task VerifyFileAsync(string path, long size, string hash, CancellationToken token)
    {
        RejectAncestors(path);
        if (!File.Exists(path) || new FileInfo(path).Length != size || !(await HashAsync(path, token).ConfigureAwait(false)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("An OptiPatcher file failed its reviewed size or SHA-256 check.");
    }
    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)).ToLowerInvariant();
    }
    private static IEnumerable<string> EnumerateFlatFiles(string directory)
    {
        RejectAncestors(directory);
        if (!Directory.Exists(directory)) throw new InvalidDataException("Missing OptiPatcher package directory.");
        var entries = Directory.EnumerateFileSystemEntries(directory).Take(4).ToArray();
        if (entries.Length > 2) throw new InvalidDataException("Unexpected OptiPatcher package contents.");
        foreach (var path in entries)
        {
            RejectAncestors(path);
            if (Directory.Exists(path)) throw new InvalidDataException("OptiPatcher packages cannot contain extra directories.");
            yield return path;
        }
    }
    private static void EnsureDirectory(string path) { RejectAncestors(path); Directory.CreateDirectory(path); RejectAncestors(path); }
    private static void RejectAncestors(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if (File.Exists(current) || Directory.Exists(current))
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("OptiPatcher paths cannot contain links or reparse points.");
    }
    private void DeleteOwnStage(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            if (Path.GetDirectoryName(full) != _cacheRoot || !Regex.IsMatch(Path.GetFileName(full), @"^\.staging-[a-f0-9]{32}$")) return;
            RejectAncestors(full);
            if (!Directory.Exists(full)) return;
            foreach (var child in Directory.EnumerateFileSystemEntries(full))
            {
                RejectAncestors(child);
                if (Directory.Exists(child)) _ = EnumerateFlatFiles(child).ToArray();
            }
            Directory.Delete(full, true);
        }
        catch (Exception error) when (IsDataError(error)) { }
    }
    private static bool IsDataError(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException or HttpRequestException
        or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or OverflowException or BadImageFormatException or OperationCanceledException;
    public void Dispose() { if (_disposed) return; _disposed = true; if (_ownsClient) _client.Dispose(); _operationLock.Dispose(); }
}
