using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent.Pages.Onboarding;

// USB onboarding: the modal workflow shown when an iPhone is plugged in via USB.
// Reset confirmation -> USB pairing flow (Trust, Wi-Fi sync, Developer Mode, RemotePairing, DDI, tunnel) ->
// PIN prompt -> optional Tailscale prompt -> "unplug USB" -> automatic Wi-Fi connect after unplug.
public partial class OnboardingController
{
    public void CancelInFlightFlow(bool resetDeclinedFlag)
    {
        CancellationTokenSource? toCancel;
        lock (_sync)
        {
            toCancel = _flowCts;
            _flowCts = null;
            _usbReadyForUnplugWifi = false;
            if (resetDeclinedFlag)
            {
                _usbDeclinedOnCurrentPlug = false;
                _activeUsbDeviceId = null;
                _activeUsbUdid = null;
            }
        }
        if (toCancel is not null)
        {
            try { toCancel.Cancel(); } catch { }
        }
    }
}
