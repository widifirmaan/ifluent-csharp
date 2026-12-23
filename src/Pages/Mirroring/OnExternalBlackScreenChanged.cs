using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// Lock state: tracks whether the iPhone screen is locked (by this controller or detected from the video stream)
// and exposes the lock/unlock actions. The UI reacts to IsLocked to show the privacy blur + unlock notice.
public partial class LockState
{
    // Proses ini bereaksi saat stream video mendeteksi layar iPhone mati/terkunci.
    // Jika terkunci, blur privacy dinyalakan; jika layar aktif lagi, status lock dibersihkan.
    private void OnExternalBlackScreenChanged(bool locked)
    {
        if (IsUnlocking)
        {
            return;
        }

        if (locked)
        {
            if (!_externallyLocked)
            {
                _externallyLocked = true;
                _presenter.SetPrivacyBlur(true);
                _log("[Display] iPhone lock/screen off detected; privacy blur enabled.");
                _stateChanged();
            }
        }
        else if (_externallyLocked || (_hid()?.IsLockedByController ?? false))
        {
            _externallyLocked = false;
            _hid()?.ClearLockState();
            _presenter.SetPrivacyBlur(false);
            _log("[Display] Active iPhone screen resumed; privacy blur cleared.");
            _stateChanged();
        }
    }
}
