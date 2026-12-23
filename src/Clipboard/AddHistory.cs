using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    internal void AddHistory(ClipboardHistoryEntry entry)
    {
        var stored = entry.RawPayload.Length > MaxHistoryPayloadBytesPerItem ? entry with { RawPayload = [] } : entry;
        lock (History)
        {
            History.Insert(0, stored);
            while (History.Count > MaxHistoryItems) History.RemoveAt(History.Count - 1);
            long total = 0;
            for (int i = 0; i < History.Count; i++) total += History[i].RawPayload.Length;
            for (int i = History.Count - 1; i >= 0 && total > MaxHistoryTotalPayloadBytes; i--)
            {
                int len = History[i].RawPayload.Length;
                if (len == 0) continue;
                total -= len;
                History[i] = History[i] with { RawPayload = [] };
            }
        }
        ItemSynced?.Invoke(stored);
    }
}
