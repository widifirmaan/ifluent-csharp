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
    // Proses ini menyinkronkan kartu Active Session, telemetry, dan log dengan state controller.
    private void RefreshUi()
    {
        if (_app is null) return;
        var mirror = _app.Mirror;
        var dev = mirror.CurrentDevice;
        var phase = mirror.Phase;

        var primaryDevice = _app.SavedDevices.FirstOrDefault();
        bool hasPairedDevice = primaryDevice is not null;
        SessionPairedPanel.Visibility = hasPairedDevice ? Visibility.Visible : Visibility.Collapsed;
        SessionPairedActionsGrid.Visibility = hasPairedDevice ? Visibility.Visible : Visibility.Collapsed;
        SessionEmptyText.Visibility = hasPairedDevice ? Visibility.Collapsed : Visibility.Visible;
        if (primaryDevice is not null)
        {
            SessionModelEndpointText.Text = $"{primaryDevice.Model} • {primaryDevice.WifiEndpoint} • {primaryDevice.TailscaleEndpoint}";
            SessionPinStatusText.Text = primaryDevice.PinStatus;
            SessionUdidText.Text = primaryDevice.Udid;
            BtnSessionEditPin.Tag = primaryDevice.Udid;
            BtnSessionForget.Tag = primaryDevice.Udid;
        }

        bool busy = !mirror.IsMirrorStreamReady && (mirror.IsConnected || phase is IphoneFluent.AppleProtocol.ConnectionPhase.UsbDetected
            or IphoneFluent.AppleProtocol.ConnectionPhase.WaitingForTrust
            or IphoneFluent.AppleProtocol.ConnectionPhase.ProvisioningWifiAndDdi
            or IphoneFluent.AppleProtocol.ConnectionPhase.WaitingForPinSetup
            or IphoneFluent.AppleProtocol.ConnectionPhase.SearchingWifi
            or IphoneFluent.AppleProtocol.ConnectionPhase.ConnectingWifi
            or IphoneFluent.AppleProtocol.ConnectionPhase.ConnectedUsb
            or IphoneFluent.AppleProtocol.ConnectionPhase.ConnectedWifi);

        bool hasSavedWifi = _app.SavedDevices.Any(d => d.HasRemotePairing);
        RailDeviceNameText.Text = dev is not null ? dev.Name : "Not connected";
        RailSwitchWifiBtn.IsEnabled = hasSavedWifi && phase != IphoneFluent.AppleProtocol.ConnectionPhase.WaitingForUsbUnplug &&
            (dev is null || dev.Transport == IphoneFluent.AppleProtocol.ConnectionTransportKind.Usb);
        RailDisconnectBtn.IsEnabled = mirror.IsConnected || busy || phase == IphoneFluent.AppleProtocol.ConnectionPhase.WaitingForUsbUnplug;

        if (dev is null)
        {
            RailStatsText.Text = string.Empty;
            RailStatsText.Visibility = Visibility.Collapsed;
        }
        else
        {
            RailStatsText.Text = dev.Transport switch
            {
                IphoneFluent.AppleProtocol.ConnectionTransportKind.Tailscale => $"Tailscale {dev.WifiIp ?? ""}".Trim(),
                IphoneFluent.AppleProtocol.ConnectionTransportKind.Wifi => $"Wi-Fi {dev.WifiIp ?? ""}".Trim(),
                _ => "USB CoreDevice"
            };
            RailStatsText.Visibility = Visibility.Visible;
        }

        if (!ReferenceEquals(_lastAppliedTailscale, _app.TailscaleStatus))
        {
            RefreshTailscaleUi();
        }
    }
}
