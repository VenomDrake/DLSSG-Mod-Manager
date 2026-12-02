using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;
using DlssgManager.Desktop;

namespace DlssgManager.Testing;

/// <summary>Loads the production theme without calling App.InitializeComponent or allowing production startup.</summary>
public static class TestTheme
{
    public static void Initialize(App app)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("OfflineTheme.xaml")
            ?? throw new InvalidOperationException("Embed the production App.xaml as OfflineTheme.xaml in this test assembly.");
        var source = XDocument.Load(stream);
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var resources = source.Root?.Element(presentation + "Application.Resources")
            ?? throw new InvalidDataException("The production application theme was not found.");
        var dictionary = new XElement(presentation + "ResourceDictionary", new XAttribute(XNamespace.Xmlns + "x", xaml), resources.Elements());
        app.Resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
    }
}
