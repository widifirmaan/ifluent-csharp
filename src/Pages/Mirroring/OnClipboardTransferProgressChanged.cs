using iFluent.Services;
using System.Collections.ObjectModel;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Plist;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.AppleProtocol.Services.DisplayStream;
using IphoneFluent.AppleProtocol.Tunnel;
using IphoneFluent.Clipboard;
using IphoneFluent.Media;
using Microsoft.UI.Dispatching;

namespace iFluent.Pages.Mirroring;

// The mirroring page logic: owns the live IphoneSession, display/audio stream, HID, orientation, clipboard server.
// It connects over Wi-Fi/Tailscale (ConnectionWireless), starts mirroring, forwards input (InputForwarder),
// handles lock state (LockState) and keeps the stream alive with retries.
public sealed partial class MirroringController : IAsyncDisposable
{
    private void OnClipboardTransferProgressChanged(ClipboardTransferProgress p)
    {
        if (!p.IsActive || p.TotalBytes <= 0)
        {
            if (!_isClipboardTransferActive) return;
            _isClipboardTransferActive = false;
            _clipboardTransferTitle = string.Empty;
            _clipboardTransferDetail = string.Empty;
            _clipboardTransferPercent = 0;
            RaiseStateChanged();
            return;
        }

        double pct = Math.Clamp(p.BytesTransferred * 100.0 / p.TotalBytes, 0, 100);
        _clipboardTransferTitle = "Syncing Clipboard";
        _clipboardTransferDetail = $"{p.FileName} ({p.BytesTransferred / (1024.0 * 1024.0):F2} / {p.TotalBytes / (1024.0 * 1024.0):F2} MB)";
        _clipboardTransferPercent = pct;
        _isClipboardTransferActive = true;
        RaiseStateChanged();
    }
}
