namespace DlssgManager.Core;

public sealed record OptiPatcherAssessment(bool ExecutableRecognized, string? GameName, IReadOnlyList<CheckResult> Checks)
{
    public bool CanInstall => ExecutableRecognized && Checks.All(check => check.Level != CheckLevel.Blocked);
}

/// <summary>Static candidate checks only. An exact filename does not prove a game's current code patterns or gameplay.</summary>
public static class OptiPatcherSupport
{
    public static OptiPatcherAssessment Assess(GameScan scan, string reviewedVersion = "rolling")
    {
        ArgumentNullException.ThrowIfNull(scan);
        var checks = new List<CheckResult>
        {
            new("opti_patcher_provider", scan.Provider == ModProvider.OptiScaler ? CheckLevel.Pass : CheckLevel.Blocked),
            new("opti_patcher_recipe", OptiPatcherReleaseService.ReviewedSourceCommit(reviewedVersion) is not null ? CheckLevel.Pass : CheckLevel.Blocked,
                reviewedVersion)
        };
        var filename = scan.RenderingExe is null ? "" : Path.GetFileName(scan.RenderingExe);
        var recognized = OptiPatcherCatalog.Contains(filename, reviewedVersion);
        checks.Add(new("opti_patcher_game", recognized ? CheckLevel.Pass : CheckLevel.Blocked, filename));
        var validExe = false;
        if (scan.RenderingExe is { } exe)
        {
            try
            {
                validExe = DetectionPaths.IsWithin(exe, scan.Root) && !DetectionPaths.HasReparsePoint(exe, scan.Root)
                    && File.Exists(exe) && DetectionPe.Read(exe).X64;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException) { }
        }
        checks.Add(new("opti_patcher_executable", validExe ? CheckLevel.Pass : CheckLevel.Blocked));
        var blockers = scan.Checks.Where(check => check.Level == CheckLevel.Blocked).ToArray();
        checks.Add(new("opti_patcher_prechecks", blockers.Length == 0 ? CheckLevel.Pass : CheckLevel.Blocked,
            string.Join(", ", blockers.Select(check => check.Code))));
        // The upstream catalog includes this online-only MMO. It is not an offline test candidate.
        if (filename.Equals("ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase))
            checks.Add(new("opti_patcher_online", CheckLevel.Blocked));
        if (recognized)
            checks.Add(new("opti_patcher_version", CheckLevel.Warning,
                reviewedVersion + " · " + OptiPatcherReleaseService.ReviewedSourceCommit(reviewedVersion)));
        return new(recognized, recognized ? Path.GetFileNameWithoutExtension(filename) : null, checks);
    }
}
