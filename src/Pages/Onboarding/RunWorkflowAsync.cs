using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent.Pages.Onboarding;

// USB onboarding: the modal workflow shown when an iPhone is plugged in via USB.
// Trust confirmation -> full reset (app data, Wi-Fi, notifications) -> PIN prompt -> Tailscale prompt ->
// USB provisioning (Lockdown, Wi-Fi sync, Developer Mode, RemotePairing, DDI, tunnel) ->
// "unplug USB" -> automatic Wi-Fi connect and mirror after unplug.
public partial class OnboardingController
{
    private async Task RunWorkflowAsync(uint initialUsbDeviceId, string udid, CancellationTokenSource flowCts)
    {
        CancellationToken flowToken = flowCts.Token;

        try
        {
            await _app.Mirror.TeardownForOnboardingAsync(flowToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CleanupFlow(flowCts);
            return;
        }
        catch (Exception ex)
        {
            _app.Log($"[USB Setup] Teardown before setup failed: {ex.Message}");
            CleanupFlow(flowCts);
            return;
        }

        try
        {
            _app.Mirror.SetExternalStatus(ConnectionPhase.UsbDetected, "USB iPhone detected. Waiting for Trust on iPhone...", 5);
            _app.Log($"[USB Setup] Workflow mulai untuk {AppController.ShortUdid(udid)} (DeviceID={initialUsbDeviceId}): teardown selesai, menunggu Trust.");

            // Start waiting for the iPhone Trust prompt in parallel; the dialog's Yes button stays
            // disabled until the user taps Trust on the iPhone.
            var trustFlow = new PairingFlow(_app.Vault);
            Task<bool> trustTask = trustFlow.EnsureUsbTrustAsync(initialUsbDeviceId, udid, flowToken);
            bool confirmed = await _prompts.ConfirmResetAsync(udid, trustTask, flowToken).ConfigureAwait(false);
            if (!confirmed)
            {
                lock (_sync)
                {
                    if (string.Equals(_activeUsbUdid, udid, StringComparison.OrdinalIgnoreCase))
                    {
                        _usbDeclinedOnCurrentPlug = true;
                    }
                }
                _app.Mirror.SetExternalStatus(ConnectionPhase.Idle, string.Empty, 0);
                _app.Log($"[USB Setup] User menolak reset & setup untuk {AppController.ShortUdid(udid)}; status kembali Idle.");
                try { flowCts.Cancel(); } catch { }
                return;
            }
            _app.Log("[USB Setup] User menyetujui reset & setup; mereset vault, preferensi, clipboard inbox, dan log.");

            // Reset every piece of app state first: vault (Wi-Fi/RemotePairing/PIN), notification history,
            // clipboard inbox, preferences and logs. USB trust is kept.
            await OnboardingReset.ResetAllAsync(_app, flowToken).ConfigureAwait(false);

            string deviceName = "iPhone";

            // Step 2: Auto-Unlock PIN entry.
            _app.Mirror.SetExternalStatus(ConnectionPhase.WaitingForPinSetup, "Enter iPhone passcode for Wi-Fi auto-unlock...", 92);
            _app.Log("[USB Setup] Meminta PIN auto-unlock (boleh kosong / no passcode).");
            (string? pin, bool noPin) = await _prompts.PromptPinAsync(udid, deviceName, flowToken).ConfigureAwait(false);
            _app.Vault.SaveDevicePin(udid, pin, noPin);
            _app.RefreshSavedDevices();
            _app.Log($"[USB Setup] PIN disimpan (noPin={noPin}).");

            // Step 3: Optional Tailscale toggle (only when Windows is logged in to Tailscale).
            TailscaleStatusSnapshot tsSnap = await _app.RefreshTailscaleAsync().ConfigureAwait(false);
            if (tsSnap.IsLoggedIn && !flowToken.IsCancellationRequested)
            {
                _app.Log($"[USB Setup] Tailscale login terdeteksi ({tsSnap.AccountLabel ?? "akun tanpa label"}); menampilkan dialog Tailscale.");
                _app.Mirror.SetExternalStatus(ConnectionPhase.ProvisioningWifiAndDdi, "Configure Tailscale access...", 94);
                TailscaleSetupResult tsChoice = await _prompts.PromptTailscaleAsync(tsSnap, flowToken).ConfigureAwait(false);
                if (tsChoice.Saved)
                {
                    _app.UpdateTailscaleSettings(tsChoice.Enabled, tsChoice.PreferOverLan, tsChoice.SelectedIp);
                    _app.Log($"[USB Setup] Pengaturan Tailscale disimpan: enabled={tsChoice.Enabled}, preferOverLan={tsChoice.PreferOverLan}, ip={tsChoice.SelectedIp ?? "none"}.");
                }
                else
                {
                    _app.Log("[USB Setup] Dialog Tailscale ditutup tanpa disimpan; preferensi Tailscale tidak berubah.");
                }
            }
            else
            {
                _app.Log("[USB Setup] Tailscale tidak login; dialog Tailscale dilewati.");
            }

            // Step 4: USB provisioning (Wi-Fi path) with Retry on user-action failures.
            while (!flowToken.IsCancellationRequested)
            {
                uint? currentUsbId = await ResolveActiveUsbDeviceIdAsync(udid, initialUsbDeviceId, flowToken).ConfigureAwait(false);
                if (currentUsbId is null)
                {
                    flowToken.ThrowIfCancellationRequested();
                    _app.Mirror.SetExternalStatus(ConnectionPhase.Error,
                        "USB disconnected during pairing setup. Plug your iPhone back into USB to restart from the beginning.", 0);
                    _app.Log("[USB Setup] iPhone tercabut sebelum provisioning selesai; alur berhenti dengan status Error.");
                    return;
                }
                _app.Log($"[USB Setup] Provisioning USB dimulai (DeviceID={currentUsbId}).");

                ActionRequiredException? stepFailure = null;
                Exception? unexpectedFailure = null;

                var progress = new InlineProgress<PairingProgress>(p => _app.Mirror.SetExternalStatus(
                    p.Step == PairingStep.PairingRecord ? ConnectionPhase.WaitingForTrust : ConnectionPhase.ProvisioningWifiAndDdi,
                    p.Message, p.Percent));
                var flow = new PairingFlow(_app.Vault, progress: progress);
                try
                {
                    var paired = await flow.RunUsbPairingAsync(currentUsbId.Value, udid, flowToken).ConfigureAwait(false);

                    deviceName = paired.Name;
                    _app.Log($"[USB Setup] Provisioning USB selesai untuk {deviceName}; tunnel USB ditutup dan IP Wi-Fi dideteksi.");
                    try { await paired.Tunnel.DisposeAsync().ConfigureAwait(false); } catch { }
                    string? wifiIp = await Pages.Mirroring.WifiIpDetector.TryDetectAsync(_app.Vault, udid, flowToken).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(wifiIp))
                    {
                        _app.Vault.UpdateLastWifiEndpoint(udid, wifiIp, 0);
                        _app.Log($"[USB Setup] IP Wi-Fi iPhone terdeteksi: {wifiIp}; disimpan ke vault.");
                    }
                    else
                    {
                        _app.Log("[USB Setup] IP Wi-Fi iPhone belum terdeteksi; akan dicari lewat mDNS saat konek.");
                    }
                    break;
                }
                catch (ActionRequiredException stepEx)
                {
                    stepFailure = stepEx;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    unexpectedFailure = ex;
                }

                if (flowToken.IsCancellationRequested ||
                    await ResolveActiveUsbDeviceIdAsync(udid, null, flowToken).ConfigureAwait(false) is null)
                {
                    flowToken.ThrowIfCancellationRequested();
                    return;
                }

                if (stepFailure is not null)
                {
                    _app.Log($"[USB Setup] Langkah USB butuh aksi user: {stepFailure.Title} - {stepFailure.UserMessage}");
                    _app.Mirror.SetExternalStatus(ConnectionPhase.Error, stepFailure.UserMessage, 0);
                    bool retry = await PromptRetrySafeAsync(stepFailure.Title, stepFailure.UserMessage, flowToken).ConfigureAwait(false);
                    if (!retry)
                    {
                        _app.Log("[USB Setup] User memilih Cancel pada dialog Retry; alur dibatalkan.");
                        AbortToIdle();
                        return;
                    }
                    _app.Log("[USB Setup] User memilih Retry; provisioning diulang dari awal.");
                }
                else if (unexpectedFailure is not null)
                {
                    string msg = $"USB setup hit an unexpected error: {unexpectedFailure.Message}. Unlock your iPhone on USB and click Retry.";
                    _app.Log($"[USB Setup] Error tak terduga saat provisioning: {unexpectedFailure}");
                    _app.Mirror.SetExternalStatus(ConnectionPhase.Error, msg, 0);
                    bool retry = await PromptRetrySafeAsync("USB Setup Error", msg, flowToken).ConfigureAwait(false);
                    if (!retry)
                    {
                        _app.Log("[USB Setup] User memilih Cancel pada dialog error; alur dibatalkan.");
                        AbortToIdle();
                        return;
                    }
                    _app.Log("[USB Setup] User memilih Retry setelah error tak terduga; provisioning diulang.");
                }
            }

            _app.RefreshSavedDevices();

            // Step 5: verify USB is still attached before switching to WaitingForUsbUnplug.
            bool stillPlugged = !flowToken.IsCancellationRequested &&
                await ResolveActiveUsbDeviceIdAsync(udid, null, flowToken).ConfigureAwait(false) is not null;
            if (!stillPlugged)
            {
                flowToken.ThrowIfCancellationRequested();
                return;
            }

            lock (_sync)
            {
                if (_activeUsbDeviceId is null || !string.Equals(_activeUsbUdid, udid, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                _usbReadyForUnplugWifi = true;
            }
            _app.Mirror.SetExternalStatus(
                ConnectionPhase.WaitingForUsbUnplug,
                $"Wi-Fi & PIN ready for {deviceName}. Unplug the USB cable now to activate Mirror, Audio, and Clipboard.",
                100);
            _app.Log($"[USB Setup] Setup selesai; menunggu kabel USB dicabut untuk lanjut ke Wi-Fi.");
        }
        catch (OperationCanceledException)
        {
            _app.Log("[USB Setup] Workflow dibatalkan (iPhone dicabut, user Cancel, atau aplikasi shutdown).");
        }
        catch (Exception ex)
        {
            _app.Log($"[USB Setup] Workflow gagal: {ex.Message}");
        }
        finally
        {
            CleanupFlow(flowCts);
        }
    }
}
