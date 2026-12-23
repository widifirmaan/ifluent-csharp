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
    private void SetTailscalePollActive(bool active)
    {
        if (!active)
        {
            _tailscalePollTimer?.Stop();
            return;
        }
        if (_tailscalePollTimer is null)
        {
            _tailscalePollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _tailscalePollTimer.Tick += async (_, _) =>
            {
                if (_app is null || !_isVisible || _tailscalePollBusy || _tailscaleAuthBusy)
                {
                    return;
                }
                _tailscalePollBusy = true;
                try { await _app.RefreshTailscaleAsync(); }
                catch { }
                finally { _tailscalePollBusy = false; }
            };
        }
        _tailscalePollTimer.Start();
    }
}
