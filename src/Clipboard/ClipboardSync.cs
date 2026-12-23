using System.Security.Cryptography;
using System.Text;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;

namespace IphoneFluent.Clipboard;

// Clean two-way clipboard sync between PC and iPhone pasteboard.
//
// Rules:
// 1. Text stays text. Files stay files: bytes and filename are copied unchanged, no conversion, no zip.
// 2. iPhone -> PC: poll the pasteboard change id (nonce, changeCount); when it changes, PULL with
//    promiseSecondary, then RESOLVE the one content type we need. File names come from the iPhone
//    metadata (promised-file-name, filename, file-url, bookmark). The file is written to
//    clipboard_inbox with that exact name and placed on the PC clipboard as CF_HDROP.
// 3. PC -> iPhone: on PC clipboard change, capture the single item and SET it on the iPhone pasteboard:
//    text as UTF-8 text, a file as the file bytes plus its exact filename metadata. No zipping.
// 4. Echo prevention: changes caused by our own SET are remembered by (nonce, changeCount) and by
//    payload hash, so they are not pushed back.
// 5. Each pasteboard operation uses its own connection (the poller keeps one connection open),
//    and operations are serialized so replies cannot cross.
public sealed class ClipboardSync : IAsyncDisposable
{
    private const int PollIntervalMs = 700;

    private readonly IphoneSession _session;
    private readonly WindowsClipboardBridge _pcBridge;
    private readonly ClipboardInboxWriter _inbox;
    private readonly Action<string> _log;
    private readonly Action<ClipboardTransferProgress>? _progress;

    private readonly SemaphoreSlim _setLock = new(1, 1);
    private readonly SemaphoreSlim _checkLock = new(1, 1);
    private readonly object _stateLock = new();
    private readonly CancellationTokenSource _cts = new();

    private readonly List<PasteboardChangeId> _ownChanges = new();
    private readonly Dictionary<string, DateTimeOffset> _recentHostContent = new(StringComparer.Ordinal);
    private readonly List<(string Hash, DateTimeOffset At)> _recentDeviceContent = new();
    private PasteboardChangeId? _lastChange;
    private long _localChangeGeneration;
    private bool _started;
    private bool _disposed;

    public ClipboardSync(IphoneSession session, WindowsClipboardBridge pcBridge, ClipboardInboxWriter inbox, Action<string> log, Action<ClipboardTransferProgress>? progress = null)
    {
        _session = session;
        _pcBridge = pcBridge;
        _inbox = inbox;
        _log = log;
        _progress = progress;
        _pcBridge.LocalClipboardChanged += OnLocalClipboardChanged;
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        if (_started || _disposed) return;
        _started = true;
        _inbox.PruneOlderThan(TimeSpan.FromHours(12));
        await _pcBridge.StartWatchingAsync().ConfigureAwait(false);
        _ = Task.Run(() => WatchIphoneAsync(_cts.Token));
        _log("[Clipboard] Sync dimulai: menonton clipboard PC dan polling changeCount pasteboard iPhone.");
    }

    public async Task StopAsync()
    {
        if (!_started) return;
        _started = false;
        _cts.Cancel();
        try { await _pcBridge.StopWatchingAsync().WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false); }
        catch { _pcBridge.StopWatchingImmediateNoDispatch(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _pcBridge.LocalClipboardChanged -= OnLocalClipboardChanged;
        await StopAsync().ConfigureAwait(false);
        _cts.Dispose();
    }

    // Explicit Ctrl+V: push what is on the PC clipboard right now.
    public async Task PushCurrentPcClipboardAsync(CancellationToken ct = default)
    {
        var payload = await _pcBridge.CaptureCurrentAsync().ConfigureAwait(false);
        if (payload is not null)
        {
            await PushPcPayloadAsync(payload, ct).ConfigureAwait(false);
        }
    }

    // Used by the screenshot button: put the PNG on the PC clipboard and on the iPhone pasteboard.
    public async Task PushImageToBothAsync(byte[] pngBytes, string fileName, CancellationToken ct = default)
    {
        if (pngBytes.Length == 0) return;
        await _pcBridge.SetBitmapAsync(pngBytes, fileName).ConfigureAwait(false);
        await SetOnIphoneAsync(
            rpc => rpc.SetFileAsync(pngBytes, PasteboardUtis.Png, fileName, ct: ct),
            ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------
    // iPhone -> PC
    // ------------------------------------------------------------------

    // Polls the iPhone pasteboard's change id (PULL allPromised: metadata only, no content) every
    // PollInterval. The notification_proxy service is not used: it is a Darwin notification relay
    // that the device resets when idle, and the pasteboard change id is the authoritative signal.
    // A persistent connection is used for polling; it is reopened when the device resets it.
    // The keepalive PING in RemoteXpcClient keeps the connection from being reset while it is idle
    // between polls.

    private async Task WatchIphoneAsync(CancellationToken ct)
    {
        PasteboardServiceClient? poller = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (poller is null || poller.IsFaulted)
                {
                    if (poller is not null)
                    {
                        try { await poller.DisposeAsync().ConfigureAwait(false); } catch { }
                        poller = null;
                    }
                    poller = await OpenPasteboardClientAsync(ct).ConfigureAwait(false);
                    _log("[Clipboard] Koneksi polling pasteboard iPhone tersambung; memantau changeCount.");
                }

                var snapshot = await poller.PullChangeIdAsync(ct: ct).ConfigureAwait(false);
                var change = ChangeId(snapshot);
                if (_lastChange is null)
                {
                    // What the device holds when monitoring starts is not a change.
                    _lastChange = change;
                    _log($"[Clipboard] Snapshot awal iPhone dibaca (changeCount={change?.ChangeCount?.ToString() ?? "n/a"}); tidak disalin ke PC.");
                }
                else if (change is not null && change != _lastChange)
                {
                    _log($"[Clipboard] changeCount iPhone berubah menjadi {change.Value.ChangeCount}; membaca isi pasteboard.");
                    await CheckIphonePasteboardAsync(ct).ConfigureAwait(false);
                }

                await Task.Delay(PollIntervalMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log($"[Clipboard] Polling pasteboard iPhone putus ({ex.Message}); koneksi dibuka ulang dalam 2 detik.");
                if (poller is not null)
                {
                    try { await poller.DisposeAsync().ConfigureAwait(false); } catch { }
                    poller = null;
                }
                try { await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
        if (poller is not null)
        {
            try { await poller.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }

    private async Task CheckIphonePasteboardAsync(CancellationToken ct)
    {
        await _checkLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var snapshot = await PullSnapshotAsync(PasteboardDataPolicy.PromiseSecondary, ct).ConfigureAwait(false);
            var change = ChangeId(snapshot);
            if (change is not null && change == _lastChange)
            {
                _log($"[Clipboard] iPhone -> PC dilewati: changeCount={change.Value.ChangeCount} sama dengan sebelumnya.");
                return;
            }
            _lastChange = change;

            // Our own SET: skip before reading content. The snapshot we pull may carry only
            // metadata for a file we just sent (promiseSecondary resolves the primary type only),
            // so "no content readable" must not be treated as a device copy.
            lock (_stateLock)
            {
                if (change is not null && _ownChanges.Contains(change.Value))
                {
                    _log($"[Clipboard] iPhone -> PC dilewati: changeCount={change.Value.ChangeCount} berasal dari SET aplikasi ini.");
                    return;
                }
            }

            var content = await ExtractIphoneContentAsync(snapshot, ct).ConfigureAwait(false);
            if (content is null)
            {
                _log($"[Clipboard] iPhone -> PC: changeCount={change?.ChangeCount.ToString() ?? "n/a"} berubah tetapi tidak ada konten yang bisa dibaca (item={snapshot.Items.Count}).");
                return;
            }

            lock (_stateLock)
            {
                var now = DateTimeOffset.UtcNow;
                PruneLocked(now);
                string hash = LoopGuardHash(content.Value.Bytes, content.Value.Kind);
                if (_recentHostContent.ContainsKey(hash))
                {
                    _log("[Clipboard] iPhone -> PC dilewati: isi sama dengan yang baru saja dikirim dari PC (pencegah pantulan).");
                    return;
                }
                if (_recentDeviceContent.Any(e => string.Equals(e.Hash, hash, StringComparison.Ordinal)))
                {
                    _log("[Clipboard] iPhone -> PC dilewati: isi sama dengan perubahan iPhone sebelumnya (duplikat).");
                    return;
                }
                _recentDeviceContent.Add((hash, now));
            }

            await ApplyIphoneContentAsync(content.Value, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _log($"[Clipboard] iPhone -> PC gagal: {ex.Message}");
        }
        finally
        {
            _checkLock.Release();
        }
    }

    private async Task<PasteboardSnapshot> PullSnapshotAsync(PasteboardDataPolicy policy, CancellationToken ct)
    {
        await using var client = await OpenPasteboardClientAsync(ct).ConfigureAwait(false);
        return await client.PullAsync(policy, ct: ct).ConfigureAwait(false);
    }

    private async Task<PasteboardServiceClient> OpenPasteboardClientAsync(CancellationToken ct)
    {
        var stream = await _session.OpenServiceStreamAsync(PasteboardServiceClient.RsdServiceName, ct).ConfigureAwait(false);
        return await PasteboardServiceClient.CreateAsync(stream, ct).ConfigureAwait(false);
    }

    private readonly record struct IphoneContent(ClipboardContentKind Kind, byte[] Bytes, string Uti, string? FileName);

    // Decides what a pasteboard snapshot represents:
    // - A file (has a filename, or a non-image/non-text UTI): its exact bytes and filename.
    // - An image without filename: its bytes.
    // - Text: UTF-8 bytes.
    private async Task<IphoneContent?> ExtractIphoneContentAsync(PasteboardSnapshot snapshot, CancellationToken ct)
    {
        if (snapshot.Items.Count == 0) return null;
        var primary = snapshot.Items[0];
        string? fileName = PasteboardUtis.ExtractItemFilename(primary);
        string? fileUti = FindFileUti(primary, hasFilename: !string.IsNullOrWhiteSpace(fileName));

        if (fileUti is not null && (!string.IsNullOrEmpty(fileName) || !PasteboardUtis.IsImageUti(fileUti)))
        {
            byte[]? bytes = await ResolveBytesAsync(primary, fileUti, fileName ?? fileUti, ct).ConfigureAwait(false);
            if (bytes is { Length: > 0 })
            {
                return new IphoneContent(ClipboardContentKind.File, bytes, fileUti, fileName);
            }
        }

        string? imageUti = PasteboardUtis.ImageUtis.FirstOrDefault(u => primary.Types.Contains(u, StringComparer.OrdinalIgnoreCase));
        if (imageUti is not null)
        {
            byte[]? bytes = await ResolveBytesAsync(primary, imageUti, fileName ?? "image", ct).ConfigureAwait(false);
            if (bytes is { Length: > 0 })
            {
                return new IphoneContent(ClipboardContentKind.Image, bytes, imageUti, fileName);
            }
        }

        string? text = snapshot.TryExtractText();
        if (string.IsNullOrEmpty(text) && primary.Data.Any(e => e.Payload is PasteboardPayload.Promised))
        {
            foreach (string uti in PasteboardUtis.TextUtis.Concat(PasteboardUtis.RichTextUtis))
            {
                if (!primary.Types.Contains(uti, StringComparer.Ordinal)) continue;
                byte[]? bytes = await ResolveBytesAsync(primary, uti, uti, ct).ConfigureAwait(false);
                if (bytes is not { Length: > 0 }) continue;
                text = PasteboardUtis.TextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase)
                    ? PasteboardUtis.DecodeTextBytes(uti, bytes)
                    : PasteboardUtis.TryRichBytesToPlainText(uti, bytes);
                if (!string.IsNullOrEmpty(text)) break;
            }
        }
        if (!string.IsNullOrEmpty(text))
        {
            return new IphoneContent(ClipboardContentKind.Text, Encoding.UTF8.GetBytes(text), PasteboardUtis.Utf8PlainText, null);
        }
        return null;
    }

    // Picks the UTI whose bytes are the file the user copied.
    // Filename metadata, file-url and bookmarks mean "this is a file", so image/text types are only
    // fallbacks in that case. Without filename metadata, text and images are handled separately.
    private static string? FindFileUti(PasteboardItem item, bool hasFilename)
    {
        foreach (string uti in item.Types)
        {
            if (PasteboardUtis.IsMetadataOnlyUti(uti) || PasteboardUtis.IsInternalReferenceUti(uti) || PasteboardUtis.IsGenericDataUti(uti)) continue;
            if (PasteboardUtis.TextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase) ||
                PasteboardUtis.RichTextUtis.Contains(uti, StringComparer.OrdinalIgnoreCase)) continue;
            if (PasteboardUtis.IsImageUti(uti)) continue;
            return uti;
        }
        if (hasFilename)
        {
            return PasteboardUtis.ImageUtis.FirstOrDefault(u => item.Types.Contains(u, StringComparer.OrdinalIgnoreCase));
        }
        if (item.Types.Contains(PasteboardUtis.FileUrl, StringComparer.OrdinalIgnoreCase))
        {
            return item.Types.FirstOrDefault(t => !PasteboardUtis.IsMetadataOnlyUti(t) &&
                                                  !PasteboardUtis.IsInternalReferenceUti(t) &&
                                                  !PasteboardUtis.TextUtis.Contains(t, StringComparer.OrdinalIgnoreCase) &&
                                                  !PasteboardUtis.RichTextUtis.Contains(t, StringComparer.OrdinalIgnoreCase));
        }
        return null;
    }

    private async Task<byte[]?> ResolveBytesAsync(PasteboardItem item, string uti, string displayName, CancellationToken ct)
    {
        var entry = item.Data.FirstOrDefault(e => string.Equals(e.Uti, uti, StringComparison.Ordinal));
        if (entry?.Payload is PasteboardPayload.Inline inline)
        {
            return inline.Bytes;
        }
        long? expected = (entry?.Payload as PasteboardPayload.Promised)?.Size;
        Action<long, long>? progress = expected.HasValue
            ? CreateProgressReporter(ClipboardTransferDirection.DownloadFromIphone, displayName, expected.Value)
            : null;
        try
        {
            await using var client = await OpenPasteboardClientAsync(ct).ConfigureAwait(false);
            return await client.ResolveAsync(item.Index, uti, ct: ct, expectedBytes: expected, onProgress: progress).ConfigureAwait(false);
        }
        finally
        {
            progress?.Invoke(1, 1);
        }
    }

    private async Task ApplyIphoneContentAsync(IphoneContent content, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        string hash = LoopGuardHash(content.Bytes, content.Kind);
        switch (content.Kind)
        {
            case ClipboardContentKind.File:
            {
                string path = await _inbox.WriteAtomicAsync(content.Bytes, content.FileName, ct).ConfigureAwait(false);
                await _pcBridge.SetFileAsync(path).ConfigureAwait(false);
                lock (_stateLock) _recentDeviceContent.Add((hash, now));
                _log($"[Clipboard] iPhone -> PC [File]: {Path.GetFileName(path)} ({content.Bytes.Length} B, uti={content.Uti}) ditempatkan di clipboard PC.");
                break;
            }
            case ClipboardContentKind.Image:
            {
                string name = string.IsNullOrWhiteSpace(content.FileName) ? "iPhone-image" : content.FileName;
                if (IsPng(content.Bytes))
                {
                    await _pcBridge.SetBitmapAsync(content.Bytes, name).ConfigureAwait(false);
                }
                else
                {
                    // Non-PNG image without a filename: keep the bytes verbatim as a file.
                    string path = await _inbox.WriteAtomicAsync(content.Bytes, name, ct).ConfigureAwait(false);
                    await _pcBridge.SetFileAsync(path).ConfigureAwait(false);
                }
                lock (_stateLock) _recentDeviceContent.Add((hash, now));
                _log($"[Clipboard] iPhone -> PC [Image]: {name} ({content.Bytes.Length} B, uti={content.Uti}) ditempatkan di clipboard PC.");
                break;
            }
            case ClipboardContentKind.Text:
            {
                string text = Encoding.UTF8.GetString(content.Bytes);
                await _pcBridge.SetTextAsync(text).ConfigureAwait(false);
                lock (_stateLock) _recentDeviceContent.Add((hash, now));
                _log($"[Clipboard] iPhone -> PC [Text]: {content.Bytes.Length} B ditempatkan di clipboard PC.");
                break;
            }
        }
    }

    // ------------------------------------------------------------------
    // PC -> iPhone
    // ------------------------------------------------------------------

    private void OnLocalClipboardChanged()
    {
        if (!_started || _disposed) return;
        long gen = Interlocked.Increment(ref _localChangeGeneration);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(55, _cts.Token).ConfigureAwait(false);
                if (gen != Volatile.Read(ref _localChangeGeneration)) return;
                var captured = await _pcBridge.CaptureCurrentAsync().ConfigureAwait(false);
                if (captured is null || gen != Volatile.Read(ref _localChangeGeneration)) return;
                await PushPcPayloadAsync(captured, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _log($"[Clipboard] PC -> iPhone gagal: {ex.Message}");
            }
        });
    }

    private async Task PushPcPayloadAsync(PcClipboardPayload payload, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        switch (payload)
        {
            case PcClipboardPayload.Skipped skipped:
                _log($"[Clipboard] PC -> iPhone dilewati: {skipped.Reason}");
                break;

            case PcClipboardPayload.Text text:
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(text.Value);
                string hash = LoopGuardHash(utf8, ClipboardContentKind.Text);
                lock (_stateLock)
                {
                    PruneLocked(now);
                    if (_recentDeviceContent.Any(e => string.Equals(e.Hash, hash, StringComparison.Ordinal)))
                    {
                        _log("[Clipboard] PC -> iPhone dilewati: teks sama dengan yang baru diterima dari iPhone (pencegah pantulan).");
                        return;
                    }
                }
                var cc = await SetOnIphoneAsync(rpc => text.IsWebLink
                    ? rpc.SetWebLinkAsync(text.Value, ct: ct)
                    : rpc.SetTextAsync(text.Value, ct: ct), ct).ConfigureAwait(false);
                lock (_stateLock) _recentHostContent[hash] = now;
                _log($"[Clipboard] PC -> iPhone [Text]: {utf8.Length} B terkirim (changeCount={cc.ChangeCount?.ToString() ?? "n/a"}).");
                break;
            }

            case PcClipboardPayload.Image img:
            {
                string hash = LoopGuardHash(img.Bytes, ClipboardContentKind.Image);
                lock (_stateLock)
                {
                    PruneLocked(now);
                    if (_recentDeviceContent.Any(e => string.Equals(e.Hash, hash, StringComparison.Ordinal)))
                    {
                        _log("[Clipboard] PC -> iPhone dilewati: gambar sama dengan yang baru diterima dari iPhone.");
                        return;
                    }
                }
                string name = string.IsNullOrWhiteSpace(img.SuggestedName) ? $"clipboard-{now.ToLocalTime():yyyyMMdd-HHmmss}.png" : img.SuggestedName;
                string uti = PasteboardUtis.UtiForExtension(Path.GetExtension(name));
                var progress = CreateProgressReporter(ClipboardTransferDirection.UploadToIphone, name, img.Bytes.Length);
                try
                {
                    var cc = await SetOnIphoneAsync(
                        rpc => rpc.SetImageFileAsync(img.Bytes, uti, name, ct: ct, onProgress: progress),
                        ct).ConfigureAwait(false);
                    lock (_stateLock) _recentHostContent[hash] = now;
                    _log($"[Clipboard] PC -> iPhone [Image]: {name} ({img.Bytes.Length} B) terkirim (changeCount={cc.ChangeCount?.ToString() ?? "n/a"}).");
                }
                finally
                {
                    progress?.Invoke(1, 1);
                }
                break;
            }

            case PcClipboardPayload.SingleFile file:
            {
                string hash = LoopGuardHash(file.Bytes, ClipboardContentKind.File);
                lock (_stateLock)
                {
                    PruneLocked(now);
                    if (_recentDeviceContent.Any(e => string.Equals(e.Hash, hash, StringComparison.Ordinal)))
                    {
                        _log("[Clipboard] PC -> iPhone dilewati: file sama dengan yang baru diterima dari iPhone.");
                        return;
                    }
                }
                string uti = PasteboardUtis.UtiForExtension(Path.GetExtension(file.FileName));
                var progress = CreateProgressReporter(ClipboardTransferDirection.UploadToIphone, file.FileName, file.Bytes.Length);
                try
                {
                    var cc = await SetOnIphoneAsync(
                        rpc => rpc.SetFileAsync(file.Bytes, uti, file.FileName, ct: ct, onProgress: progress),
                        ct).ConfigureAwait(false);
                    lock (_stateLock) _recentHostContent[hash] = now;
                    _log($"[Clipboard] PC -> iPhone [File]: {file.FileName} ({file.Bytes.Length} B, uti={uti}) terkirim (changeCount={cc.ChangeCount?.ToString() ?? "n/a"}).");
                }
                finally
                {
                    progress?.Invoke(1, 1);
                }
                break;
            }
        }
    }

    private async Task<PasteboardChangeId> SetOnIphoneAsync(Func<PasteboardServiceClient, Task<PasteboardChangeId>> operation, CancellationToken ct)
    {
        await _setLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var client = await OpenPasteboardClientAsync(ct).ConfigureAwait(false);
            var cc = await operation(client).ConfigureAwait(false);
            if (!cc.IsEmpty)
            {
                lock (_stateLock)
                {
                    _ownChanges.Add(cc);
                    if (_ownChanges.Count > 16) _ownChanges.RemoveRange(0, _ownChanges.Count - 16);
                }
            }
            return cc;
        }
        finally
        {
            _setLock.Release();
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static PasteboardChangeId? ChangeId(PasteboardSnapshot snapshot) =>
        snapshot.ChangeCount.HasValue ? new PasteboardChangeId(snapshot.Nonce, snapshot.ChangeCount) : null;

    private static string LoopGuardHash(byte[] payload, ClipboardContentKind kind)
    {
        byte[] prefix = Encoding.UTF8.GetBytes(kind + ":");
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hasher.AppendData(prefix);
        hasher.AppendData(payload);
        return Convert.ToHexString(hasher.GetHashAndReset());
    }

    private static bool IsPng(byte[] bytes) =>
        bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;

    private void PruneLocked(DateTimeOffset now)
    {
        foreach (var key in _recentHostContent.Where(kv => now - kv.Value > TimeSpan.FromSeconds(10)).Select(kv => kv.Key).ToList())
        {
            _recentHostContent.Remove(key);
        }
        _recentDeviceContent.RemoveAll(e => now - e.At > TimeSpan.FromSeconds(10));
    }

    private Action<long, long>? CreateProgressReporter(ClipboardTransferDirection direction, string fileName, long totalBytes)
    {
        if (_progress is null || totalBytes < 1024 * 1024) return null;
        long lastTick = 0;
        return (done, total) =>
        {
            long safeTotal = total > 0 ? total : totalBytes;
            long clamped = Math.Clamp(done, 0, safeTotal);
            bool isEdge = clamped == 0 || clamped >= safeTotal;
            long now = Environment.TickCount64;
            if (!isEdge && now - Interlocked.Read(ref lastTick) < 50) return;
            Interlocked.Exchange(ref lastTick, now);
            _progress(new ClipboardTransferProgress(true, direction, fileName, clamped, safeTotal));
        };
    }
}
