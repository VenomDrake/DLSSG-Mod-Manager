namespace DlssgManager.Core;

// Official release identities used to recover older caches whose only pointer was overwritten.
// The first entry is also the immutable fallback for a fresh installation.
internal static class ReviewedReleaseAssets
{
    internal static readonly ReleaseInfo[] Sm86 =
    [
        Asset(ReleaseService.RepositoryUrl, "0.4.3", 468172995, 828482969, "dlssg-release-0.4.3-x64.zip", 145625189,
            "abc7ea3813d95558d6d46f5618145d35e413d897f61409e507e5ea951c009560", "2026-12-03T18:30:53Z"),
        Asset(ReleaseService.RepositoryUrl, "0.4.2", 444951680, 746027508, "dlssg-release-0.4.2-x64.zip", 89769758,
            "492bbd0c8429af27cf74dabcd51f733c56993d0e2ccf176c503c19ef090b2133", "2026-11-14T02:34:49Z"),
        Asset(ReleaseService.RepositoryUrl, "0.4.1", 425079654, 680613984, "dlssg-release-0.4.1-x64.zip", 88819934,
            "7230131637617ede9dc45c552244ddb814ae70098406e102fc254d52bcdb6e14", "2026-10-27T06:27:00Z")
    ];

    internal static readonly ReleaseInfo[] AnrFull =
    [
        Asset(AnrReleaseService.RepositoryUrl, "FG-V.B17", 445592370, 748785818, "anr-fg-V.B17-full.zip", 10785667,
            "91dbcfea1db82d58e5cf0ff9a38f3a3b583c70ed362caef4c247b5a368491b7c", "2026-11-14T21:17:21Z"),
        Asset(AnrReleaseService.RepositoryUrl, "FG-V.B15", 443310291, 740469103, "anr-fg-V.B15-full.zip", 10856642,
            "45969be1cf9916f404c5e7e6999a494619ef167a7fdb7393b2fa3136e9b7160a", "2026-11-12T17:49:28Z")
    ];
    internal static readonly ReleaseInfo[] AnrAddon =
    [
        Asset(AnrReleaseService.RepositoryUrl, "FG-V.B17", 445592370, 748785821, "anr-fg-V.B17-addon.zip", 3160408,
            "031e7251ffbb05e941c5fa2499e491dda578626653e16d480e28177140ff16c9", "2026-11-14T21:17:21Z"),
        Asset(AnrReleaseService.RepositoryUrl, "FG-V.B15", 443310291, 740469100, "anr-fg-V.B15-addon.zip", 3231158,
            "717e93b3e63cb08dbaf6240cd585bae94d498c2749d8603d800d17ad97ef9e41", "2026-11-12T17:49:28Z")
    ];

    internal static readonly ReleaseInfo[] OptiScaler =
    [
        Asset(OptiScalerReleaseService.RepositoryUrl, "v0.9.5", 375179769, 756098611, "Optiscaler_0.9.5-final.20261116.7z", 70418897,
            OptiScalerReleaseService.ReviewedArchiveSha256, "2026-11-16T19:17:35Z")
    ];

    internal static readonly ReleaseInfo[] OptiPatcher =
    [
        Asset(OptiPatcherReleaseService.RepositoryUrl, "v0.42", 416436296, 653445343, "OptiPatcher_v0.42.asi", 107520,
            OptiPatcherReleaseService.ReviewedVersionedSha256, "2026-10-18T12:28:51Z"),
        // The rolling tag is mutable. Its previous reviewed asset can be recovered locally only.
        Asset(OptiPatcherReleaseService.RepositoryUrl, "rolling", 322724459, 808247640, "OptiPatcher.asi", 120320,
            OptiPatcherReleaseService.ReviewedRollingSha256, "2026-05-14T18:26:56Z")
    ];

    private static ReleaseInfo Asset(string repo, string version, long releaseId, long assetId, string name, long size, string digest, string published)
        => new(version, releaseId, assetId, name, $"{repo}/releases/download/{version}/{name}", size, digest,
            DateTimeOffset.Parse(published, System.Globalization.CultureInfo.InvariantCulture), $"{repo}/releases/tag/{version}");
}
