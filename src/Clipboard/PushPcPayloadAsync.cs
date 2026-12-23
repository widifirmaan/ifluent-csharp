using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private async Task PushPcPayloadAsync(PcClipboardPayload payload, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        switch (payload)
        {
            case PcClipboardPayload.Skipped skipped:
                SyncWarning?.Invoke(skipped.Reason);
                break;
            case PcClipboardPayload.Text text:
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(text.Value);
                string hash = LoopGuard.ComputePayloadHash(utf8, "text");
                if (_loopGuard.ShouldSuppressEcho(hash, ClipboardOrigin.Pc, now)) return;
                PasteboardChangeId cc = await SetOnIphoneAsync(rpc => text.IsWebLink
                    ? rpc.SetWebLinkAsync(text.Value, ct: ct)
                    : rpc.SetTextAsync(text.Value, ct: ct), Fingerprint(utf8), ct).ConfigureAwait(false);
                RecordOwnChange(cc);
                _loopGuard.RecordSync(hash, ClipboardOrigin.Pc, now);
                AddHistory(new ClipboardHistoryEntry(Guid.NewGuid(), ClipboardOrigin.Pc, ClipboardContentKind.Text,
                    TruncatePreview(text.Value), $"{utf8.Length} B", utf8, null,
                    text.IsWebLink ? PasteboardUtis.Url : PasteboardUtis.Utf8PlainText, now));
                break;
            }
            case PcClipboardPayload.Image img:
            {
                string hash = LoopGuard.ComputePayloadHash(img.PngBytes, "image");
                if (_loopGuard.ShouldSuppressEcho(hash, ClipboardOrigin.Pc, now)) return;
                string label = string.IsNullOrWhiteSpace(img.SuggestedName)
                    ? $"clipboard-image-{now.ToLocalTime():yyyyMMdd-HHmmss}.png"
                    : img.SuggestedName;
                var progress = CreateThrottledProgressReporter(ClipboardTransferDirection.UploadToIphone, label, img.PngBytes.Length);
                PasteboardChangeId cc;
                try
                {
                    cc = await SetOnIphoneAsync(rpc => rpc.SetImageFileAsync(img.PngBytes, PasteboardUtis.Png, label, ct: ct, onProgress: progress),
                        Fingerprint(img.PngBytes), ct).ConfigureAwait(false);
                }
                finally
                {
                    if (progress is not null) EmitTransferInactive();
                }
                RecordOwnChange(cc);
                _loopGuard.RecordSync(hash, ClipboardOrigin.Pc, now);
                AddHistory(new ClipboardHistoryEntry(Guid.NewGuid(), ClipboardOrigin.Pc, ClipboardContentKind.Image,
                    label, FormatSize(img.PngBytes.Length), img.PngBytes, null, PasteboardUtis.Png, now));
                break;
            }
            case PcClipboardPayload.SingleFile file:
            {
                byte[] bytes = file.Bytes;
                string uti = file.Uti;
                string name = file.FileName;
                if (string.Equals(uti, PasteboardUtis.PlainData, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(Path.GetExtension(name), ".zip", StringComparison.OrdinalIgnoreCase) &&
                    bytes.Length > 0)
                {
                    bytes = ZipSingleFile(name, bytes);
                    uti = PasteboardUtis.Zip;
                    name = Path.GetFileNameWithoutExtension(name) + ".zip";
                }
                string hash = LoopGuard.ComputePayloadHash(bytes, "file");
                if (_loopGuard.ShouldSuppressEcho(hash, ClipboardOrigin.Pc, now)) return;
                var progress = CreateThrottledProgressReporter(ClipboardTransferDirection.UploadToIphone, name, bytes.Length);
                PasteboardChangeId cc;
                try
                {
                    cc = await SetOnIphoneAsync(rpc => PasteboardUtis.IsImageUti(uti)
                        ? rpc.SetImageFileAsync(bytes, uti, name, file.TiffTwin, ct: ct, onProgress: progress)
                        : rpc.SetFileAsync(bytes, uti, name, ct: ct, onProgress: progress),
                        Fingerprint(bytes), ct).ConfigureAwait(false);
                }
                finally
                {
                    if (progress is not null) EmitTransferInactive();
                }
                RecordOwnChange(cc);
                _loopGuard.RecordSync(hash, ClipboardOrigin.Pc, now);
                AddHistory(new ClipboardHistoryEntry(Guid.NewGuid(), ClipboardOrigin.Pc, ClipboardContentKind.File,
                    name, FormatSize(bytes.Length), file.PreviewPngBytes ?? [], file.SourceFilePath, uti, now));
                break;
            }
        }
    }
}
