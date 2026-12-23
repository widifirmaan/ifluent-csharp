namespace IphoneFluent.Clipboard;

// Temporary storage for files that arrive from the iPhone. Files are written byte-for-byte with the
// exact filename the iPhone advertised; no conversion, no zipping, no renaming beyond what Windows
// cannot accept. Old files are pruned so the folder does not grow forever.
public sealed class ClipboardInboxWriter
{
    private readonly long _maxTotalBytes;

    public static string InboxDirectoryFor(string root) => Path.Combine(root, "clipboard_inbox");

    public string InboxDirectory { get; }

    public ClipboardInboxWriter(string? baseDirectory = null, long maxTotalBytes = 512L * 1024 * 1024)
    {
        _maxTotalBytes = Math.Max(0, maxTotalBytes);
        InboxDirectory = InboxDirectoryFor(baseDirectory ?? AppData.Root);
        Directory.CreateDirectory(InboxDirectory);
    }

    // Writes the payload with its original name. If a file with that name already exists it is replaced,
    // so the name the user sees is always the name the iPhone had.
    public async Task<string> WriteAtomicAsync(byte[] payload, string? rawFilename, CancellationToken ct = default)
    {
        if (payload.Length == 0)
        {
            throw new InvalidOperationException("Received empty clipboard file payload from iPhone.");
        }

        Directory.CreateDirectory(InboxDirectory);
        string safeName = BuildFinalFilename(rawFilename);
        string finalPath = Path.Combine(InboxDirectory, safeName);
        string partPath = finalPath + ".part";
        bool committed = false;

        try
        {
            await using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 262144, useAsync: true))
            {
                await fs.WriteAsync(payload, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
            }
            File.Move(partPath, finalPath, overwrite: true);
            committed = true;
            EnforceQuotaKeepingFile(finalPath);
            return finalPath;
        }
        catch
        {
            if (!committed && File.Exists(partPath))
            {
                try { File.Delete(partPath); } catch { }
            }
            throw;
        }
    }

    // Only characters Windows forbids are replaced; everything else, including dots and spaces, is kept.
    public static string SanitizeFilename(string? rawName, string fallback)
    {
        string decoded = Uri.UnescapeDataString(rawName ?? string.Empty);
        string leaf = decoded.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        leaf = leaf.Trim().TrimEnd('.');

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder(leaf.Length);
        foreach (char c in leaf)
        {
            sb.Append(char.IsControl(c) || invalid.Contains(c) ? '_' : c);
        }

        string cleaned = sb.ToString();
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return fallback;
        }

        // Windows reserves device names before the first dot (e.g. CON.tar.gz), not just the final stem.
        int firstDot = cleaned.IndexOf('.');
        string deviceBase = firstDot >= 0 ? cleaned[..firstDot] : cleaned;
        if (deviceBase.Length > 0 && ReservedWindowsNames.Contains(deviceBase))
        {
            cleaned = "_" + cleaned;
        }
        return cleaned;
    }

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static string BuildFinalFilename(string? rawName)
    {
        return SanitizeFilename(rawName, "iPhone-file");
    }

    public void ClearInbox()
    {
        if (!Directory.Exists(InboxDirectory)) return;
        foreach (string file in Directory.EnumerateFiles(InboxDirectory))
        {
            try { File.Delete(file); } catch { }
        }
    }

    public void PruneOlderThan(TimeSpan maxAge)
    {
        if (!Directory.Exists(InboxDirectory)) return;
        DateTimeOffset cutoff = DateTimeOffset.UtcNow - maxAge;
        foreach (string file in Directory.EnumerateFiles(InboxDirectory))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff.UtcDateTime)
                {
                    File.Delete(file);
                }
            }
            catch { }
        }
    }

    private void EnforceQuotaKeepingFile(string newestFilePath)
    {
        if (_maxTotalBytes <= 0 || !Directory.Exists(InboxDirectory)) return;
        try
        {
            var files = new DirectoryInfo(InboxDirectory)
                .EnumerateFiles()
                .Where(f => !f.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                .Select(f => new { f.FullName, f.Length, f.LastWriteTimeUtc })
                .OrderBy(f => f.LastWriteTimeUtc)
                .ToList();

            long total = files.Sum(f => f.Length);
            if (total <= _maxTotalBytes) return;

            foreach (var f in files)
            {
                if (total <= _maxTotalBytes) break;
                if (string.Equals(f.FullName, newestFilePath, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    File.Delete(f.FullName);
                    total -= f.Length;
                }
                catch { }
            }
        }
        catch { }
    }
}
