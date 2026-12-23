using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Clipboard;

namespace iFluent;


public partial class ClipboardServer
{
    private void RecordOwnChange(PasteboardChangeId change)
    {
        if (change.IsEmpty) return;
        lock (_stateLock)
        {
            _ownChanges.Add(change);
            if (_ownChanges.Count > OwnChangesKept)
            {
                _ownChanges.RemoveRange(0, _ownChanges.Count - OwnChangesKept);
            }
        }
    }
}
