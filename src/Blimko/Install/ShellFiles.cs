using System.Text;

namespace Blimko.Install;

/// <summary>Puts Blimko's line into the files that a shell reads, on Linux, macOS and inside of WSL.</summary>
public static class ShellFiles
{
    private static readonly Encoding Bytes = Encoding.Latin1;

    /// <summary>The file of the usual shell is created when it is missing, the others are only changed.</summary>
    private static IEnumerable<string> Used(string home)
    {
        var (usual, other) = OperatingSystem.IsMacOS() ? (".zshrc", new[] { ".bashrc", ".bash_profile" }) : (".bashrc", [".zshrc"]);
        return [Path.Combine(home, usual), .. other.Select(f => Path.Combine(home, f)).Where(File.Exists)];
    }

    /// <summary>With $HOME, so that the line also fits when the user shares the file between computers.</summary>
    private static string InShell(string home, string folder) => "$HOME/" + Path.GetRelativePath(home, folder).Replace('\\', '/');

    /// <param name="folder">Blimko's folder, below the home folder.</param>
    /// <param name="body">What new shells do.</param>
    public static void Add(string home, string folder, string body)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "env.sh"), body.Replace("\r", "")); // this source file may have Windows line breaks
        foreach (var file in Used(home))
        {
            var old = File.Exists(file) ? File.ReadAllText(file, Bytes) : null;
            var changed = ShellLine.Add(old, InShell(home, folder));
            if (changed != old) Replace(file, changed);
        }
    }

    public static void Remove(string home, string folder)
    {
        foreach (var name in new[] { ".bashrc", ".bash_profile", ".zshrc" })
        {
            var file = Path.Combine(home, name);
            if (!File.Exists(file)) continue;
            var old = File.ReadAllText(file, Bytes);
            var changed = ShellLine.Remove(old, InShell(home, folder));
            if (changed is null) File.Delete(file);
            else if (changed != old) Replace(file, changed);
        }
        if (Directory.Exists(folder)) File.Delete(Path.Combine(folder, "env.sh"));
    }

    /// <summary>Whether the usual shell uses Blimko.</summary>
    public static bool Has(string home, string folder) =>
        File.Exists(Path.Combine(folder, "env.sh")) && Used(home).First() is var file && File.Exists(file) && ShellLine.Has(File.ReadAllText(file, Bytes), InShell(home, folder));

    /// <summary>Lines of the user that set SSH_AUTH_SOCK too.</summary>
    public static IEnumerable<string> OtherSetup(string home)
    {
        foreach (var name in new[] { ".bashrc", ".bash_profile", ".profile", ".zshrc", ".zshenv", ".zprofile" })
        {
            var file = Path.Combine(home, name);
            if (!File.Exists(file)) continue;
            foreach (var (line, text) in ShellLine.OtherSetup(File.ReadAllText(file, Bytes))) yield return $"~/{name} line {line}: {Ssh.Text.Clean(text)}";
        }
    }

    // The old content stays until the new one is complete on the disk.
    private static void Replace(string file, string content)
    {
        var target = new FileInfo(file).LinkTarget is null ? file : File.ResolveLinkTarget(file, returnFinalTarget: true)!.FullName; // a link stays a link
        var fresh = target + ".blimko-new";
        try
        {
            using (var f = new FileStream(fresh, FileMode.Create, FileAccess.Write))
            {
                f.Write(Bytes.GetBytes(content));
                f.Flush(flushToDisk: true);
            }
            if (File.Exists(target))
            {
                using (new FileStream(target, FileMode.Open, FileAccess.Write)) { } // a file the user made read-only stays as it is
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(fresh, File.GetUnixFileMode(target));
            }
            File.Move(fresh, target, overwrite: true);
        }
        catch
        {
            File.Delete(fresh);
            throw;
        }
    }
}
