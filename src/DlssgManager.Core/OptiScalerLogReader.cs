using System.Text;
using System.Text.RegularExpressions;

namespace DlssgManager.Core;

/// <summary>Bounded, read-only diagnostics for the final OptiScaler log session. Loading never proves rendered or generated frames.</summary>
public static class OptiScalerLogReader
{
    private const long MaximumLogBytes = 8L * 1024 * 1024;
    private const int MaximumLineBytes = 128 * 1024;
    private static readonly Regex Line = new(@"^(?:\[\d{2}:\d{2}:\d{2}\.\d{3,6}\]\s+\[([TDIWEFC])\]\s+|\d{2}:\d{2}:\d{2}\.\d{3,6}\t([TDIWEFC])\t)(.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex Header = new(@"^OptiScaler v\d+\.\d+[^\r\n]* loaded$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static LogVerification ReadLatest(string renderingDirectory, string? exeName = null)
    {
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(renderingDirectory));
            if (exeName is not null && Path.IsPathRooted(exeName) && !string.Equals(Path.GetDirectoryName(Path.GetFullPath(exeName)), root, StringComparison.OrdinalIgnoreCase)) return Missing();
            var path = Path.Combine(root, "OptiScaler.log");
            if (!File.Exists(path) || DetectionPaths.HasReparsePoint(path, root)) return Missing();
            return Read(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return Missing(); }
    }

    public static LogVerification Read(string logPath)
    {
        bool loaded = false, partial = false;
        bool patcherLoaded = false, patcherPatched = false, lastAsiWasPatcher = false, patcherSessionError = false;
        var errors = new List<string>();
        try
        {
            if ((File.GetAttributes(logPath) & FileAttributes.ReparsePoint) != 0) return Missing();
            var initialTimestamp = File.GetLastWriteTimeUtc(logPath);
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var initialLength = stream.Length;
            long remaining = stream.Length;
            bool skipFirst = false;
            if (remaining > MaximumLogBytes)
            {
                long start = remaining - MaximumLogBytes;
                stream.Position = start - 1;
                skipFirst = stream.ReadByte() != '\n';
                stream.Position = start;
                remaining -= start;
                partial = true;
            }
            var buffer = new byte[8192];
            var bytes = new byte[MaximumLineBytes];
            int used = 0;
            bool oversized = false;
            while (remaining > 0)
            {
                int read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (read == 0) { partial = true; break; }
                remaining -= read;
                for (int i = 0; i < read; i++)
                {
                    if (buffer[i] != '\n')
                    {
                        if (!skipFirst && !oversized)
                        {
                            if (used < bytes.Length) bytes[used++] = buffer[i];
                            else
                            {
                                oversized = true; used = 0; loaded = false; partial = true; errors.Clear();
                                patcherLoaded = patcherPatched = lastAsiWasPatcher = false;
                                patcherSessionError = true;
                            }
                        }
                        continue;
                    }
                    if (!skipFirst && !oversized)
                    {
                        var text = Encoding.UTF8.GetString(bytes, 0, used).TrimEnd('\r').TrimStart('\uFEFF');
                        var match = Line.Match(text);
                        if (match.Success)
                        {
                            string message = match.Groups[3].Value;
                            var level = (match.Groups[1].Value + match.Groups[2].Value).ToUpperInvariant();
                            if (Header.IsMatch(message))
                            {
                                loaded = true; partial = false; errors.Clear();
                                patcherLoaded = patcherPatched = lastAsiWasPatcher = false;
                                patcherSessionError = level is "E" or "C" or "F";
                            }
                            else if (loaded && level is "E" or "C" or "F")
                            {
                                if (errors.Count == 100) errors.RemoveAt(0);
                                errors.Add(message);
                                patcherPatched = false;
                                patcherSessionError = true;
                                lastAsiWasPatcher = false;
                            }
                            else if (loaded)
                            {
                                // The reviewed loader prints Loaded:<path> immediately before calling that ASI's
                                // PatchResult(). Its generic success message is attributable only to the last ASI.
                                var loadPrefix = message.StartsWith("Loaded: ", StringComparison.Ordinal) ? 8
                                    : message.StartsWith("Loaded late: ", StringComparison.Ordinal) ? 13 : 0;
                                if (loadPrefix != 0)
                                {
                                    var name = message[loadPrefix..].Replace('\\', '/');
                                    name = name[(name.LastIndexOf('/') + 1)..];
                                    if (name.EndsWith(".asi", StringComparison.OrdinalIgnoreCase))
                                    {
                                        lastAsiWasPatcher = loadPrefix == 8 && level == "I" && name.Equals("OptiPatcher.asi", StringComparison.OrdinalIgnoreCase);
                                        patcherLoaded |= lastAsiWasPatcher;
                                    }
                                }
                                else if (level == "I" && message.Equals("Game patching is successful", StringComparison.Ordinal) &&
                                    lastAsiWasPatcher && !patcherSessionError)
                                {
                                    patcherPatched = true;
                                    lastAsiWasPatcher = false;
                                }
                            }
                        }
                    }
                    skipFirst = oversized = false;
                    used = 0;
                }
            }
            // An unfinished line may contain a new header or an error. Do not treat it as a complete session.
            if (used != 0 || oversized || skipFirst) partial = true;
            var timestamp = File.GetLastWriteTimeUtc(logPath);
            if (stream.Length != initialLength || timestamp != initialTimestamp) partial = true;
            return new(loaded, false, false, null, null, null, errors,
                partial ? "opti_log_partial" : errors.Count != 0 ? "opti_log_errors" : loaded ? "opti_log_loaded" : "opti_log_missing")
            {
                PartialLog = partial, LogPath = Path.GetFullPath(logPath), LogTimestamp = timestamp,
                OptiPatcherLoaded = patcherLoaded, OptiPatcherPatched = patcherPatched && !partial && !patcherSessionError
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return Missing(); }
    }

    private static LogVerification Missing() => new(false, false, false, null, null, null, [], "opti_log_missing");
}
