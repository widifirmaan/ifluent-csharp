using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private async Task WatchIphoneAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NotificationProxyClient? notifications = null;
            try
            {
                var stream = await _session.OpenServiceStreamAsync(NotificationProxyClient.RsdServiceName, ct).ConfigureAwait(false);
                notifications = await NotificationProxyClient.CreateAsync(stream, ct).ConfigureAwait(false);
                await notifications.ObserveAsync(PasteboardChangedNotification, ct).ConfigureAwait(false);
                SyncWarning?.Invoke("Listener clipboard iPhone tersambung; memantau com.apple.pasteboard.notify.changed.");

                if (_lastChange is null)
                {
                    // What the device holds when monitoring starts is not a change.
                    var initial = await PullSnapshotAsync(PasteboardDataPolicy.AllPromised, ct).ConfigureAwait(false);
                    _lastChange = ChangeId(initial);
                }
                else
                {
                    await CheckIphonePasteboardAsync(ct).ConfigureAwait(false);
                }

                while (!ct.IsCancellationRequested)
                {
                    var evt = await notifications.ReceiveAsync(ct).ConfigureAwait(false);
                    if (string.Equals(evt.Get("Name")?.AsString(), PasteboardChangedNotification, StringComparison.Ordinal))
                    {
                        await CheckIphonePasteboardAsync(ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                SyncWarning?.Invoke($"Listener clipboard iPhone putus ({ex.Message}); koneksi notification_proxy dibuka ulang dalam 2 detik.");
            }
            finally
            {
                if (notifications is not null)
                {
                    try { await notifications.DisposeAsync().ConfigureAwait(false); } catch { }
                }
            }
            try { await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }
}
