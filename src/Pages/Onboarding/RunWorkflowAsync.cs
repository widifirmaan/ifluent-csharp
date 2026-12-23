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
        Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:18", "enter method");
        CancellationToken flowToken = flowCts.Token;

        try
        {
            Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:23", "enter try");
            await _app.Mirror.TeardownForOnboardingAsync(flowToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:27", "enter catch");
            CleanupFlow(flowCts);
            return;
        }
        catch (Exception ex)
        {
            Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:33", "enter catch");
            _app.Log($"[USB Setup] Teardown before setup failed: {ex.Message}");
            CleanupFlow(flowCts);
            return;
        }

        try
        {
            Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:41", "enter try");
            _app.Mirror.SetExternalStatus(ConnectionPhase.UsbDetected, "USB iPhone detected. Waiting for Trust on iPhone...", 5);

            // Start waiting for the iPhone Trust prompt in parallel; the dialog's Yes button stays
            // disabled until the user taps Trust on the iPhone.
            var trustFlow = new PairingFlow(_app.Vault);
            Task<bool> trustTask = trustFlow.EnsureUsbTrustAsync(initialUsbDeviceId, udid, flowToken);
            bool confirmed = await _prompts.ConfirmResetAsync(udid, trustTask, flowToken).ConfigureAwait(false);
            if (!confirmed)
            {
                Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:46", "enter if");
                lock (_sync)
                {
                    if (string.Equals(_activeUsbUdid, udid, StringComparison.OrdinalIgnoreCase))
                    {
                        _usbDeclinedOnCurrentPlug = true;
                    }
                }
                _app.Mirror.SetExternalStatus(ConnectionPhase.Idle, string.Empty, 0);
                _app.Log($"[USB] User declined reset & setup for {AppController.ShortUdid(udid)}.");
                try { flowCts.Cancel(); } catch { }
                return;
            }

            // Reset every piece of app state first: vault (Wi-Fi/RemotePairing/PIN), notification history,
            // clipboard inbox, preferences and logs. USB trust is kept.
            await OnboardingReset.ResetAllAsync(_app, flowToken).ConfigureAwait(false);

            string deviceName = "iPhone";

            // Step 2: Auto-Unlock PIN entry.
            _app.Mirror.SetExternalStatus(ConnectionPhase.WaitingForPinSetup, "Enter iPhone passcode for Wi-Fi auto-unlock...", 92);
            (string? pin, bool noPin) = await _prompts.PromptPinAsync(udid, deviceName, flowToken).ConfigureAwait(false);
            _app.Vault.SaveDevicePin(udid, pin, noPin);
            _app.RefreshSavedDevices();

            // Step 3: Optional Tailscale toggle (only when Windows is logged in to Tailscale).
            TailscaleStatusSnapshot tsSnap = await _app.RefreshTailscaleAsync().ConfigureAwait(false);
            if (tsSnap.IsLoggedIn && !flowToken.IsCancellationRequested)
            {
                _app.Mirror.SetExternalStatus(ConnectionPhase.ProvisioningWifiAndDdi, "Configure Tailscale access...", 94);
                TailscaleSetupResult tsChoice = await _prompts.PromptTailscaleAsync(tsSnap, flowToken).ConfigureAwait(false);
                if (tsChoice.Saved)
                {
                    _app.UpdateTailscaleSettings(tsChoice.Enabled, tsChoice.PreferOverLan, tsChoice.SelectedIp);
                }
            }

            // Step 4: USB provisioning (Wi-Fi path) with Retry on user-action failures.
            while (!flowToken.IsCancellationRequested)
            {
                Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:67", "enter while");
                uint? currentUsbId = await ResolveActiveUsbDeviceIdAsync(udid, initialUsbDeviceId, flowToken).ConfigureAwait(false);
                if (currentUsbId is null)
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:70", "enter if");
                    flowToken.ThrowIfCancellationRequested();
                    _app.Mirror.SetExternalStatus(ConnectionPhase.Error,
                        "USB disconnected during pairing setup. Plug your iPhone back into USB to restart from the beginning.", 0);
                    return;
                }

                ActionRequiredException? stepFailure = null;
                Exception? unexpectedFailure = null;

                var progress = new InlineProgress<PairingProgress>(p => _app.Mirror.SetExternalStatus(
                    p.Step == PairingStep.PairingRecord ? ConnectionPhase.WaitingForTrust : ConnectionPhase.ProvisioningWifiAndDdi,
                    p.Message, p.Percent));
                var flow = new PairingFlow(_app.Vault, progress: progress);
                try
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:83", "enter try");
                    var paired = await flow.RunUsbPairingAsync(currentUsbId.Value, udid, flowToken).ConfigureAwait(false);

                    deviceName = paired.Name;
                    try { await paired.Tunnel.DisposeAsync().ConfigureAwait(false); } catch { }
                    string? wifiIp = await Pages.Mirroring.WifiIpDetector.TryDetectAsync(_app.Vault, udid, flowToken).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(wifiIp))
                    {
                        Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:102", "enter if");
                        _app.Vault.UpdateLastWifiEndpoint(udid, wifiIp, 0);
                    }
                    break;
                }
                catch (ActionRequiredException stepEx)
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:108", "enter catch");
                    stepFailure = stepEx;
                }
                catch (OperationCanceledException)
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:112", "enter catch");
                    throw;
                }
                catch (Exception ex)
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:116", "enter catch");
                    unexpectedFailure = ex;
                }

                if (flowToken.IsCancellationRequested ||
                    await ResolveActiveUsbDeviceIdAsync(udid, null, flowToken).ConfigureAwait(false) is null)
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:122", "enter if");
                    flowToken.ThrowIfCancellationRequested();
                    return;
                }

                if (stepFailure is not null)
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:128", "enter if");
                    _app.Log($"[USB Setup Action] {stepFailure.Title}: {stepFailure.UserMessage}");
                    _app.Mirror.SetExternalStatus(ConnectionPhase.Error, stepFailure.UserMessage, 0);
                    bool retry = await PromptRetrySafeAsync(stepFailure.Title, stepFailure.UserMessage, flowToken).ConfigureAwait(false);
                    if (!retry)
                    {
                        Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:133", "enter if");
                        AbortToIdle();
                        return;
                    }
                }
                else if (unexpectedFailure is not null)
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:139", "enter else if");
                    string msg = $"USB setup hit an unexpected error: {unexpectedFailure.Message}. Unlock your iPhone on USB and click Retry.";
                    _app.Log($"[USB Error] {unexpectedFailure}");
                    _app.Mirror.SetExternalStatus(ConnectionPhase.Error, msg, 0);
                    bool retry = await PromptRetrySafeAsync("USB Setup Error", msg, flowToken).ConfigureAwait(false);
                    if (!retry)
                    {
                        Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:145", "enter if");
                        AbortToIdle();
                        return;
                    }
                }
            }

            _app.RefreshSavedDevices();

            // Step 5: verify USB is still attached before switching to WaitingForUsbUnplug.
            bool stillPlugged = !flowToken.IsCancellationRequested &&
                await ResolveActiveUsbDeviceIdAsync(udid, null, flowToken).ConfigureAwait(false) is not null;
            if (!stillPlugged)
            {
                Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:179", "enter if");
                flowToken.ThrowIfCancellationRequested();
                return;
            }

            lock (_sync)
            {
                Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:185", "enter lock");
                if (_activeUsbDeviceId is null || !string.Equals(_activeUsbUdid, udid, StringComparison.OrdinalIgnoreCase))
                {
                    Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:187", "enter if");
                    return;
                }
                _usbReadyForUnplugWifi = true;
            }
            _app.Mirror.SetExternalStatus(
                ConnectionPhase.WaitingForUsbUnplug,
                $"Wi-Fi & PIN ready for {deviceName}. Unplug the USB cable now to activate Mirror, Audio, and Clipboard.",
                100);
        }
        catch (OperationCanceledException)
        {
            Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:198", "enter catch");
        }
        catch (Exception ex)
        {
            Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:202", "enter catch");
            _app.Log($"[USB Setup] Failed: {ex.Message}");
        }
        finally
        {
            Trace.Step("src/Pages/Onboarding/RunWorkflowAsync.cs:207", "enter finally");
            CleanupFlow(flowCts);
        }
    }
}
