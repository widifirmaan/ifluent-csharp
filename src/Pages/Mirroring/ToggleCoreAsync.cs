using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// Lock state: tracks whether the iPhone screen is locked (by this controller or detected from the video stream)
// and exposes the lock/unlock actions. The UI reacts to IsLocked to show the privacy blur + unlock notice.
public partial class LockState
{
    private async Task ToggleCoreAsync(HidController hid)
    {
        var ct = _lifetimeToken();
        if (IsLocked)
        {
            _unlockInProgress = true;
            _presenter.SetPrivacyBlur(true);
            _presenter.SuppressExternalLockTransitions(suppressDetectMs: 9000, suppressClearMs: 9000);
            _stateChanged();
            try
            {
                StoredDeviceRecord? pinRecord = _pinRecord();
                bool hasPin = pinRecord is not null && !pinRecord.NoPin && !string.IsNullOrWhiteSpace(pinRecord.Pin);
                bool unlockSucceeded;

                if (hasPin && pinRecord is not null)
                {
                    _log("[HID] Unlock requested  -  waking iPhone and running Auto-Unlock PIN...");
                    unlockSucceeded = await SafeHidAsync(() => hid.TryAutoUnlockWithPinAsync(
                        pinRecord.Pin,
                        pinRecord.NoPin,
                        ct,
                        _log,
                        allowRepeatAfterManualLock: true)).ConfigureAwait(false);
                    try { await Task.Delay(320, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
                }
                else
                {
                    _log("[HID] Unlock requested (no saved PIN)  -  waking iPhone and swiping up...");
                    unlockSucceeded = await SafeHidAsync(async () =>
                    {
                        await hid.PressButtonAsync(IndigoButtonKind.Wake, holdMs: 65, ct).ConfigureAwait(false);
                        await Task.Delay(900, ct).ConfigureAwait(false);
                        await hid.SwipeUnlockFromBottomAsync(_rotationDegrees(), ct).ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);
                }

                if (unlockSucceeded)
                {
                    _externallyLocked = false;
                    hid.ClearLockState();
                    _presenter.ResetExternalLockState();
                    _presenter.SuppressExternalLockTransitions(suppressDetectMs: 1200);
                    _presenter.SetPrivacyBlur(false);
                    if (_display() is { } disp)
                    {
                        try { await disp.RequestKeyframeAsync().ConfigureAwait(false); } catch { }
                    }
                }
                else
                {
                    _presenter.SuppressExternalLockTransitions(suppressDetectMs: 1200);
                }
            }
            finally
            {
                _unlockInProgress = false;
                _stateChanged();
            }
            return;
        }

        _presenter.SuppressExternalLockTransitions(suppressDetectMs: 2200, suppressClearMs: 2200);
        _presenter.SetPrivacyBlur(true);
        await SafeHidAsync(async () =>
        {
            if (await hid.LockScreenAsync(force: true, ct: ct).ConfigureAwait(false))
            {
                _externallyLocked = false;
                _log("[HID] Locked iPhone screen.");
            }
            else if (!_externallyLocked)
            {
                _presenter.SetPrivacyBlur(false);
            }
        }).ConfigureAwait(false);
        _stateChanged();
    }
}
