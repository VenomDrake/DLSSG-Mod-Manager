namespace DlssgManager.Core;

public sealed partial record ModOptions
{
    // Values match the reviewed OptiScaler v0.9.5 INI. Auto delegates to the
    // upstream/game default; no new model, FG or sharpening override is enabled.
    public string OptiFsr4Upgrade { get; init; } = "auto";
    public string OptiFsr4Model { get; init; } = "auto";
    public string OptiFsr4Preset { get; init; } = "auto";
    public string OptiXeSSBuildPipelines { get; init; } = "auto";
    public string OptiXeSSCreateHeaps { get; init; } = "auto";
    public string OptiCas { get; init; } = "auto";
    public string OptiSharpness { get; init; } = "auto";
    public string OptiHudFix { get; init; } = "auto";
}
