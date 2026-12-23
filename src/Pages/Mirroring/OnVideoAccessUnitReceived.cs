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
    private void OnVideoAccessUnitReceived(VideoAccessUnit au)
    {
        Trace.Step("src/Pages/Mirroring/OnVideoAccessUnitReceived.cs:21", "enter method");
        if (!_hasFirstVideoFrame && au.IsKeyframe)
        {
            // The stream opens with P-frames that a fresh decoder must drop. Reporting ready on
            // those hid the connection modal and showed a black mirror for seconds while touch
            // was already working. Wait for the first keyframe instead.
            Trace.Step("src/Pages/Mirroring/OnVideoAccessUnitReceived.cs:23", "enter if");
            _hasFirstVideoFrame = true;
            RaiseStateChanged();
        }
        var crop = new VideoCropRect((int)au.Trim.Left, (int)au.Trim.Top, (int)au.Trim.Right, (int)au.Trim.Bottom);
        _presenter.SubmitFrame(
            au.AnnexBData,
            au.Codec == VideoCodecKind.Hevc,
            au.CodedWidth,
            au.CodedHeight,
            crop,
            (long)au.RtpTimestamp * 1000L / 9L,
            au.IsKeyframe);
    }
}
