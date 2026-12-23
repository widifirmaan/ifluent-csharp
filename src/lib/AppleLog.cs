namespace IphoneFluent.AppleProtocol;

// Central log hook for the protocol layer (src/lib). The app installs a sink once at startup;
// every line written here must explain what happened, why, and what the code does next.
public static class AppleLog
{
    private static Action<string>? s_sink;

    public static void SetSink(Action<string>? sink) => Volatile.Write(ref s_sink, sink);

    public static void Write(string line)
    {
        try { Volatile.Read(ref s_sink)?.Invoke(line); } catch { }
    }
}
