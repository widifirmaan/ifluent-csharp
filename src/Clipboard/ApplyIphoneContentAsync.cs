using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private async Task ApplyIphoneContentAsync(IphoneContent content, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        switch (content.Kind)
        {
            case ClipboardContentKind.File:
            {
                string hash = LoopGuard.ComputePayloadHash(content.Bytes, "file");
                if (_loopGuard.ShouldSuppressEcho(hash, ClipboardOrigin.IPhone, now))
                {
                    SyncWarning?.Invoke("File dari iPhone dilewati: isi sama dengan yang baru saja dikirim dari PC (pencegah pantulan).");
                    return;
                }
                string path = await _inbox.WriteAtomicAsync(content.Bytes, content.Uti, content.FileName, ct).ConfigureAwait(false);
                byte[]? preview = PasteboardUtis.IsImageUti(content.Uti)
                    ? await ImageTranscoder.TryTranscodeToPngAsync(content.Bytes).ConfigureAwait(false)
                    : null;
                await _pcBridge.SetFileAsync(path, preview).ConfigureAwait(false);
                _loopGuard.RecordSync(hash, ClipboardOrigin.IPhone, now);
                if (preview is { Length: > 0 })
                {
                    _loopGuard.RecordSync(LoopGuard.ComputePayloadHash(preview, "image"), ClipboardOrigin.IPhone, now);
                }
                AddHistory(new ClipboardHistoryEntry(Guid.NewGuid(), ClipboardOrigin.IPhone, ClipboardContentKind.File,
                    Path.GetFileName(path), FormatSize(content.Bytes.Length), preview ?? [], path, content.Uti, now));
                SyncWarning?.Invoke($"File dari iPhone ({Path.GetFileName(path)}, {content.Bytes.Length} B) diterapkan ke clipboard PC lewat inbox.");
                break;
            }
            case ClipboardContentKind.Image:
            {
                string hash = LoopGuard.ComputePayloadHash(content.Bytes, "image");
                string fileHash = LoopGuard.ComputePayloadHash(content.Bytes, "file");
                if (_loopGuard.ShouldSuppressEcho(hash, ClipboardOrigin.IPhone, now) ||
                    _loopGuard.ShouldSuppressEcho(fileHash, ClipboardOrigin.IPhone, now))
                {
                    SyncWarning?.Invoke("Gambar dari iPhone dilewati: isi sama dengan yang baru saja dikirim dari PC (pencegah pantulan).");
                    return;
                }
                byte[] png = string.Equals(content.Uti, PasteboardUtis.Png, StringComparison.OrdinalIgnoreCase)
                    ? content.Bytes
                    : await ImageTranscoder.TryTranscodeToPngAsync(content.Bytes).ConfigureAwait(false) ?? [];
                string ext = PasteboardUtis.ExtensionForUti(content.Uti);
                if (string.Equals(ext, ".bin", StringComparison.OrdinalIgnoreCase)) ext = ".png";
                string name = string.IsNullOrWhiteSpace(content.FileName)
                    ? $"iPhone-image-{now.ToLocalTime():yyyyMMdd-HHmmss}{ext}"
                    : Path.GetFileName(content.FileName);
                string path = await _inbox.WriteAtomicAsync(content.Bytes, content.Uti, name, ct).ConfigureAwait(false);
                await _pcBridge.SetFileAsync(path, png.Length > 0 ? png : null).ConfigureAwait(false);
                _loopGuard.RecordSync(hash, ClipboardOrigin.IPhone, now);
                _loopGuard.RecordSync(fileHash, ClipboardOrigin.IPhone, now);
                AddHistory(new ClipboardHistoryEntry(Guid.NewGuid(), ClipboardOrigin.IPhone, ClipboardContentKind.Image,
                    Path.GetFileName(path), FormatSize(content.Bytes.Length), png, path, content.Uti, now));
                SyncWarning?.Invoke($"Gambar dari iPhone ({Path.GetFileName(path)}, {content.Bytes.Length} B, png={(png.Length > 0 ? "ya" : "tidak")}) diterapkan ke clipboard PC.");
                break;
            }
            case ClipboardContentKind.Text:
            {
                string hash = LoopGuard.ComputePayloadHash(content.Bytes, "text");
                if (_loopGuard.ShouldSuppressEcho(hash, ClipboardOrigin.IPhone, now))
                {
                    SyncWarning?.Invoke("Teks dari iPhone dilewati: isi sama dengan yang baru saja dikirim dari PC (pencegah pantulan).");
                    return;
                }
                await _pcBridge.SetTextAsync(Encoding.UTF8.GetString(content.Bytes)).ConfigureAwait(false);
                _loopGuard.RecordSync(hash, ClipboardOrigin.IPhone, now);
                AddHistory(new ClipboardHistoryEntry(Guid.NewGuid(), ClipboardOrigin.IPhone, ClipboardContentKind.Text,
                    TruncatePreview(Encoding.UTF8.GetString(content.Bytes)), $"{content.Bytes.Length} B", content.Bytes, null,
                    PasteboardUtis.Utf8PlainText, now));
                SyncWarning?.Invoke($"Teks dari iPhone ({content.Bytes.Length} B) diterapkan ke clipboard PC.");
                break;
            }
        }
    }
}
