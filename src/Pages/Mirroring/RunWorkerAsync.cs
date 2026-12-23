using iFluent.Services;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// Touch and keyboard input forwarding: maps UI gestures to HID reports on a single ordered command queue.
// Moves are coalescible (dropped when the queue is full); down/up always wait for room so taps never stick.
public partial class InputForwarder
{
    private async Task RunWorkerAsync(CancellationToken ct)
    {
        try
        {
            await foreach (Func<Task> work in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    break;
                }
                await SafeHidAsync(work).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _queue.Writer.TryComplete();
            while (_queue.Reader.TryRead(out var leftover))
            {
                try { await leftover().ConfigureAwait(false); } catch { }
            }
        }
    }
}
