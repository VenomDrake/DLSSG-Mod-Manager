using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DlssgManager.Core;
using DlssgManager.Desktop;
using DlssgManager.Testing;
using Localization = DlssgManager.Desktop.Localization;

internal static partial class Program
{
    private sealed class OfflineApp : App
    {
        protected override void OnStartup(StartupEventArgs e) { }
    }

    private sealed class WaitForCancellation : HttpMessageHandler
    {
        public bool Called { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Called = true;
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("The simulated transfer must be cancelled.");
        }
    }

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;

    [STAThread]
    public static void Main(string[] args)
    {
        var data = Directory.CreateTempSubdirectory("dlssg-guidance-").FullName;
        var app = new OfflineApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        TestTheme.Initialize(app);
        typeof(App).GetProperty(nameof(App.DataDirectory))!.SetValue(null, data);
        typeof(App).GetProperty(nameof(App.Arguments))!.SetValue(null, new[] { "--provider", "sm86" });
        Localization.Initialize(data);
        Localization.Change("it", false);
        var window = new MainWindow();
        using var handler = new WaitForCancellation();
        using var http = new HttpClient(handler);
        Set(window, "_optiReleases", new OptiScalerReleaseService(Path.Combine(data, "opti-cache"), http));
        Set(window, "_optiPatcherReleases", new OptiPatcherReleaseService(Path.Combine(data, "patcher-cache"), http));
        Set(window, "_releases", new ReleaseService(Path.Combine(data, "sm86-cache"), http));
        var view = Find<UserControl>(window, "GameRecommendation");
        var open = Find<Button>(view, "OpenAdvice");
        var use = Find<Button>(view, "UseAdvice");
        Invoke(window, "RefreshButtons");
        Check(view.Visibility == Visibility.Collapsed, "no advice until a game is selected");
        var path = @"C:\Games\Sample Game";
        var exe = Path.Combine(path, "SampleGame.exe");
        var sr = Path.Combine(path, "nvngx_dlss.dll");
        var game = new GameScan(path, exe, [new(exe, "SampleGame.exe", 100)], null, null, ModState.NotInstalled, null,
            [new("game_scan", CheckLevel.Pass), new("render_exe", CheckLevel.Pass), new("exe_x64", CheckLevel.Pass),
             new("game_dlssg", CheckLevel.Blocked), new("anticheat", CheckLevel.Warning),
             new("dx12_evidence", CheckLevel.Info), new("game_closed", CheckLevel.Pass), new("package_ready", CheckLevel.Pass)])
        {
            TemporalUpscalerPath = sr, DlssUpscalerPath = sr, GraphicsApi = "DX12"
        };
        var pc = new HardwareInfo([new("NVIDIA GeForce RTX 3090", "621.01", 8.6, true)], true, true, true,
            [new("windows", CheckLevel.Pass), new("gpu", CheckLevel.Pass)]);
        var pkg = new ReleasePackage(new("0.4.2", 1, 1, "example.zip", "", 0, "", DateTimeOffset.UtcNow, ""),
            data, [], true, []);
        Find<TextBox>(window, "FolderPath").Text = path;
        Set(window, "_scan", game);
        Set(window, "_rawHardware", pc);
        Set(window, "_hardware", pc);
        Set(window, "_package", pkg);
        Set(window, "_updateState", UpdateState.UpToDate);
        var exePicker = Find<ComboBox>(window, "ExePicker");
        Set(window, "_changingChoices", true);
        exePicker.ItemsSource = game.Executables;
        exePicker.SelectedIndex = 0;
        Set(window, "_changingChoices", false);
        Refresh(window);
        Check(view.Visibility == Visibility.Visible && open.IsEnabled, "button available for analyzed game");
        Check(open.Content?.ToString() == "Consigliami", "Italian call to action");
        Check(!Find<Button>(window, "InstallButton").IsEnabled, "missing native FG blocks SM86 even when an upscaling alternative exists");
        Click(open);
        var goal = Find<RadioButton>(view, "ImageGoal");
        goal.IsChecked = true;
        Check(Find<FrameworkElement>(view, "AdvicePanel").Visibility == Visibility.Visible && use.IsEnabled
            && use.Visibility == Visibility.Visible, "upscaling offers an explicit provider selection");
        Check(Get(window, "_provider") is ModProvider.Sm86 && !handler.Called, "opening advice and selecting an objective do not switch or fetch");
        Click(open);
        var shot = args.FirstOrDefault(arg => !arg.StartsWith("--maintenance-image="));
        if (shot != null)
        {
            Find<ComboBox>(window, "LanguagePicker").SelectedItem = Localization.Languages.Single(l => l.Code == "en");
            Invoke(window, "SetStatus", "support_unsupported", "");
        }
        var blockerList = Find<ItemsControl>(window, "ImportantChecksList");
        var alternative = blockerList.Items.Cast<object>().Single(card =>
            Equals(card.GetType().GetProperty("Action")?.GetValue(card), BlockerAction.Recommend));
        var root = (FrameworkElement)window.Content;
        window.Content = null;
        var host = new Border { Child = root, Background = window.Background, Width = 1280, Height = 1240 };
        TextElement.SetForeground(host, window.Foreground);
        TextElement.SetFontFamily(host, window.FontFamily);
        TextElement.SetFontSize(host, window.FontSize);
        host.Measure(new Size(1280, 1240)); host.Arrange(new Rect(0, 0, 1280, 1240)); host.UpdateLayout();
        var container = blockerList.ItemContainerGenerator.ContainerFromItem(alternative);
        var blockerButton = Descendant<Button>(container)!;
        Check(Equals(blockerButton.Tag, BlockerAction.Recommend), "action button receives the concrete blocker action");
        Click(blockerButton);
        Check(Find<FrameworkElement>(view, "AdvicePanel").Visibility == Visibility.Visible && goal.IsChecked == true,
            "blocker opens upscaling advice for this game");
        if (shot != null)
        {
            var shotPath = Path.GetFullPath(shot);
            host.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1280, 1240, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(shotPath)) encoder.Save(stream);
        }
        Click(use);
        WaitUntil(() => handler.Called && Get(window, "_operation") is null);
        Check(Get(window, "_provider") is ModProvider.OptiScaler && File.ReadAllText(Path.Combine(data, "provider.txt")) == "OptiScaler",
            "explicit selection goes through the normal technology switch and package check");
        Check(Find<ComboBox>(window, "ProviderPicker").IsEnabled && Find<TextBox>(window, "FolderPath").IsEnabled
            && Find<Button>(window, "AnalyzeButton").IsEnabled, "game and technology selection stay available while HTTP is waiting");
        Find<TextBox>(window, "FolderPath").Clear();
        var providerPicker = Find<ComboBox>(window, "ProviderPicker");
        providerPicker.SelectedIndex = 0;
        var switchedTask = (Task)Get(window, "_packageCheckTask")!;
        providerPicker.SelectedIndex = 2;
        Click(Find<Button>(window, "CancelButton"));
        WaitUntil(() => switchedTask.IsCompleted && Get(window, "_packageCheck") == null && Get(window, "_operation") == null);
        Check(Get(window, "_provider") is ModProvider.OptiScaler && Get(window, "_scan") is null && Get(window, "_package") is null
            && view.Visibility == Visibility.Collapsed, "stale provider and game completions cannot change the active selection");
        Find<TextBox>(window, "FolderPath").Text = path;
        Set(window, "_scan", game with { Provider = ModProvider.OptiScaler, Checks =
            [new("render_exe", CheckLevel.Pass), new("exe_x64", CheckLevel.Pass), new("anticheat", CheckLevel.Blocked), new("game_closed", CheckLevel.Blocked)] });
        Set(window, "_package", pkg with { Provider = ModProvider.OptiScaler });
        Refresh(window);
        var cards = Find<ItemsControl>(window, "ImportantChecksList");
        Check(cards.Items.Count >= 2 && !Find<Button>(window, "InstallButton").IsEnabled, "all independent blockers visible, install disabled");
        foreach (var card in cards.Items)
        {
            string? Value(string field) => card.GetType().GetProperty(field)?.GetValue(card)?.ToString();
            Check(!string.IsNullOrWhiteSpace(Value("Title")), "each blocker explains the cause");
            Check(!string.IsNullOrWhiteSpace(Value("Help")) || !string.IsNullOrWhiteSpace(Value("Label")),
                "each fixable blocker offers a next step");
        }
        Find<TextBox>(window, "FolderPath").Clear();
        Check(cards.Items.Count == 0 && view.Visibility == Visibility.Collapsed, "changing the game clears prior decisions and blockers");
        Check(App.DataDirectory == data && App.Arguments.SequenceEqual(new[] { "--provider", "sm86" }), "startup stays isolated");
        CheckPackageUpdates(window, game, pkg);
        CheckMaintenance(data, window, args.FirstOrDefault(arg => arg.StartsWith("--maintenance-image="))?.Split('=', 2)[1]);
        Invoke(window, "Window_Closing", window, new System.ComponentModel.CancelEventArgs());
        Console.WriteLine($"PASS guidance UI ({checks} checks)");
    }

    private static T? Descendant<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T target) return target;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
            if (Descendant<T>(VisualTreeHelper.GetChild(node, index)) is { } child) return child;
        return null;
    }

    private static void Refresh(MainWindow window)
    {
        Invoke(window, "RefreshSummaries"); Invoke(window, "RenderChecks");
    }

    private static void WaitUntil(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(8))
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        Check(done(), "provider operation reaches expected state");
    }

    private static T Find<T>(FrameworkElement owner, string name) where T : FrameworkElement => (T)owner.FindName(name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Set(MainWindow window, string name, object value) => typeof(MainWindow).GetField(name, Private)!.SetValue(window, value);
    private static object? Get(MainWindow window, string name) => typeof(MainWindow).GetField(name, Private)!.GetValue(window);
    private static void Invoke(MainWindow window, string name, params object?[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
    private static void Check(bool success, string detail)
    {
        if (!success) throw new InvalidOperationException(detail);
        checks++;
    }
}
