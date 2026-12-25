using System.Runtime.InteropServices;
using System.Text;

namespace Blimko.Repair;

/// <summary>macOS has the same interface for smart cards as Windows, but with other sizes.</summary>
public static unsafe partial class ReaderWatch
{
    private const string Pcsc = "/System/Library/Frameworks/PCSC.framework/PCSC";
    [LibraryImport(Pcsc, EntryPoint = "SCardEstablishContext")] private static partial int MacEstablishContext(uint scope, nint a, nint b, int* context);
    [LibraryImport(Pcsc, EntryPoint = "SCardReleaseContext")] private static partial int MacReleaseContext(int context);
    [LibraryImport(Pcsc, EntryPoint = "SCardListReaders")] private static partial int MacListReaders(int context, byte* groups, byte* readers, uint* length);

    private static bool MacIsKeyPresent()
    {
        int context;
        if (MacEstablishContext(0, 0, 0, &context) != 0) return false;
        try
        {
            uint length = 0;
            if (MacListReaders(context, null, null, &length) != 0 || length == 0) return false;
            var buffer = new byte[length];
            fixed (byte* p = buffer)
                return MacListReaders(context, null, p, &length) == 0 && Encoding.UTF8.GetString(buffer).Split('\0').Any(IsYubiKey);
        }
        finally { MacReleaseContext(context); }
    }
}
