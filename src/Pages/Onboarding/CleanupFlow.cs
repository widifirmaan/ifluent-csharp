using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent.Pages.Onboarding;

// USB onboarding: the modal workflow shown when an iPhone is plugged in via USB.
// Reset confirmation -> USB pairing flow (Trust, Wi-Fi sync, Developer Mode, RemotePairing, DDI, tunnel) ->
// PIN prompt -> optional Tailscale prompt -> "unplug USB" -> automatic Wi-Fi connect after unplug.
public partial class OnboardingController
{
    private void CleanupFlow(CancellationTokenSource flowCts)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_flowCts, flowCts))
            {
                _flowCts = null;
            }
        }
        try { flowCts.Dispose(); } catch { }
    }
}
