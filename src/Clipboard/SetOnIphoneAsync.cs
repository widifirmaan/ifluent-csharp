using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private async Task<PasteboardChangeId> SetOnIphoneAsync(Func<PasteboardServiceClient, Task<PasteboardChangeId>> operation, string fingerprint, CancellationToken ct)
    {
        lock (_stateLock)
        {
            _recentHostContent[fingerprint] = DateTimeOffset.UtcNow;
        }
        await _setLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var client = await OpenPasteboardClientAsync(ct).ConfigureAwait(false);
            PasteboardChangeId cc = await operation(client).ConfigureAwait(false);
            lock (_stateLock)
            {
                // The pasteboard changed now, not when the SET was sent.
                _recentHostContent[fingerprint] = DateTimeOffset.UtcNow;
            }
            return cc;
        }
        finally
        {
            _setLock.Release();
        }
    }
}
