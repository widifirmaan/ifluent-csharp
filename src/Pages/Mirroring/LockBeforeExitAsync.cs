namespace iFluent.Pages.Mirroring;

// Locks the iPhone screen before the app exits from the tray.
public sealed partial class MirroringController
{
    // Proses ini mengembalikan kecerahan/volume iPhone lalu mengunci layarnya lewat HID sebelum aplikasi ditutup dari tray.
    // Jika HID tidak tersedia, tidak ada yang dilakukan.
    public async Task LockBeforeExitAsync()
    {
        Trace.Step("src/Pages/Mirroring/LockBeforeExitAsync.cs:10", "enter method");
        if (Volatile.Read(ref _hid) is not { } hid)
        {
            return;
        }
        try
        {
            // Undim + unmute hold their keys for 5s each, then the lock tap.
            using var lockCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(14000));
            await RestoreIphoneForStopAsync(hid, lockCts.Token).ConfigureAwait(false);
            if (await hid.LockScreenAsync(respectDebounce: false, force: true, postLockSettleMs: 140, ct: lockCts.Token).ConfigureAwait(false))
            {
                _app.Log("[HID] Locked iPhone screen before exit.");
            }
        }
        catch (Exception ex)
        {
            _app.Log($"[HID] Lock before exit failed: {ex.Message}");
        }
    }
}
