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
    // Proses ini menghubungkan ke iPhone lewat Wi-Fi Lokal atau Tailscale lalu menyalakan semua layanan.
    // Jika satu percobaan gagal, dicoba ulang sesuai maxAttempts dengan jeda 1.4 detik.
    // Jika semua percobaan gagal, status kembali Idle dan banner peringatan ditampilkan.
    public async Task ConnectWifiRecordAsync(
        StoredDeviceRecord record,
        int maxAttempts = 1,
        bool forceTailscaleOverride = false)
    {
        // Single-flight: only start if no other connect attempt is live.
        if (Interlocked.CompareExchange(ref _connectInFlight, 1, 0) != 0)
        {
            _app.Log("[Session] Connect skipped: another connect attempt is already running.");
            return;
        }

        CancellationTokenSource? attemptCts = null;
        bool lockTaken = false;
        try
        {
            CancelInFlightConnect();
            attemptCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _connectAttemptCts = attemptCts;
            await _transitionLock.WaitAsync(_lifetimeCts.Token).ConfigureAwait(false);
            lockTaken = true;
            await TeardownLocked(allowAutoLock: false).ConfigureAwait(false);
            SetStatus(ConnectionPhase.SearchingWifi, "Searching via Wi-Fi Lokal...", 5);

            if (_app.TailscaleStatus is null || !_app.TailscaleStatus.Peers.Any(p => p.IsIos && p.Online))
            {
                try
                {
                    using var tsCts = CancellationTokenSource.CreateLinkedTokenSource(attemptCts.Token);
                    tsCts.CancelAfter(TimeSpan.FromMilliseconds(2200));
                    await _app.RefreshTailscaleAsync().ConfigureAwait(false);
                }
                catch
                {
                }
            }

            var prefs = _app.Preferences.Current;
            bool tsLoggedIn = _app.TailscaleStatus?.IsLoggedIn == true;
            string? livePeerIp = _app.TailscaleStatus?.Peers.FirstOrDefault(p => p.IsIos && p.Online)?.Ipv4;
            string? fallbackTsIp = livePeerIp ?? prefs.DefaultTailscaleIp ?? record.TailscaleIp;

            var wirelessOpts = new ConnectWirelessOptions(
                TailscaleEnabled: forceTailscaleOverride || prefs.TailscaleEnabled || tsLoggedIn,
                PreferTailscale: forceTailscaleOverride || prefs.PreferTailscaleOverLan,
                TailscaleOnly: forceTailscaleOverride,
                OverrideTailscaleIp: fallbackTsIp);

            IphoneSession? session = null;
            Exception? lastConnectEx = null;
            for (int attempt = 1; attempt <= Math.Max(1, maxAttempts); attempt++)
            {
                try
                {
                    using var connectTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(attemptCts.Token);
                    connectTimeoutCts.CancelAfter(TimeSpan.FromSeconds(24));

                    session = await ConnectionWireless.ConnectAsync(
                        _vault,
                        _hostName,
                        record,
                        wirelessOpts,
                        (pct, msg) => SetStatus(_phase, msg, pct),
                        connectTimeoutCts.Token).ConfigureAwait(false);
                    break;
                }
                catch (OperationCanceledException) when (attemptCts.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (attempt < maxAttempts)
                {
                    lastConnectEx = ex;
                    _app.Log($"[Wireless] Attempt {attempt} missed ({ex.Message}); retrying in 1.4s...");
                    await Task.Delay(1400, attemptCts.Token).ConfigureAwait(false);
                }
            }

            if (session is null)
            {
                throw lastConnectEx ?? new TimeoutException("Could not connect to iPhone over Wi-Fi or Tailscale.");
            }

            attemptCts.Token.ThrowIfCancellationRequested();
            if (_app.Onboarding.IsFlowActive)
            {
                try { await session.DisposeAsync().ConfigureAwait(false); } catch { }
                _app.Log("[Session] Wi-Fi connect dropped: USB onboarding started.");
                return;
            }
            try
            {
                await AttachLiveServicesLocked(session, isWifiAutoUnlock: true, attemptCts.Token).ConfigureAwait(false);
            }
            catch
            {
                try { await session.DisposeAsync().ConfigureAwait(false); } catch { }
                throw;
            }
            _app.RefreshSavedDevices();

            string via = session.Device.Transport == ConnectionTransportKind.Tailscale ? "Tailscale" : "Wi-Fi Lokal";
            _app.Log($"[Session] Connected over {via} ({session.Device.Name}).");
        }
        catch (OperationCanceledException) when (attemptCts?.IsCancellationRequested == true)
        {
        }
        catch (OperationCanceledException)
        {
            _app.RefreshSavedDevices();
            SetStatus(ConnectionPhase.Idle, string.Empty, 0);
            _app.Log("[Wireless Timeout] Connect attempt timed out.");
        }
        catch (Exception ex)
        {
            _app.RefreshSavedDevices();
            SetStatus(ConnectionPhase.Idle, string.Empty, 0);
            _app.Log($"[Wireless Timeout/Error] {ex.Message}");
        }
        finally
        {
            if (attemptCts is not null && ReferenceEquals(_connectAttemptCts, attemptCts))
            {
                _connectAttemptCts = null;
            }
            attemptCts?.Dispose();
            Volatile.Write(ref _connectInFlight, 0);
            if (lockTaken)
            {
                _transitionLock.Release();
            }
        }
    }
}
