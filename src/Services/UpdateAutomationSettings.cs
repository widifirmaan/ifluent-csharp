using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Usbmux;
using Microsoft.UI.Dispatching;

namespace iFluent.Services;

// Application-level state shared by every page: vault, preferences, Tailscale, log, mirroring, onboarding.
// Owns the USB watcher loop and exposes settings actions to the Settings page.
public partial class AppController
{
    public void UpdateAutomationSettings(
        bool autoForwardAudio,
        bool autoDimScreen,
        bool autoLockOnStop,
        int volumePercent)
    {
        int clampedVol = Math.Clamp(volumePercent, 0, 100);
        _preferences.Update(p => p with
        {
            AutoForwardAudioOnConnect = autoForwardAudio,
            AutoDimScreenOnConnect = autoDimScreen,
            AutoLockScreenOnStop = autoLockOnStop,
            PcAudioVolumePercent = clampedVol
        });
        Mirror.AudioPresenter.VolumePercent = clampedVol;
        RaisePreferencesChanged();
        RaiseStateChanged();
    }
}
