namespace Blimko.Repair;

/// <summary>
/// Notices when a YubiKey is plugged in or removed. This never connects to the card, so it works while scdaemon uses the
/// key and does not disturb it.
/// </summary>
public static partial class ReaderWatch
{
    /// <param name="devices">Where Linux lists the USB devices. Tests use a folder of their own, on macOS too.</param>
    public static bool IsKeyPresent(string? devices = null) =>
        OperatingSystem.IsWindows() ? WindowsIsKeyPresent() : OperatingSystem.IsMacOS() && devices is null ? MacIsKeyPresent() : LinuxIsKeyPresent(devices ?? UsbDevices);

    public static void Start(Action<bool> changed, string? devices = null) => new Thread(() =>
    {
        if (OperatingSystem.IsWindows()) WindowsWatch(changed);
        while (true)
        {
            changed(IsKeyPresent(devices));
            Thread.Sleep(2000);
        }
    }) { IsBackground = true, Name = "Readers" }.Start();
}
