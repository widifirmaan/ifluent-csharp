using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// Lock state: tracks whether the iPhone screen is locked (by this controller or detected from the video stream)
// and exposes the lock/unlock actions. The UI reacts to IsLocked to show the privacy blur + unlock notice.
public partial class LockState
{
    // Proses ini menjalankan auto-unlock PIN setelah stream tampil.
    // Jika berhasil atau selesai, status auto-unlock direset dan blur privacy diperbarui.
    public async Task RunAutoUnlockIfNeededAsync(HidController? hid, StoredDeviceRecord? pinRecord, CancellationToken ct)
    {
        try
        {
            if (hid is not null && pinRecord is not null)
            {
                await _autoUnlock.TryRunAsync(
                    hid,
                    new AutoUnlockPin.StoredDevicePin(pinRecord.Pin, pinRecord.NoPin),
                    ct).ConfigureAwait(false);
                try { await Task.Delay(320, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
        finally
        {
            _autoUnlockInProgress = false;
            _presenter.ResetExternalLockState();
            _presenter.SuppressExternalLockTransitions(suppressDetectMs: 900);
            if (!IsLocked)
            {
                _presenter.SetPrivacyBlur(false);
            }
            _stateChanged();
        }
    }
}
