using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private void PruneRecentHostContentLocked(DateTimeOffset now)
    {
        foreach (var key in _recentHostContent.Where(kv => now - kv.Value > EchoWindow).Select(kv => kv.Key).ToList())
        {
            _recentHostContent.Remove(key);
        }
    }
}
