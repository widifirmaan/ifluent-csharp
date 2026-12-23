using iFluent.Services;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// Touch and keyboard input forwarding: maps UI gestures to HID reports on a single ordered command queue.
// Moves are coalescible (dropped when the queue is full); down/up always wait for room so taps never stick.
public partial class InputForwarder
{
    // Proses ini meneruskan tombol keyboard PC ke iPhone sebagai laporan HID.
    // Jika Ctrl+C/V/X ditekan, Ctrl dipetakan ke Command iOS; khusus Ctrl+V, clipboard PC di-push dulu
    // ke iPhone lalu keystroke paste sintetis dikirim setelah upload selesai.
    public Task SendKeyboardKeyAsync(int virtualKey, bool down, bool ctrlPressed, bool shiftPressed, bool altPressed, bool cmdPressed)
    {
        if (_hid() is null)
        {
            return Task.CompletedTask;
        }

        bool isCtrlVk = virtualKey is 0x11 or 0xA2 or 0xA3;
        byte usage;
        if (isCtrlVk)
        {
            Volatile.Write(ref _isCtrlHeldOnPc, down);
            usage = HidController.KeyLeftGui;
        }
        else if (!HidController.TryMapVirtualKeyToHidUsage(virtualKey, out usage))
        {
            return Task.CompletedTask;
        }

        bool effectiveCmd = cmdPressed || ctrlPressed;
        if (effectiveCmd && down && virtualKey == 0x56 && _clipboard() is not null)
        {
            long pasteGen = Interlocked.Increment(ref _syntheticPasteGeneration);
            _syntheticPastes.NoteSyntheticPaste();
            _ = Task.Run(async () =>
            {
                using var pasteTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken());
                pasteTimeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await _clipboard()!.PushCurrentPcClipboardAsync(pasteTimeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!_lifetimeToken().IsCancellationRequested)
                {
                    _log("[Clipboard] Auto-paste skipped: upload still in progress after 5s. Press Ctrl+V once upload finishes.");
                    return;
                }
                catch (Exception ex)
                {
                    _log($"[Clipboard] Paste sync skipped: {ex.Message}");
                }
                if (pasteGen != Volatile.Read(ref _syntheticPasteGeneration))
                {
                    return;
                }
                try
                {
                    await Enqueue(async () =>
                    {
                        if (_hid() is not { } hid || pasteGen != Volatile.Read(ref _syntheticPasteGeneration)) return;
                        bool ownGuiDown = !Volatile.Read(ref _isCtrlHeldOnPc);
                        var ct = _lifetimeToken();
                        if (shiftPressed) await hid.SendKeyboardKeyAsync(HidController.KeyLeftShift, HidButtonState.Down, ct).ConfigureAwait(false);
                        if (ownGuiDown) await hid.SendKeyboardKeyAsync(HidController.KeyLeftGui, HidButtonState.Down, ct).ConfigureAwait(false);
                        if (altPressed) await hid.SendKeyboardKeyAsync(HidController.KeyLeftAlt, HidButtonState.Down, ct).ConfigureAwait(false);
                        await hid.SendKeyboardKeyAsync(usage, HidButtonState.Down, ct).ConfigureAwait(false);
                        await hid.SendKeyboardKeyAsync(usage, HidButtonState.Up, ct).ConfigureAwait(false);
                        if (altPressed) await hid.SendKeyboardKeyAsync(HidController.KeyLeftAlt, HidButtonState.Up, ct).ConfigureAwait(false);
                        if (ownGuiDown) await hid.SendKeyboardKeyAsync(HidController.KeyLeftGui, HidButtonState.Up, ct).ConfigureAwait(false);
                        if (shiftPressed) await hid.SendKeyboardKeyAsync(HidController.KeyLeftShift, HidButtonState.Up, ct).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log($"[Clipboard] Paste keystroke skipped: {ex.Message}");
                }
            });
            return Task.CompletedTask;
        }
        if (!down && virtualKey == 0x56 && _syntheticPastes.TryConsumePhysicalKeyUp())
        {
            return Task.CompletedTask;
        }

        return Enqueue(async () =>
        {
            if (_hid() is not { } hid)
            {
                return;
            }

            HidButtonState st = down ? HidButtonState.Down : HidButtonState.Up;
            bool isModKey = virtualKey is 0x10 or 0xA0 or 0xA1 or 0x11 or 0xA2 or 0xA3 or 0x12 or 0xA4 or 0xA5 or 0x5B or 0x5C;
            var ct = _lifetimeToken();
            if (!isModKey && down)
            {
                if (shiftPressed) await hid.SendKeyboardKeyAsync(HidController.KeyLeftShift, HidButtonState.Down, ct).ConfigureAwait(false);
                if (effectiveCmd) await hid.SendKeyboardKeyAsync(HidController.KeyLeftGui, HidButtonState.Down, ct).ConfigureAwait(false);
                if (altPressed) await hid.SendKeyboardKeyAsync(HidController.KeyLeftAlt, HidButtonState.Down, ct).ConfigureAwait(false);
            }

            await hid.SendKeyboardKeyAsync(usage, st, ct).ConfigureAwait(false);
        });
    }
}
