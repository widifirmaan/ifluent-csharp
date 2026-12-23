using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent.Pages.Onboarding;

// USB onboarding: the modal workflow shown when an iPhone is plugged in via USB.
// Reset confirmation -> USB pairing flow (Trust, Wi-Fi sync, Developer Mode, RemotePairing, DDI, tunnel) ->
// PIN prompt -> optional Tailscale prompt -> "unplug USB" -> automatic Wi-Fi connect after unplug.
public partial class OnboardingController
{
    private async Task<uint?> ResolveActiveUsbDeviceIdAsync(string udid, uint? fallbackId, CancellationToken ct)
    {
        try
        {
            await using var mux = await UsbmuxClient.ConnectAsync(ct: ct).ConfigureAwait(false);
            var devices = await mux.ListDevicesAsync(ct).ConfigureAwait(false);
            var match = devices.FirstOrDefault(d =>
                d.ConnectionKind == UsbmuxConnectionKind.Usb &&
                string.Equals(d.Udid, udid, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                lock (_sync)
                {
                    _activeUsbDeviceId = match.DeviceId;
                }
                return match.DeviceId;
            }
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            lock (_sync)
            {
                return _activeUsbDeviceId ?? fallbackId;
            }
        }
    }
}
