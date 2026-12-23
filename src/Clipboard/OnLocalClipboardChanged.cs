using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private void OnLocalClipboardChanged()
    {
        if (!_started || _disposed) return;
        long gen = Interlocked.Increment(ref _localChangeGeneration);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(55, _cts.Token).ConfigureAwait(false);
                if (gen != Volatile.Read(ref _localChangeGeneration)) return;
                var captured = await _pcBridge.CaptureCurrentAsync().ConfigureAwait(false);
                if (captured is null || gen != Volatile.Read(ref _localChangeGeneration)) return;
                await PushPcPayloadAsync(captured, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                SyncWarning?.Invoke($"PC->iPhone clipboard sync skipped: {ex.Message}");
            }
        });
    }
}
