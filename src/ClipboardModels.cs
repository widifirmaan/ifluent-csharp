namespace iFluent;

public enum ClipboardContentKind
{
    Text,
    Image,
    File
}

public enum ClipboardTransferDirection
{
    UploadToIphone,
    DownloadFromIphone
}

public sealed record ClipboardTransferProgress(
    bool IsActive,
    ClipboardTransferDirection Direction,
    string FileName,
    long BytesTransferred,
    long TotalBytes);
