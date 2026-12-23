using IphoneFluent.AppleProtocol.Services;

namespace iFluent.Pages.Mirroring;

// Restores the iPhone to its normal state when mirroring stops: screen brightness back up
// (hold BrightnessUp 5s) and volume back up (hold VolumeUp 5s) when they were lowered.
public sealed partial class MirroringController
{
    // Proses ini mengembalikan kecerahan layar dan volume iPhone sebelum sesi dihentikan.
    // Dipakai di semua jalur stop: disconnect, minimize ke tray, keluar aplikasi, dan teardown otomatis.
    private async Task RestoreIphoneForStopAsync(HidController hid, CancellationToken ct)
    {
        try
        {
            if (hid.IsScreenDimmed && await hid.UndimScreenAsync(ct: ct).ConfigureAwait(false))
            {
                _app.Log("[HID] Restored iPhone screen brightness (undimmed).");
            }
        }
        catch (Exception ex)
        {
            _app.Log($"[HID] Undim failed: {ex.Message}");
        }
        try
        {
            if (_isIphoneSilent)
            {
                await UnmuteIphoneAsync(hid, ct).ConfigureAwait(false);
                _isIphoneSilent = false;
                _app.Log("[HID] Unmuted iPhone.");
            }
        }
        catch (Exception ex)
        {
            _app.Log($"[HID] Unmute failed: {ex.Message}");
        }
    }
}
