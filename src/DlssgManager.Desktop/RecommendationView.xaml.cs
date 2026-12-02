using System.Windows;
using System.Windows.Controls;
using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class RecommendationView : UserControl
{
    private GameScan? _scan;
    private HardwareInfo? _hardware;
    private RecommendationComponents? _components;
    private ModProvider _selectedProvider;
    private TechnologyRecommendation? _advice;
    private string? _gameRoot;
    private string? _gameExe;
    private bool _refreshing;
    internal Action<ModProvider>? SelectProvider { get; set; }

    public RecommendationView() => InitializeComponent();

    internal void Update(GameScan? scan, HardwareInfo? hardware, ModProvider selected, bool idle)
    {
        _scan = scan;
        _selectedProvider = selected;
        IsEnabled = idle;
        Visibility = scan is null ? Visibility.Collapsed : Visibility.Visible;
        if (scan is null) { _advice = null; return; }
        bool newGame = !string.Equals(_gameRoot, scan.Root, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(_gameExe, scan.RenderingExe, StringComparison.OrdinalIgnoreCase);
        _gameRoot = scan.Root;
        _gameExe = scan.RenderingExe;
        _refreshing = true;
        try
        {
            if (newGame)
            {
                AdvicePanel.Visibility = Visibility.Collapsed;
                FrameGoal.IsChecked = true;
            }
            if (!ReferenceEquals(_hardware, hardware) || newGame)
            {
                var previousGpu = newGame ? null : AdapterPicker.SelectedItem as GpuInfo;
                _hardware = hardware;
                _components = null;
                var gpus = hardware?.Gpus ?? [];
                AdapterPicker.ItemsSource = gpus;
                AdapterPicker.SelectedItem = gpus.Count == 1 ? gpus[0] : gpus.FirstOrDefault(g => g == previousGpu);
                AdapterPanel.Visibility = gpus.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        finally { _refreshing = false; }
        RenderAdvice();
    }

    private void ToggleAdvice(object sender, RoutedEventArgs e)
    {
        AdvicePanel.Visibility = AdvicePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        RenderAdvice();
    }

    internal void OpenUpscalingAdvice()
    {
        if (_scan is null || !IsEnabled) return;
        AdvicePanel.Visibility = Visibility.Visible;
        ImageGoal.IsChecked = true;
        RenderAdvice();
        BringIntoView();
        if (AdapterPanel.Visibility == Visibility.Visible && AdapterPicker.SelectedItem is null)
            AdapterPicker.Focus();
        else
            ImageGoal.Focus();
    }

    private void GoalChanged(object sender, RoutedEventArgs e) => RenderAdvice();
    private void AdapterChanged(object sender, SelectionChangedEventArgs e) => RenderAdvice();

    private void RenderAdvice()
    {
        if (_refreshing || _scan is null || AdvicePanel?.Visibility != Visibility.Visible) return;
        _components ??= _hardware is null ? new(false, false) : RecommendationComponents.Inspect(_hardware);
        _advice = TechnologyRecommendation.Evaluate(_scan, _hardware, AdapterPicker.SelectedItem as GpuInfo,
            _components, ImageGoal.IsChecked == true ? RecommendationGoal.Upscaling : RecommendationGoal.FrameGeneration);
        bool hasProvider = _advice.Provider.HasValue;
        var titleKey = _advice.Provider switch
        {
            ModProvider.Sm86 => "provider_sm86", ModProvider.Anr => "provider_anr", ModProvider.OptiScaler => "provider_opti",
            _ => _advice.ReasonKey
        };
        AdviceResult.Text = Localization.Get(titleKey);
        AdviceResult.Visibility = !hasProvider && titleKey == "rec_adapter" ? Visibility.Collapsed : Visibility.Visible;
        var details = new List<string>();
        if (hasProvider) details.Add(Localization.Get(_advice.ReasonKey));
        if (_advice.NoteKey is { } note) details.Add(Localization.Get(note));
        if (_advice.ApiUnconfirmed) details.Add(Localization.Get("rec_api"));
        if (hasProvider && _advice.Provider != _selectedProvider) details.Add(Localization.Get("rec_review"));
        AdviceDetail.Text = string.Join(" ", details);
        AdviceDetail.Visibility = details.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        UseAdvice.Visibility = hasProvider ? Visibility.Visible : Visibility.Collapsed;
        UseAdvice.IsEnabled = hasProvider && _advice.Provider != _selectedProvider;
        UseAdvice.Content = Localization.Get(_advice.Provider == _selectedProvider ? "rec_selected" : "rec_select");
    }

    private void ChooseRecommendation(object sender, RoutedEventArgs e)
    {
        if (IsEnabled && AdvicePanel.Visibility == Visibility.Visible && _advice?.Provider is { } provider
            && provider != _selectedProvider && _scan is not null)
            SelectProvider?.Invoke(provider);
    }
}
