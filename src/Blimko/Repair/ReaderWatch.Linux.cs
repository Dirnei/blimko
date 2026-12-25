namespace Blimko.Repair;

public static partial class ReaderWatch
{
    private const string UsbDevices = "/sys/bus/usb/devices", Yubico = "1050";

    /// <summary>scdaemon often uses the key without the smart card service, so only the list of USB devices is certain.</summary>
    private static bool LinuxIsKeyPresent(string devices)
    {
        try
        {
            foreach (var device in Directory.EnumerateDirectories(devices))
            {
                var vendor = Path.Combine(device, "idVendor");
                try { if (File.Exists(vendor) && File.ReadAllText(vendor).Trim() == Yubico) return true; }
                catch (IOException) { } // it was removed at this moment
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }
}
