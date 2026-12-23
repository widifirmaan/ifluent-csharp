using System.Diagnostics;
using iFluent.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace iFluent.Pages.Settings;

// The settings page view: active session, requirement checks, automation toggles, Tailscale and session log.
public partial class SettingsPage
{
    private async void BtnDeviceForget_Click(object sender, RoutedEventArgs e)
    {
        if (_app is null || sender is not FrameworkElement { Tag: string udid }) return;
        Control? ctrl = sender as Control;
        if (ctrl is not null) ctrl.IsEnabled = false;
        try
        {
            await _app.ForgetDeviceAsync(udid);
            RefreshUi();
        }
        catch (Exception ex)
        {
            _app.RaiseBanner($"Forget device failed: {ex.Message}", BannerKind.Warning);
        }
        finally
        {
            if (ctrl is not null)
            {
                ctrl.IsEnabled = true;
            }
        }
    }
}
