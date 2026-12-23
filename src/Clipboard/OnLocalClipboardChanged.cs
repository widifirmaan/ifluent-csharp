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
                if (gen != Volatile.Read(ref _localChangeGeneration))
                {
                    SyncWarning?.Invoke("PC clipboard berubah lagi sebelum capture; perubahan sebelumnya dilewati (debounce).");
                    return;
                }
                var captured = await _pcBridge.CaptureCurrentAsync().ConfigureAwait(false);
                if (captured is null || gen != Volatile.Read(ref _localChangeGeneration))
                {
                    SyncWarning?.Invoke($"Capture clipboard PC dilewati (captured={(captured is null ? "null" : "ada")}, generasi={(gen == Volatile.Read(ref _localChangeGeneration) ? "sama" : "berubah")}).");
                    return;
                }
                SyncWarning?.Invoke($"Clipboard PC berubah ({captured.GetType().Name}); mengirim ke iPhone.");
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
