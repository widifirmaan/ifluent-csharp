using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _pcBridge.LocalClipboardChanged -= OnLocalClipboardChanged;
        await StopAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}
