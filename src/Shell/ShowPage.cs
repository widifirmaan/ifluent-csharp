using Microsoft.UI.Xaml;

namespace iFluent;

// Application shell: navigation between Mirroring / Settings pages, window sizing to the
// video aspect, the window-scoped alert modal + InfoBar, tray icon integration, dialog serialization and
// onboarding prompt wiring. Page-specific behavior lives in each page's folder.
public partial class MainWindow
{
    private void ShowPage(bool showMirror, bool showSettings)
    {
        if (!showMirror)
        {
            MirrorPage.CancelActiveTrackpadScroll();
        }
        MirrorPage.Visibility = showMirror ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;

        if (showMirror)
        {
            MirrorPage.OnShown();
        }
        else
        {
            MirrorPage.OnHidden();
        }
        if (showSettings)
        {
            SettingsPage.OnShown();
        }
        else
        {
            SettingsPage.OnHidden();
        }
    }
}
