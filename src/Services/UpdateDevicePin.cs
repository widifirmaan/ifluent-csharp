using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Usbmux;
using Microsoft.UI.Dispatching;

namespace iFluent.Services;

// Application-level state shared by every page: vault, preferences, Tailscale, log.
// Owns the USB watcher loop and exposes settings actions to the Settings page.
public partial class AppController
{
    public void UpdateDevicePin(string udid, string? pin, bool noPin)
    {
        _vault.SaveDevicePin(udid, pin, noPin);
        RefreshSavedDevices();
        Log($"[Vault] Updated DPAPI PIN preference for {ShortUdid(udid)}.");
    }
}
