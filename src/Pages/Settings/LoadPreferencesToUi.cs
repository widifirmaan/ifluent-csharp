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
    private void LoadPreferencesToUi()
    {
        if (_app is null) return;
        _syncingUi = true;
        try
        {
            var prefs = _app.Preferences.Current;
            AutoForwardAudioToggle.IsOn = prefs.AutoForwardAudioOnConnect;
            AutoDimScreenToggle.IsOn = prefs.AutoDimScreenOnConnect;
            AutoLockOnStopToggle.IsOn = prefs.AutoLockScreenOnStop;            AudioVolumeSlider.Value = Math.Clamp(prefs.PcAudioVolumePercent, 0, 100);
            AudioVolumeHeaderText.Text = $"PC Audio Volume: {Math.Clamp(prefs.PcAudioVolumePercent, 0, 100)}%";

            TailscaleEnabledToggle.IsOn = prefs.TailscaleEnabled;
            PreferTailscaleToggle.IsOn = prefs.PreferTailscaleOverLan;
            PreferTailscaleToggle.IsEnabled = prefs.TailscaleEnabled;
            SyncSelectedTailscalePeerCombo();
        }
        finally
        {
            _syncingUi = false;
        }
    }
}
