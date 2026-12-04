using CryptographicException = System.Security.Cryptography.CryptographicException;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpCompress.Common;

namespace DlssgManager.Core;

public interface IReleasePayload
{
    ReleaseInfo Release { get; }
    bool SupportedLayout { get; }
}

internal sealed record PackageRefresh<T>(UpdateState State, T? Package, string Detail = "",
    PackageIssue Issue = PackageIssue.None, ReleaseInfo? PendingRelease = null) where T : class, IReleasePayload;

// current.json records the last authenticated upstream asset, usable.json the last usable asset.
// Both are only hints: each provider verifies the archive and installed payload again before use.
internal sealed class VerifiedReleaseCache<T>(string root, IReadOnlyList<ReleaseInfo> known,
    Func<string, Task<T?>> readPointer, Func<ReleaseInfo, Task<T?>> readExact) where T : class, IReleasePayload
{
    internal async Task<PackageRefresh<T>> RefreshAsync(Func<Task<ReleaseInfo>> findLatest,
        Func<ReleaseInfo, string, Task<T>> download, CancellationToken token)
    {
        try
        {
            using var cacheLock = await VerifiedCacheFiles.LockAsync(root, token).ConfigureAwait(false);
            return await RefreshLockedAsync(findLatest, download, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (VerifiedCacheFiles.IsDataError(error))
        {
            var cached = await LoadAsync().ConfigureAwait(false);
            return new(UpdateState.Failed, cached, error.Message, UpdateResult.ClassifyFailure(error));
        }
    }

    private async Task<PackageRefresh<T>> RefreshLockedAsync(Func<Task<ReleaseInfo>> findLatest,
        Func<ReleaseInfo, string, Task<T>> download, CancellationToken token)
    {
        T? current = null, usable = null;
        ReleaseInfo? upstream = null;
        var state = UpdateState.UpToDate;
        var issue = PackageIssue.None;
        var detail = "";
        try
        {
            current = await readPointer("current.json").ConfigureAwait(false);
            if (current?.SupportedLayout == true) usable = current;
            upstream = await findLatest().ConfigureAwait(false);
            if (current is null || !ReleaseService.SameAsset(current.Release, upstream))
            {
                if (usable is not null)
                {
                    // Older managers only wrote current.json. Preserve that pointer before replacing it.
                    var pointer = Path.Combine(root, "current.json");
                    VerifiedCacheFiles.CheckPath(pointer);
                    if (new FileInfo(pointer).Length > 4 * 1024 * 1024) throw new InvalidDataException("Cache metadata is too large.");
                    var json = await File.ReadAllTextAsync(pointer, token).ConfigureAwait(false);
                    using var savedPointer = JsonDocument.Parse(json);
                    if (savedPointer.RootElement.TryGetProperty("Release", out var value) && value.Deserialize<ReleaseInfo>() == usable.Release)
                        await VerifiedCacheFiles.WriteAsync(Path.Combine(root, "usable.json"), json, token).ConfigureAwait(false);
                }
                current = await download(upstream, "current.json").ConfigureAwait(false);
                state = UpdateState.Downloaded;
            }
            if (current.SupportedLayout) return new(state, current);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (VerifiedCacheFiles.IsDataError(error))
        {
            issue = UpdateResult.ClassifyFailure(error);
            state = UpdateState.Failed;
            detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        }

        usable ??= await ReadUsableAsync(current).ConfigureAwait(false);
        // A fresh cache can obtain an exact previously reviewed asset even after upstream changes format.
        if (usable is null && issue != PackageIssue.LocalAccess && (upstream is not null || issue != PackageIssue.Unavailable)
            && (upstream is null || !ReleaseService.SameAsset(upstream, known[0])))
        {
            try
            {
                var pinned = await download(known[0], "usable.json").ConfigureAwait(false);
                if (pinned.SupportedLayout) usable = pinned;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error) when (VerifiedCacheFiles.IsDataError(error))
            {
                if (detail.Length == 0) detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
            }
        }
        var selected = usable ?? current;
        if (issue == PackageIssue.Unavailable && selected is not null) state = UpdateState.OfflineCache;
        var pending = upstream ?? current?.Release;
        if (usable is null || pending is null || ReleaseService.SameAsset(pending, usable.Release)) pending = null;
        return new(state, selected, detail, issue, pending);
    }

    internal async Task<T?> LoadAsync()
    {
        var current = await readPointer("current.json").ConfigureAwait(false);
        return current?.SupportedLayout == true ? current : await ReadUsableAsync(current).ConfigureAwait(false) ?? current;
    }

    private async Task<T?> ReadUsableAsync(T? current)
    {
        var saved = await readPointer("usable.json").ConfigureAwait(false);
        if (saved?.SupportedLayout == true) return saved;
        // v0.8.0 could overwrite the only pointer with an unknown release.
        foreach (var release in known)
        {
            if (current is not null && ReleaseService.SameAsset(release, current.Release)) continue;
            var recovered = await readExact(release).ConfigureAwait(false);
            if (recovered?.SupportedLayout == true) return recovered;
        }
        return null;
    }
}

internal static class VerifiedCacheFiles
{
    internal static string Key(ReleaseInfo release) => $"{release.ReleaseId}-{release.AssetId}-{release.Sha256[..16].ToLowerInvariant()}";

    // The OS releases the handle even if a process crashes. Each provider/ANR variant has its own cache.
    internal static async Task<FileStream> LockAsync(string root, CancellationToken token)
    {
        CheckPath(root);
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, ".refresh.lock");
        while (true)
        {
            token.ThrowIfCancellationRequested();
            CheckPath(path);
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) when ((error.HResult & 0xFFFF) is 32 or 33)
            { await Task.Delay(150, token).ConfigureAwait(false); }
        }
    }

    internal static void PromoteStage(string stage, string destination)
    {
        string? previous = null;
        if (Directory.Exists(destination))
        {
            CheckPath(destination);
            previous = destination + ".previous-" + Guid.NewGuid().ToString("N");
            Directory.Move(destination, previous);
        }
        try { Directory.Move(stage, destination); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A failed promotion must not leave current.json pointing at a directory
            // displaced by this operation. Keep all package bytes; do not retry a failed
            // filesystem operation or make an unverified staging directory current.
            if (previous is not null && !Directory.Exists(destination) && !File.Exists(destination))
            {
                try { CheckPath(previous); Directory.Move(previous, destination); }
                catch (Exception recovery) when (recovery is IOException or UnauthorizedAccessException)
                { throw new IOException("Cache promotion failed; the previous package was retained but could not be restored.", new AggregateException(error, recovery)); }
            }
            throw;
        }
    }

    internal static void CheckPath(string path)
    {
        for (string? p = Path.GetFullPath(path); p is not null; p = Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("A cache path contains a reparse point.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    internal static async Task WriteAsync(string path, string json, CancellationToken token)
    {
        CheckPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, ".state-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllTextAsync(temporary, json, token).ConfigureAwait(false);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static async Task<TState?> ReadAsync<TState>(string path, JsonSerializerOptions options, CancellationToken token)
    {
        CheckPath(path);
        if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) return default;
        return JsonSerializer.Deserialize<TState>(await File.ReadAllTextAsync(path, token).ConfigureAwait(false), options);
    }

    internal static bool IsDataError(Exception error) => error is IOException or HttpRequestException or UnauthorizedAccessException
        or InvalidDataException or OperationCanceledException or JsonException or CryptographicException or ArgumentException
        or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or SharpCompressException or NotSupportedException;

    internal static async Task<T?> FindRecordAsync<T>(string root, InstallationRecord record, IReadOnlyList<ReleaseInfo> known,
        Func<string, Task<T?>> readPointer, Func<ReleaseInfo, Task<T?>> readExact) where T : class, IReleasePayload
    {
        bool Matches(ReleaseInfo release) => release.ReleaseId == record.ReleaseId && release.AssetId == record.AssetId
            && release.Version == record.Version && string.Equals(release.Sha256, record.PackageSha256, StringComparison.OrdinalIgnoreCase);
        var pin = known.FirstOrDefault(Matches);
        if (pin is not null)
        {
            var package = await readExact(pin).ConfigureAwait(false);
            return package?.SupportedLayout == true ? package : null;
        }
        if (record.PackageSha256 is null || !Regex.IsMatch(record.PackageSha256, @"\A[a-fA-F0-9]{64}\z")
            || record.ReleaseId <= 0 || record.AssetId <= 0) return null;
        var key = $"{record.ReleaseId}-{record.AssetId}-{record.PackageSha256[..16].ToLowerInvariant()}";
        foreach (var path in new[] { Path.Combine(root, "packages", key, "cache-state.json"), Path.Combine(root, "current.json"), Path.Combine(root, "usable.json") })
        {
            var package = await readPointer(path).ConfigureAwait(false);
            if (package is { SupportedLayout: true } && Matches(package.Release)) return package;
        }
        return null;
    }
}
