using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    public async Task PushCurrentPcClipboardAsync(CancellationToken ct = default)
    {
        var payload = await _pcBridge.CaptureCurrentAsync().ConfigureAwait(false);
        if (payload is not null) await PushPcPayloadAsync(payload, ct).ConfigureAwait(false);
    }
}
