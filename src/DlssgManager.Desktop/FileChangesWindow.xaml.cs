using System.Windows;
using DlssgManager.Core;

namespace DlssgManager.Desktop;

public partial class FileChangesWindow : Window
{
    public FileChangesWindow(string title, string directory, string context, IReadOnlyList<MaintenanceFileChange> files, bool readOnly = false)
    {
        InitializeComponent();
        FlowDirection = Localization.Direction;
        ActionTitle.Text = title;
        Folder.Text = directory;
        Context.Text = context;
        Changes.ShowChanges(files);
        if (files.Count == 0) PreviewHelp.Text += " " + Localization.Get("maint_no_changes");
        ConfirmAction.IsEnabled = !readOnly;
        if (readOnly) ConfirmAction.ToolTip = Localization.Get("ui_preview_disabled");
    }
    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmAction.IsEnabled) DialogResult = true;
    }
}
