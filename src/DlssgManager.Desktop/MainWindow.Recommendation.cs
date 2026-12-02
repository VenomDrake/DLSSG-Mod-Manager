using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class MainWindow
{
    private void RefreshRecommendation()
    {
        if (GameRecommendation is null) return;
        GameRecommendation.SelectProvider = SelectRecommendedTechnology;
        GameRecommendation.Update(_scan, _rawHardware ?? _hardware, _provider, _operation is null);
    }

    private void SelectRecommendedTechnology(ModProvider provider)
    {
        if (_operation is null && _scan is not null && _provider != provider)
            Select(ProviderPicker, provider.ToString());
    }
}
