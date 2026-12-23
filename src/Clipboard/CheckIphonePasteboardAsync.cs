using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private async Task CheckIphonePasteboardAsync(CancellationToken ct)
    {
        await _checkLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // promiseSecondary returns the primary type of each item at once; a picture that only
            // exists inside a rich representation (Notes) is not pulled (that stalls the daemon).
            var snapshot = await PullSnapshotAsync(PasteboardDataPolicy.PromiseSecondary, ct).ConfigureAwait(false);
            var change = ChangeId(snapshot);
            if (change is not null && change == _lastChange)
            {
                return;
            }
            _lastChange = change;

            var content = await ExtractIphoneContentAsync(snapshot, ct).ConfigureAwait(false);
            if (content is null)
            {
                return;
            }
            lock (_stateLock)
            {
                if (change is not null && _ownChanges.Contains(change.Value))
                {
                    return;
                }
                var now = DateTimeOffset.UtcNow;
                PruneRecentHostContentLocked(now);
                if (_recentHostContent.ContainsKey(Fingerprint(content.Value.Bytes)))
                {
                    return;
                }
            }
            await ApplyIphoneContentAsync(content.Value, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            SyncWarning?.Invoke($"iPhone clipboard check skipped: {ex.Message}");
        }
        finally
        {
            _checkLock.Release();
        }
    }
}
