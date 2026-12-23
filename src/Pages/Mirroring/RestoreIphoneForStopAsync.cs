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
                _app.Log("[HID] Stop mirror: layar diredupkan, BrightnessUp ditahan 5 detik untuk mengembalikan kecerahan.");
            }
            else if (!hid.IsScreenDimmed)
            {
                _app.Log("[HID] Stop mirror: layar tidak diredupkan; undim tidak perlu.");
            }
        }
        catch (Exception ex)
        {
            _app.Log($"[HID] Stop mirror: undim gagal ({ex.Message}).");
        }
        try
        {
            if (_isIphoneSilent)
            {
                _app.Log("[HID] Stop mirror: iPhone dalam kondisi mute; VolumeUp ditahan 5 detik untuk unmute.");
                await UnmuteIphoneAsync(hid, ct).ConfigureAwait(false);
                _isIphoneSilent = false;
                _app.Log("[HID] Stop mirror: unmute selesai.");
            }
            else
            {
                _app.Log("[HID] Stop mirror: iPhone tidak mute; unmute tidak perlu.");
            }
        }
        catch (Exception ex)
        {
            _app.Log($"[HID] Stop mirror: unmute gagal ({ex.Message}).");
        }
    }
}
