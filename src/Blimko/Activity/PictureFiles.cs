using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Blimko.Ssh;
using Microsoft.Win32;

namespace Blimko.Activity;

/// <summary>Finds the files with the pictures of WSL systems and programs. They are already on this PC.</summary>
public static partial class PictureFiles
{
    /// <summary>Only files on a drive, because looking for one in the network can take long.</summary>
    private static bool IsProgram(string file) => file is [_, ':', '\\', ..] && File.Exists(file);

    /// <summary>The file that has the icon of a program, or null. git.exe has none, but its installer brings one.</summary>
    public static string? OfProgram(string program)
    {
        if (!IsProgram(program)) return null;
        if (!Path.GetFileName(program).Equals("git.exe", StringComparison.OrdinalIgnoreCase)) return program;
        var folder = Path.GetDirectoryName(program);
        for (var i = 0; i < 4 && folder is not null; i++, folder = Path.GetDirectoryName(folder))
            foreach (var part in new[] { "", "mingw64", "clangarm64" })
                if (Path.Combine(folder, part, "share", "git", "git-for-windows.ico") is var icon && File.Exists(icon)) return icon;
        return program;
    }

    /// <summary>The Store logo of a WSL system (.png) or its icon (.ico), or null.</summary>
    public static string? OfSystem(string system, bool light)
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var k = root!.OpenSubKey(id);
            if (k?.GetValue("DistributionName") as string != system) continue;
            if (k.GetValue("PackageFamilyName") is string { Length: > 0 } family && PackageFolder(family) is { } package)
            {
                var assets = Path.Combine(package, "Assets");
                if (Directory.Exists(assets) && PickLogo(Directory.GetFiles(assets, "*.png").Select(f => Path.GetFileName(f)!), light) is { } logo)
                    return Path.Combine(assets, logo);
            }
            // Systems that were not installed from the Store have their icon next to the disk.
            if (k.GetValue("BasePath") is string folder && Path.Combine(folder, "shortcut.ico") is var ico && File.Exists(ico)) return ico;
        }
        return null;
    }

    /// <summary>The small logo without a coloured plate, in the size closest above 48 pixels.</summary>
    public static string? PickLogo(IEnumerable<string> files, bool light)
    {
        return files.Where(f => f.Contains("Logo", StringComparison.OrdinalIgnoreCase) && !f.Contains("contrast", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Contains("44x44")).ThenByDescending(Plate).ThenBy(Distance).ThenBy(f => f, StringComparer.Ordinal).FirstOrDefault();

        int Plate(string f) => f.Contains("altform-lightunplated") ? (light ? 2 : 0) : f.Contains("altform-unplated") ? 1 : 0;
        int Distance(string f) => TargetSize().Match(f) is { Success: true } m && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var size
            ? size >= 48 ? size - 48 : 1000 - size : 500;
    }

    [GeneratedRegex(@"targetsize-(\d{1,4})")]
    private static partial Regex TargetSize();

    private static unsafe string? PackageFolder(string family)
    {
        uint count = 0, length = 0;
        GetPackagesByPackageFamily(family, ref count, null, ref length, null);
        if (count == 0) return null;
        var names = new nint[count];
        var buffer = new char[length];
        fixed (nint* n = names)
        fixed (char* b = buffer)
        {
            if (GetPackagesByPackageFamily(family, ref count, n, ref length, b) != 0 || count == 0) return null;
            var name = new string((char*)n[0]);
            var path = stackalloc char[1024];
            uint size = 1024;
            return GetPackagePathByFullName(name, ref size, path) == 0 ? new string(path) : null;
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagesByPackageFamily(string family, ref uint count, nint* names, ref uint length, char* buffer);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagePathByFullName(string name, ref uint length, char* path);
}
