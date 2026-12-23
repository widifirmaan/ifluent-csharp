using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    public static string? FindPrimaryFileUti(PasteboardItem item, bool hasExplicitFilename = false)
    {
        bool hasFileMeta = hasExplicitFilename
            || PasteboardUtis.ExtractItemFilename(item) is not null
            || item.Types.Contains(PasteboardUtis.FileUrl, StringComparer.OrdinalIgnoreCase)
            || item.Types.Contains(PasteboardUtis.PromisedSuggestedFileName, StringComparer.OrdinalIgnoreCase)
            || item.Types.Contains(PasteboardUtis.Filename, StringComparer.OrdinalIgnoreCase)
            || item.Types.Contains(PasteboardUtis.FinodeFile, StringComparer.OrdinalIgnoreCase)
            || item.Types.Contains(PasteboardUtis.FinderNoderef, StringComparer.OrdinalIgnoreCase);

        foreach (string uti in item.Types)
        {
            if (PasteboardUtis.IsInternalReferenceUti(uti) || PasteboardUtis.IsGenericDataUti(uti)) continue;
            if (PasteboardUtis.TextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase) ||
                PasteboardUtis.RichTextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase)) continue;
            if (PasteboardUtis.IsImageUti(uti)) continue;
            if (!string.Equals(PasteboardUtis.ExtensionForUti(uti), ".bin", StringComparison.OrdinalIgnoreCase))
            {
                return uti;
            }
        }
        if (hasFileMeta && FindBestImageUti(item) is { } imgFileUti) return imgFileUti;
        bool hasImage = FindBestImageUti(item) is not null;
        bool hasText = item.Types.Any(t => PasteboardUtis.TextUtis.Contains(t, StringComparer.OrdinalIgnoreCase) ||
                                           PasteboardUtis.RichTextUtis.Contains(t, StringComparer.OrdinalIgnoreCase));
        foreach (string uti in item.Types)
        {
            if (PasteboardUtis.IsInternalReferenceUti(uti)) continue;
            if (PasteboardUtis.TextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase) ||
                PasteboardUtis.RichTextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase))
            {
                if (!hasFileMeta) continue;
            }
            if (PasteboardUtis.IsImageUti(uti) && !hasFileMeta) continue;
            if (!hasFileMeta && (hasImage || hasText)) continue;
            return uti;
        }
        return null;
    }
}
