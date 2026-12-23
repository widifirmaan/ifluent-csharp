using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    // Sends one PNG (e.g. a screenshot) to both the iPhone pasteboard and the PC clipboard.
    public async Task PushImagePngToBothAsync(byte[] pngBytes, string? fileName = null, CancellationToken ct = default)
    {
        if (pngBytes is null || pngBytes.Length == 0) return;
        var now = DateTimeOffset.UtcNow;
        string hash = LoopGuard.ComputePayloadHash(pngBytes, "image");
        await _pcBridge.SetBitmapAsync(pngBytes).ConfigureAwait(false);
        _loopGuard.RecordSync(hash, ClipboardOrigin.Pc, now);

        string label = string.IsNullOrWhiteSpace(fileName) ? "Screenshot" : fileName;
        var progress = CreateThrottledProgressReporter(ClipboardTransferDirection.UploadToIphone, label, pngBytes.Length);
        PasteboardChangeId cc;
        try
        {
            cc = await SetOnIphoneAsync(rpc => rpc.SetImageFileAsync(pngBytes, PasteboardUtis.Png, label, ct: ct, onProgress: progress),
                Fingerprint(pngBytes), ct).ConfigureAwait(false);
        }
        finally
        {
            if (progress is not null) EmitTransferInactive();
        }
        RecordOwnChange(cc);
        AddHistory(new ClipboardHistoryEntry(Guid.NewGuid(), ClipboardOrigin.Pc, ClipboardContentKind.Image,
            label, FormatSize(pngBytes.Length), pngBytes, null, PasteboardUtis.Png, now));
    }
}
