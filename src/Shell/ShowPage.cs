using Microsoft.UI.Xaml;

namespace iFluent;

// Application shell: navigation between Mirroring / Settings pages, window sizing to the
// video aspect, the window-scoped alert modal + InfoBar, tray icon integration, dialog serialization and
// onboarding prompt wiring. Page-specific behavior lives in each page's folder.
public partial class MainWindow
{
    private void ShowPage(bool showMirror, bool showSettings)
    {
        Trace.Step("src/ShowPage.cs:23", "enter method");
        if (!showMirror)
        {
            Trace.Step("src/ShowPage.cs:25", "enter if");
            MirrorPage.CancelActiveTrackpadScroll();
        }
        MirrorPage.Visibility = showMirror ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;

        if (showMirror)
        {
            Trace.Step("src/ShowPage.cs:33", "enter if");
            MirrorPage.OnShown();
        }
        else
        {
            Trace.Step("src/ShowPage.cs:37", "enter else");
            MirrorPage.OnHidden();
        }
        if (showSettings)
        {
            Trace.Step("src/ShowPage.cs:45", "enter if");
            SettingsPage.OnShown();
        }
        else
        {
            Trace.Step("src/ShowPage.cs:49", "enter else");
            SettingsPage.OnHidden();
        }
    }
}
