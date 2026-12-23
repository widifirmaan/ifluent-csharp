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
                SyncWarning?.Invoke($"PULL clipboard iPhone: changeCount={change.Value.ChangeCount} sama dengan sebelumnya, tidak ada perubahan.");
                return;
            }
            _lastChange = change;

            var content = await ExtractIphoneContentAsync(snapshot, ct).ConfigureAwait(false);
            if (content is null)
            {
                SyncWarning?.Invoke($"PULL clipboard iPhone: changeCount={change?.ChangeCount.ToString() ?? "n/a"} berubah tetapi isi tidak bisa diekstrak (item={snapshot.Items.Count}).");
                return;
            }
            lock (_stateLock)
            {
                if (change is not null && _ownChanges.Contains(change.Value))
                {
                    SyncWarning?.Invoke($"PULL clipboard iPhone: changeCount={change.Value.ChangeCount} adalah hasil SET dari aplikasi ini; tidak diterapkan ulang.");
                    return;
                }
                var now = DateTimeOffset.UtcNow;
                PruneRecentHostContentLocked(now);
                if (_recentHostContent.ContainsKey(Fingerprint(content.Value.Bytes)))
                {
                    SyncWarning?.Invoke("PULL clipboard iPhone: isi sama dengan yang baru saja dikirim dari PC (pencegah pantulan); tidak diterapkan.");
                    return;
                }
            }
            SyncWarning?.Invoke($"PULL clipboard iPhone: {content.Value.Kind} {content.Value.Bytes.Length} B akan diterapkan ke clipboard PC.");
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
