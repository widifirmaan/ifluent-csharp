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
    // Proses ini memantau stream tetap hidup: mengecek black-screen/lock dan meminta keyframe
    // bila frame berhenti mengalir terlalu lama (tanpa memutus sesi; putusnya koneksi dideteksi liveness HTTP/2).
    private async Task RunDisplayLockMonitorLoopAsync(DisplayMediaStreamSession activeDisplay, CancellationToken ct)
    {
        bool everPresented = false;
        long lastPresented = _presenter.FramesPresented;
        long lastProgressMs = Environment.TickCount64;
        long lastKeyframeRequestMs = 0;
        try
        {
            while (!ct.IsCancellationRequested && !_app.IsShuttingDown && ReferenceEquals(_displaySession, activeDisplay))
            {
                // Poll faster until the first frame is on screen so keyframe retries stay responsive.
                await Task.Delay(everPresented ? 1000 : 250, ct).ConfigureAwait(false);
                if (!ReferenceEquals(_displaySession, activeDisplay) || _app.IsShuttingDown)
                {
                    break;
                }
                _presenter.PollBlackScreenCheck();

                long now = Environment.TickCount64;
                long presented = _presenter.FramesPresented;
                if (presented != lastPresented)
                {
                    lastPresented = presented;
                    lastProgressMs = now;
                    lastKeyframeRequestMs = 0;
                    if (presented > 0)
                    {
                        everPresented = true;
                    }
                    continue;
                }

                if (IsIphoneLocked || IsUnlocking || _presenter.IsExternalBlackScreenLocked)
                {
                    lastProgressMs = now;
                    lastKeyframeRequestMs = 0;
                    continue;
                }

                long stalledMs = now - lastProgressMs;
                // Before the first frame reaches the screen, keep asking for a keyframe: iOS
                // starts the stream with P-frames that the fresh decoder must drop.
                long keyframeThresholdMs = everPresented ? 8000 : 750;
                long keyframeRetryMs = everPresented ? 8000 : 500;
                if (stalledMs >= keyframeThresholdMs &&
                    (lastKeyframeRequestMs == 0 || now - lastKeyframeRequestMs >= keyframeRetryMs))
                {
                    if (lastKeyframeRequestMs == 0 || now - lastKeyframeRequestMs >= 60000)
                    {
                        _app.Log($"[Display] Tidak ada frame baru {stalledMs / 1000.0:F1}s (frames={presented}, firstFrame={everPresented}, locked={IsIphoneLocked}, dimmed={IsScreenDimmed}, unlocking={IsUnlocking}); minta keyframe (ambang={keyframeThresholdMs}ms, retry={keyframeRetryMs}ms).");
                    }
                    lastKeyframeRequestMs = now;
                    _ = activeDisplay.RequestKeyframeAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _app.Log($"[Display] Lock monitor loop failed: {ex.Message}");
        }
    }
}
