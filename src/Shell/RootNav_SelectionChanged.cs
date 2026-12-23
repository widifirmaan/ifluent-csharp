using Microsoft.UI.Xaml.Controls;

namespace iFluent;

// Application shell: navigation between Mirroring / Settings pages, window sizing to the
// video aspect, the window-scoped alert modal + InfoBar, tray icon integration, dialog serialization and
// onboarding prompt wiring. Page-specific behavior lives in each page's folder.
public partial class MainWindow
{
    private void RootNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        Trace.Step("src/RootNav_SelectionChanged.cs:23", "enter method");
        if (args.IsSettingsSelected)
        {
            Trace.Step("src/RootNav_SelectionChanged.cs:25", "enter if");
            ShowPage(showMirror: false, showSettings: true);
            return;
        }

        if (args.SelectedItemContainer is NavigationViewItem item && item.Tag is string tag)
        {
            Trace.Step("src/RootNav_SelectionChanged.cs:31", "enter if");
            ShowPage(showMirror: tag == "mirror", showSettings: false);
        }
    }
}
