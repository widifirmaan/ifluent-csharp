using IphoneFluent.AppleProtocol;
using IphoneFluent.Clipboard;

namespace iFluent.Pages.Mirroring;

// Starts clipboard sync for a live session. ClipboardSync runs on its own token so it stops
// cleanly when the session is torn down.
public sealed partial class MirroringController : IAsyncDisposable
{
    private async Task AttachClipboardLocked(IphoneSession session, CancellationToken ct)
    {
        var sync = new ClipboardSync(
            session,
            _clipboardBridge,
            _inboxWriter,
            msg => _app.Log(msg),
            OnClipboardTransferProgressChanged);
        _clipboard = sync;
        try
        {
            await sync.StartAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _app.Log($"[Clipboard] Gagal memulai clipboard sync: {ex.Message}");
            Interlocked.CompareExchange(ref _clipboard, null, sync);
            try { await sync.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }
}
