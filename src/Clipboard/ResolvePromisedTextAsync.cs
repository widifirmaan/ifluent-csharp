using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private async Task<string?> ResolvePromisedTextAsync(PasteboardItem item, CancellationToken ct)
    {
        foreach (string uti in PasteboardUtis.TextUtis.Concat(PasteboardUtis.RichTextUtis))
        {
            if (!item.Types.Contains(uti, StringComparer.Ordinal)) continue;
            byte[]? bytes = await ResolveBytesAsync(item, uti, uti, ct).ConfigureAwait(false);
            if (bytes is not { Length: > 0 }) continue;
            string? s = PasteboardUtis.TextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase)
                ? PasteboardUtis.DecodeTextBytes(uti, bytes)
                : PasteboardUtis.TryRichBytesToPlainText(uti, bytes);
            if (!string.IsNullOrEmpty(s)) return s;
        }
        return null;
    }
}
