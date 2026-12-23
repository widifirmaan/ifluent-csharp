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
    public async Task ForgetDeviceAsync(string udid)
    {
        bool isActive = string.Equals(Mirror.CurrentDevice?.Udid, udid, StringComparison.OrdinalIgnoreCase);
        if (isActive)
        {
            Onboarding.CancelInFlightFlow(resetDeclinedFlag: true);
            await Mirror.DisconnectAsync().ConfigureAwait(false);
        }

        _vault.DeleteDevice(udid);
        RefreshSavedDevices();
        Log($"[Vault] Forgot device {ShortUdid(udid)} (credentials cleared).");
        RaiseStateChanged();
    }
}
