using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private async Task<byte[]?> ResolveBytesAsync(PasteboardItem item, string uti, string displayName, CancellationToken ct)
    {
        var entry = item.Data.FirstOrDefault(e => string.Equals(e.Uti, uti, StringComparison.Ordinal));
        if (entry?.Payload is PasteboardPayload.Inline inline)
        {
            return inline.Bytes;
        }
        long? expected = (entry?.Payload as PasteboardPayload.Promised)?.Size;
        var progress = expected.HasValue
            ? CreateThrottledProgressReporter(ClipboardTransferDirection.DownloadFromIphone, displayName, expected.Value)
            : null;
        try
        {
            await using var client = await OpenPasteboardClientAsync(ct).ConfigureAwait(false);
            return await client.ResolveAsync(item.Index, uti, ct: ct, expectedBytes: expected, onProgress: progress).ConfigureAwait(false);
        }
        finally
        {
            if (progress is not null) EmitTransferInactive();
        }
    }
}
