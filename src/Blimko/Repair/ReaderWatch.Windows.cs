
namespace Blimko.Repair;

public static unsafe partial class ReaderWatch
{
    private const string PlugAndPlay = @"\\?PnP?\Notification";

    private static bool WindowsIsKeyPresent()
    {
        if (Native.SCardEstablishContext(0, 0, 0, out var context) != 0) return false;
        try { return Readers(context)?.Any(IsYubiKey) ?? false; }
        finally { Native.SCardReleaseContext(context); }
    }

    private static void WindowsWatch(Action<bool> changed)
    {
        while (true)
        {
            // The smart card service may stop when the last reader is gone. Then the context is dead and
            // a new one is needed.
            if (Native.SCardEstablishContext(0, 0, 0, out var context) == 0)
            {
                while (Readers(context) is { } readers)
                {
                    changed(readers.Any(IsYubiKey));
                    if (!Wait(context, readers.Length)) break;
                }
                Native.SCardReleaseContext(context);
            }
            else changed(false);
            Thread.Sleep(1000);
        }
    }

    /// <summary>Waits for a new or lost reader, at most 2 seconds.</summary>
    private static bool Wait(nint context, int readers)
    {
        fixed (char* name = PlugAndPlay)
        {
            var state = new Native.ReaderState { Reader = name, Current = (uint)readers << 16 };
            var r = (uint)Native.SCardGetStatusChangeW(context, 2000, &state, 1);
            if (r == 0) Thread.Sleep(200); // some drivers report the change before the reader list has it
            return r is 0 or 0x8010000A; // success or timeout
        }
    }

    /// <summary>Returns null when the service or the context is gone.</summary>
    private static string[]? Readers(nint context)
    {
        var length = 0;
        var r = (uint)Native.SCardListReadersW(context, null, null, ref length);
        if (r == 0x8010002E) return []; // no readers
        if (r != 0) return null;
        var buffer = new char[length];
        fixed (char* p = buffer)
            if (Native.SCardListReadersW(context, null, p, ref length) != 0) return [];
        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool IsYubiKey(string reader) => reader.Contains("yubi", StringComparison.OrdinalIgnoreCase);
}
