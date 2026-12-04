using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Xml.Linq;
using DlssgManager.Core;
using DlssgManager.Desktop;
using DlssgManager.Testing;
using Localization = DlssgManager.Desktop.Localization;

internal static class Program
{
    private sealed class OfflineApp : App
    {
        protected override void OnStartup(StartupEventArgs e) { /* Suppress the constructor's queued production-startup callback. */ }
    }
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _checks;
    private static string _data = "";
    private static readonly ModOptions Defaults = new() { Provider = ModProvider.OptiScaler, Engine = "OptiScaler", Proxy = "dxgi.dll" };
    private static readonly (string Control, string Key)[] NewControls = [
        ("OptiFsr4UpgradePicker", "opti_fsr4_upgrade"), ("OptiFsr4ModelPicker", "opti_fsr4_model"),
        ("OptiFsr4PresetPicker", "opti_fsr4_preset"), ("OptiXeSSPipelinesPicker", "opti_xess_pipelines"),
        ("OptiXeSSHeapsPicker", "opti_xess_heaps"), ("OptiCasPicker", "opti_cas"),
        ("OptiSharpnessInput", "opti_sharpness"), ("OptiHudFixPicker", "opti_hudfix"), ("OptiPatcherCheck", "opti_patcher_enable")];

    [STAThread]
    private static void Main(string[] args)
    {
        _data = Path.Combine(AppContext.BaseDirectory, "test-artifacts", "advanced-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_data);
        var app = new OfflineApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        TestTheme.Initialize(app);
        typeof(App).GetProperty(nameof(App.DataDirectory))!.SetValue(null, _data);
        typeof(App).GetProperty(nameof(App.Arguments))!.SetValue(null, new[] { "--read-only", "--provider", "optiscaler" });
        Localization.Initialize(_data);
        Localization.Change("en", false);
        // Never call App.Run, MainWindow.Show or MainWindow.Loaded. No startup,
        // hardware/game scan, package update, game or installer can be launched.
        var window = new MainWindow();
        TestOptions(window);
        TestPatcherChecks(window);
        TestContextHelp(window);
        var screenshots = args.FirstOrDefault(arg => arg.StartsWith("--screenshots=", StringComparison.Ordinal));
        if (screenshots is not null) Capture(window, Path.GetFullPath(screenshots[14..]), args.FirstOrDefault(arg => arg.StartsWith("--reviewed-data=", StringComparison.Ordinal))?[16..]);
        Require(App.DataDirectory == _data && App.Arguments.Contains("--read-only"), "dispatcher pumping cannot invoke production startup or escape isolated data");
        Invoke(window, "Window_Closing", window, new System.ComponentModel.CancelEventArgs());
        Console.WriteLine($"PASS advanced UI: {_checks} checks; defaults, option round-trip, disabled model choices, validation, addon checks and update identity. No app startup or game operation executed.");
    }

    private static void TestOptions(MainWindow window)
    {
        Require(Options(window) == Defaults, "all new fields default Auto, addon Off, base defaults unchanged");
        var sharpness = Element<TextBox>(window, "OptiSharpnessInput");
        foreach (var invalid in new[] { "bad", "-1", "1.31", "1e0", "NaN", "" })
        {
            sharpness.Text = invalid; // Exercise the real TextChanged handler; it must not throw.
            Require(Checks(window).Any(check => check.Level == CheckLevel.Blocked), "invalid sharpness blocks: " + invalid);
        }
        Localization.Change("it", false);
        sharpness.Text = "0,5";
        Require(Options(window).OptiSharpness == "0.5" && !Checks(window).Any(c => c.Code == "opti_adv_invalid"), "Italian decimal input is normalized safely for INI");
        Apply(window, Defaults);
        var choices = Element<ComboBox>(window, "OptiFsr4ModelPicker");
        Require(choices.Items.Count == 4 && Value(choices) == "auto", "all model options are visible with Auto default");
        Set(window, "_hardware", Hardware("NVIDIA GeForce RTX 3090"));
        Invoke(window, "RefreshOptiAdvancedUi");
        Require(choices.Items.Cast<object>().Where(item => ChoiceValue(item) != "auto").All(item => !Enabled(item)), "unsupported GPU keeps every explicit model visible but disabled");
        Apply(window, Defaults with { OptiFsr4Model = "2" });
        Invoke(window, "RefreshOptiAdvancedUi");
        Require(Value(choices) == "2" && Checks(window).Any(c => c.Code == "opti_adv_fsr4_model" && c.Level == CheckLevel.Blocked), "incompatible persisted selection is retained and blocked rather than silently reset");
        Set(window, "_hardware", Hardware("AMD Radeon RX 6800 XT"));
        Invoke(window, "RefreshOptiAdvancedUi");
        Require(Value(choices) == "2" && choices.Items.Cast<object>().Any(item => ChoiceValue(item) == "2" && Enabled(item)), "RDNA2 model becomes available without losing selection");
        var modified = Defaults with { OptiDx12Upscaler = "fsr31", OptiFsr4Upgrade = "true", OptiFsr4Model = "2", OptiFsr4Preset = "3",
            OptiXeSSBuildPipelines = "false", OptiXeSSCreateHeaps = "true", OptiCas = "true", OptiSharpness = "0.75",
            OptiFgInput = "upscaler", OptiFgOutput = "fsrfg", OptiHudFix = "true" };
        Apply(window, modified);
        Require(Options(window) == modified, "ApplyOptions/GetOptions retains all eight advanced fields and base options");
        Localization.Change("en", false);
        Require(Options(window) == modified, "language refresh preserves the user's choices");
        Require(Element<ComboBox>(window, "OptiXeSSHeapsPicker").SelectedItem?.ToString() == Localization.Get("opti_on"), "language refresh updates the displayed choice labels");
        Set(window, "_hardware", null);
        Apply(window, Defaults);
    }

    private static void TestPatcherChecks(MainWindow window)
    {
        var game = Path.Combine(_data, "synthetic-game"); Directory.CreateDirectory(game);
        var exe = Path.Combine(game, "HogwartsLegacy.exe"); File.Copy(Environment.ProcessPath!, exe);
        var scan = new GameScan(game, exe, [new(exe, "HogwartsLegacy.exe", 100)], null, null, ModState.Managed, null, [new("fixture", CheckLevel.Pass)])
            { Provider = ModProvider.OptiScaler, GraphicsApi = "DX12" };
        var info = new ReleaseInfo("0.9.5", 1, 2, "fixture.7z", "https://github.com/optiscaler/OptiScaler/releases/download/v0.9.5/fixture.7z", 1,
            new string('a', 64), DateTimeOffset.UtcNow, "https://github.com/optiscaler/OptiScaler/releases/tag/v0.9.5");
        Set(window, "_scan", scan);
        Set(window, "_hardware", Hardware("NVIDIA GeForce RTX 3090"));
        Set(window, "_package", new ReleasePackage(info, _data, [], true, [new("fixture", CheckLevel.Pass)]) { Provider = ModProvider.OptiScaler });
        Set(window, "_updateState", UpdateState.UpToDate);
        Set(window, "_optiPatcherPackage", null);
        Set(window, "_optiPatcherState", UpdateState.Failed);
        Apply(window, Defaults);
        Require(!PrechecksBlocked(window), "missing optional addon does not block baseline FSR/XeSS installation while Off");
        var addonRelease = new ReleaseInfo("rolling", 3, 4, "OptiPatcher.asi", "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi", 120320,
            OptiPatcherReleaseService.ReviewedRollingSha256, DateTimeOffset.UtcNow, "https://github.com/optiscaler/OptiPatcher/releases/tag/rolling");
        var unknown = new OptiPatcherPackage(addonRelease with { Sha256 = new string('b', 64) }, _data, [], false, [new("opti_patcher_unknown", CheckLevel.Blocked)]);
        Set(window, "_optiPatcherPackage", unknown);
        Require(!PrechecksBlocked(window), "unreviewed optional addon remains non-blocking while Off");
        var on = Defaults with { OptiPatcherEnabled = true, OptiSpoofing = "false" };
        Apply(window, on);
        Require(PrechecksBlocked(window), "unreviewed addon blocks enabling");
        Set(window, "_optiPatcherPackage", null);
        Require(Checks(window).Any(c => c.Code == "opti_patcher_missing" && c.Level == CheckLevel.Blocked), "enabled addon requires a verified package");
        var addon = new OptiPatcherPackage(addonRelease, _data, [], true, [new("opti_patcher_package", CheckLevel.Pass)]);
        Set(window, "_optiPatcherPackage", addon);
        Set(window, "_optiPatcherState", UpdateState.UpToDate);
        Require(!PrechecksBlocked(window), "known synthetic game and a reviewed package produce usable preliminary addon checks");
        Set(window, "_scan", null);
        Require(Checks(window).Any(c => c.Code == "opti_patcher_game" && c.Level == CheckLevel.Blocked), "addon requires a selected and analysed game");
        Set(window, "_scan", scan);
        var foreign = Path.Combine(game, "OptiScaler/plugins/Foreign.asi"); Directory.CreateDirectory(Path.GetDirectoryName(foreign)!); File.WriteAllText(foreign, "inert fixture");
        Require(PrechecksBlocked(window), "foreign ASI prevents enabling the global plugin loader");
        File.Delete(foreign);
        Apply(window, on with { OptiSpoofing = "true" });
        Require(Checks(window).Any(c => c.Code == "opti_patcher_spoof" && c.Level == CheckLevel.Blocked), "forced spoofing conflict is visible before install");
        Apply(window, on);
        var record = new InstallationRecord { Provider = ModProvider.OptiScaler, Options = on, Proxy = "dxgi.dll", Version = info.Version,
            ReleaseId = info.ReleaseId, AssetId = info.AssetId, PackageSha256 = info.Sha256, OptiPatcherRelease = addonRelease };
        Set(window, "_record", record);
        Require((bool)Invoke(window, "IsGameCurrent")!, "current status includes matching optional addon identity");
        Set(window, "_pendingPatcherRelease", unknown.Release);
        Invoke(window, "RefreshSummaries");
        var pendingMessage = Element<TextBlock>(window, "PackageNotice").Text;
        Require(pendingMessage.Contains(unknown.Release.Sha256[..8]) && pendingMessage.Contains(addonRelease.Sha256[..8])
            && !PrechecksBlocked(window), "rolling addon updates identify distinct builds even when upstream reused its tag and IDs");
        Apply(window, Defaults);
        Invoke(window, "RefreshSummaries");
        Require(Element<TextBlock>(window, "PackageNotice").Visibility == Visibility.Collapsed
            && !PrechecksBlocked(window), "unselected addon never gates standalone OptiScaler");
        Set(window, "_pendingPatcherRelease", null);
        Apply(window, on);
        Set(window, "_optiPatcherPackage", addon with { Release = addonRelease with { AssetId = addonRelease.AssetId + 1 } });
        Require(!(bool)Invoke(window, "IsGameCurrent")!, "new addon asset cannot hide behind an unchanged base-provider version");
        var evidence = new LogVerification(true, false, false, null, null, null, [], "opti_log_loaded")
            { OptiPatcherLoaded = true, OptiPatcherPatched = true, LogTimestamp = record.InstalledAt.AddMinutes(-1) };
        Set(window, "_verification", evidence);
        Invoke(window, "RefreshOptiAdvancedUi");
        Require(!Element<TextBlock>(window, "OptiPatcherStatusText").Text.Contains(Localization.Get("opti_patcher_log_patched"), StringComparison.Ordinal), "a log from before installation cannot certify the current addon");
        evidence = evidence with { LogTimestamp = record.InstalledAt.AddMinutes(1) };
        Set(window, "_verification", evidence); Invoke(window, "RefreshOptiAdvancedUi");
        Require(Element<TextBlock>(window, "OptiPatcherStatusText").Text.Contains(Localization.Get("opti_patcher_log_patched"), StringComparison.Ordinal), "current installed addon can display current-session patch evidence");
        Set(window, "_verification", evidence with { PartialLog = true }); Invoke(window, "RefreshOptiAdvancedUi");
        Require(!Element<TextBlock>(window, "OptiPatcherStatusText").Text.Contains(Localization.Get("opti_patcher_log_patched"), StringComparison.Ordinal), "a partial log cannot certify addon patches");
        Set(window, "_verification", evidence); Set(window, "_record", record with { State = "Disabled" }); Invoke(window, "RefreshOptiAdvancedUi");
        Require(!Element<TextBlock>(window, "OptiPatcherStatusText").Text.Contains(Localization.Get("opti_patcher_log_patched"), StringComparison.Ordinal), "a disabled addon cannot display installed-session proof");
        Set(window, "_record", record); Set(window, "_verification", evidence with { OptiPatcherPatched = false }); Invoke(window, "RefreshOptiAdvancedUi");
        var status = Element<TextBlock>(window, "OptiPatcherStatusText").Text;
        Require(status.Contains(Localization.Get("opti_patcher_log_loaded"), StringComparison.Ordinal) && !status.Contains(Localization.Get("opti_patcher_log_patched"), StringComparison.Ordinal), "merely loading an ASI is distinguished from applying a patch");
        foreach (var field in new[] { "_scan", "_hardware", "_package", "_updateState", "_record", "_optiPatcherPackage", "_optiPatcherState", "_verification" }) Set(window, field, null);
        Apply(window, Defaults);
    }

    private static void TestContextHelp(MainWindow window)
    {
        var reader = Element<TutorialView>(window, "TutorialReader");
        reader.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent, reader));
        var context = typeof(TutorialView).GetField("_contextTarget", Private)!;
        foreach (var language in Localization.Languages)
        {
            Localization.Change(language.Code, false);
            foreach (var (name, key) in NewControls)
            {
                var target = Element<FrameworkElement>(window, name);
                var before = Options(window);
                if (target is ComboBox picker)
                    ((MenuItem)picker.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                else
                {
                    var help = target is CheckBox checkbox ? ((StackPanel)checkbox.Content).Children.OfType<Button>().Single()
                        : ((StackPanel)target.Parent).Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single();
                    help.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                Require(context.GetValue(reader) != null, language.Code + " exact advanced option help " + name);
                Require(reader.SelectedSectionId == "optiscaler" && Element<TabItem>(window, "TutorialTab").IsSelected, "actual contextual help opens the correct chapter");
                Require(Options(window) == before, "help navigation never changes configuration");
            }
            if (language.Code != "en") Require(reader.Sections[0].Title != TutorialContent.Load("en")[0].Title, language.Code + " help contains its real native-language guide");
        }
        Localization.Change("en", false);
        reader.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent, reader));
    }

    private static void Capture(MainWindow window, string output, string? reviewedData)
    {
        Directory.CreateDirectory(output);
        OptiPatcherPackage? package = null;
        if (reviewedData is not null)
        {
            var source = Path.GetFullPath(reviewedData);
            var approved = Path.Combine(output, "approved-patcher-data"); Directory.CreateDirectory(approved);
            foreach (var name in new[] { "OptiPatcher.asi", "LICENSE" }) File.Copy(Path.Combine(source, "rolling", name), Path.Combine(approved, name), true);
            var release = OptiPatcherReleaseService.ParseLatestRelease(File.ReadAllText(Path.Combine(source, "latest.json")));
            package = new OptiPatcherPackage(release, approved, OptiPatcherReleaseService.ReviewedFiles(release)!, true, [new("opti_patcher_package", CheckLevel.Pass)]);
            OptiPatcherReleaseService.ValidatePackageAsync(package).GetAwaiter().GetResult();
        }
        foreach (var language in new[] { "en", "it", "ar" })
        {
            Localization.Change(language, false);
            var captureWindow = new MainWindow();
            var root = (FrameworkElement)captureWindow.Content; captureWindow.Content = null;
            root.SetValue(TextElement.ForegroundProperty, captureWindow.Foreground);
            root.SetValue(TextElement.FontFamilyProperty, captureWindow.FontFamily);
            root.SetValue(TextElement.FontSizeProperty, captureWindow.FontSize);
            root.FlowDirection = Localization.Direction;
            Element<FrameworkElement>(captureWindow, "PreviewNotice").Visibility = Visibility.Collapsed;
            var scroll = (ScrollViewer)Element<TabItem>(captureWindow, "SettingsTab").Content;
            Element<TabItem>(captureWindow, "SettingsTab").IsSelected = true;
            Set(captureWindow, "_optiPatcherPackage", package);
            Set(captureWindow, "_optiPatcherState", package is null ? UpdateState.Failed : UpdateState.UpToDate);
            Invoke(captureWindow, "RefreshOptiAdvancedUi");
            if (language == "en")
            {
                Render(root, Path.Combine(output, "settings-optiscaler.png"), 1280, 1500, captureWindow.Background, () => scroll.ScrollToTop());
                Require(Localization.Current == "en", "offscreen layout preserves the selected English language");
                Render(root, Path.Combine(output, "settings-optipatcher.png"), 1280, 1000, captureWindow.Background, () => scroll.ScrollToBottom());
            }
            else Render(root, Path.Combine(output, "settings-advanced-" + language + "-minimum.png"), 1060, 740, captureWindow.Background, () => scroll.ScrollToBottom());
            Invoke(captureWindow, "Window_Closing", captureWindow, new System.ComponentModel.CancelEventArgs());
        }
    }

    private static void Render(FrameworkElement content, string path, double width, double height, Brush background, Action afterLayout)
    {
        var host = new Border { Child = content, Background = background, Width = width, Height = height, UseLayoutRounding = true };
        host.Measure(new Size(width, height)); host.Arrange(new Rect(0, 0, width, height)); host.UpdateLayout(); Pump();
        afterLayout(); Pump(); host.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(width * 1.5), (int)(height * 1.5), 144, 144, PixelFormats.Pbgra32); bitmap.Render(host);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path)) encoder.Save(stream);
        host.Child = null;
    }
    private static void Pump()
    {
        var data = App.DataDirectory; var args = App.Arguments.ToArray();
        var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame);
        Require(App.DataDirectory == data && App.Arguments.SequenceEqual(args), "every dispatcher pump remains isolated from production startup");
    }
    private static HardwareInfo Hardware(string name) => new([new(name, "unknown", null, true)], true, null, null, [new("fixture", CheckLevel.Pass)]);
    private static object? Invoke(MainWindow window, string name, params object?[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
    private static void Set(MainWindow window, string name, object? value) => typeof(MainWindow).GetField(name, Private)!.SetValue(window, value);
    private static T Element<T>(FrameworkElement window, string name) where T : class => (T)window.FindName(name);
    private static ModOptions Options(MainWindow window) => (ModOptions)Invoke(window, "GetOptions")!;
    private static void Apply(MainWindow window, ModOptions options) => Invoke(window, "ApplyOptions", options);
    private static IReadOnlyList<CheckResult> Checks(MainWindow window) => (IReadOnlyList<CheckResult>)Invoke(window, "OptionChecks")!;
    private static bool PrechecksBlocked(MainWindow window) => (bool)Invoke(window, "PrechecksBlocked")!;
    private static string Value(ComboBox picker) => ChoiceValue(picker.SelectedItem!);
    private static string ChoiceValue(object item) => (string)item.GetType().GetProperty("Value")!.GetValue(item)!;
    private static bool Enabled(object item) => (bool)item.GetType().GetProperty("Enabled")!.GetValue(item)!;
    private static void Require(bool condition, string message) { _checks++; if (!condition) throw new InvalidOperationException("FAIL advanced UI: " + message); }
}
