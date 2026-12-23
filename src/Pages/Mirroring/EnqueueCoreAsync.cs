using iFluent.Services;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// Touch and keyboard input forwarding: maps UI gestures to HID reports on a single ordered command queue.
// Moves are coalescible (dropped when the queue is full); down/up always wait for room so taps never stick.
public partial class InputForwarder
{
    private async Task EnqueueCoreAsync(Func<Task> action, bool allowDropWhenFull)
    {
        if (_disposed || _lifetimeToken().IsCancellationRequested)
        {
            return;
        }
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<Task> wrapped = async () =>
        {
            try
            {
                if (_disposed || _lifetimeToken().IsCancellationRequested)
                {
                    return;
                }
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log($"[HID] Command failed: {ex.Message}");
            }
            finally
            {
                tcs.TrySetResult();
            }
        };

        if (allowDropWhenFull)
        {
            if (!_queue.Writer.TryWrite(wrapped))
            {
                tcs.TrySetResult();
            }
            return;
        }

        try
        {
            await _queue.Writer.WriteAsync(wrapped, _lifetimeToken()).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            tcs.TrySetResult();
            return;
        }
        catch (System.Threading.Channels.ChannelClosedException)
        {
            tcs.TrySetResult();
            return;
        }
        await tcs.Task.ConfigureAwait(false);
    }
}
