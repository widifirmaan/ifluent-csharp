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
    // Proses ini menjaga iOS tetap percaya ada keyboard eksternal selama sesi hidup (supaya on-screen keyboard tidak muncul).
    private async Task RunKeyboardPresenceLoopAsync(HidController hid, IphoneSession session, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(KeyboardPresencePulseMs, ct).ConfigureAwait(false);
                if (!ReferenceEquals(Volatile.Read(ref _hid), hid) || !ReferenceEquals(_session, session))
                {
                    return;
                }
                try
                {
                    await hid.PulseKeyboardPresenceAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
