using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent.Pages.Onboarding;

// USB onboarding: the modal workflow shown when an iPhone is plugged in via USB.
// Reset confirmation -> USB pairing flow (Trust, Wi-Fi sync, Developer Mode, RemotePairing, DDI, tunnel) ->
// PIN prompt -> optional Tailscale prompt -> "unplug USB" -> automatic Wi-Fi connect after unplug.
public partial class OnboardingController
{
    // Proses ini dipanggil saat usbmuxd melaporkan iPhone tersambung lewat USB.
    // Jika iPhone yang sama sudah dalam proses onboarding atau user menolak reset, event diabaikan.
    // Jika belum, workflow onboarding baru dijalankan di background.
    public void HandleAttached(uint deviceId, string udid)
    {
        CancellationTokenSource? staleCtsToCancel = null;
        CancellationTokenSource flowCts;
        lock (_sync)
        {
            if (_usbDeclinedOnCurrentPlug && string.Equals(_activeUsbUdid, udid, StringComparison.OrdinalIgnoreCase))
            {
                _activeUsbDeviceId = deviceId;
                return;
            }
            if (_flowTask is { IsCompleted: false } && string.Equals(_activeUsbUdid, udid, StringComparison.OrdinalIgnoreCase))
            {
                _activeUsbDeviceId = deviceId;
                return;
            }
            if (_activeUsbDeviceId == deviceId && _usbReadyForUnplugWifi)
            {
                return;
            }

            staleCtsToCancel = _flowCts;
            flowCts = CancellationTokenSource.CreateLinkedTokenSource(_app.LifetimeToken);
            _activeUsbDeviceId = deviceId;
            _activeUsbUdid = udid;
            _usbReadyForUnplugWifi = false;
            _usbDeclinedOnCurrentPlug = false;
            _flowCts = flowCts;
            _flowTask = Task.Run(() => RunWorkflowAsync(deviceId, udid, flowCts));
        }

        if (staleCtsToCancel is not null)
        {
            try { staleCtsToCancel.Cancel(); } catch { }
        }
        _app.Log($"[USB] Attached {AppController.ShortUdid(udid)} (DeviceID={deviceId}).");
    }
}
