using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    public async Task StartAsync(CancellationToken ct = default)
    {
        if (_started || _disposed) return;
        _started = true;
        _inbox.PruneOlderThan(TimeSpan.FromHours(12));
        await _pcBridge.StartWatchingAsync().ConfigureAwait(false);
        _ = Task.Run(() => WatchIphoneAsync(_cts.Token));
    }
}
