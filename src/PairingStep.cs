namespace iFluent;

// USB provisioning steps, in execution order. Each step does one thing and throws ActionRequiredException when the user must act on the iPhone.
public enum PairingStep
{
    // Read or create the Lockdown pairing record (Trust prompt).
    PairingRecord,
    // Open an authenticated Lockdown session, repairing a stale record.
    LockdownSession,
    // Read DeviceName, ProductType, ProductVersion, ECID.
    DeviceInfo,
    // Enable Wi-Fi sync so the iPhone stays reachable after unplug.
    WifiSync,
    // Ensure Developer Mode is ON.
    DeveloperMode,
    // Provision RemotePairing identity (AltIrk + keys) for wireless Pair-Verify.
    RemotePairing,
    // Mount the Developer Disk Image if needed.
    DeveloperDiskImage,
    // Open the USB CoreDevice tunnel and verify RSD.
    UsbTunnel
}

public sealed record PairingProgress(PairingStep Step, int Percent, string Message);

// A step needs a physical action from the user. The UI shows Title and UserMessage with a Retry button.
public sealed class ActionRequiredException : Exception
{
    public string Title { get; }
    public string UserMessage { get; }

    public ActionRequiredException(string title, string userMessage, Exception? innerException = null)
        : base(userMessage, innerException)
    {
        Title = title;
        UserMessage = userMessage;
    }
}
