using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// Lock state: tracks whether the iPhone screen is locked (by this controller or detected from the video stream)
// and exposes the lock/unlock actions. The UI reacts to IsLocked to show the privacy blur + unlock notice.
public partial class LockState
{
    private async Task<T> SafeHidAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return default!;
        }
        catch (Exception ex)
        {
            _log($"[HID] {ex.Message}");
            return default!;
        }
    }
}
