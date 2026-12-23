using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    public static string? FindBestImageUti(PasteboardItem item)
    {
        foreach (string uti in PasteboardUtis.ImageUtis)
        {
            if (item.Types.Contains(uti, StringComparer.OrdinalIgnoreCase)) return uti;
        }
        return null;
    }
}
