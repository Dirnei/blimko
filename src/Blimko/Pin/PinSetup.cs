using System.Diagnostics;
using Blimko.Repair;

namespace Blimko.Pin;

/// <summary>Makes Blimko's window the one in which gpg-agent asks for the PIN, and undoes that.</summary>
/// <param name="conf">The path of gpg-agent.conf, or null when it is not known.</param>
/// <param name="defaultPin">The PIN program that GnuPG uses by itself.</param>
/// <param name="test">Returns what is wrong with the program, or null.</param>
/// <param name="reload">Tells gpg-agent to read its file again.</param>
public sealed class PinSetup(Instance instance, Func<string?> conf, Func<string?> defaultPin, Func<string, string?> test, Action reload)
{
    /// <summary>
    /// A test instance only works with a GPG folder that is named in GNUPGHOME, so it can never change the
    /// settings of the gpg-agent that is in use.
    /// </summary>
    public static PinSetup For(Instance instance)
    {
        var bin = GnuPg.FindBin();
        var gnuPg = new GnuPg(bin, _ => { });
        return new(instance, () =>
        {
            var test = Environment.GetEnvironmentVariable("GNUPGHOME");
            if (!instance.IsDefault && string.IsNullOrEmpty(test)) return null;
            if (!string.IsNullOrEmpty(test) && bin is null) return Path.Combine(test, "gpg-agent.conf");
            // After GnuPG was removed, its settings are still there, and uninstall can clean them.
            if (bin is null) return Path.Combine(OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "gnupg") : Path.Combine(Here.Home, ".gnupg"), "gpg-agent.conf");
            return gnuPg.Folder("homedir") is { } folder ? Path.Combine(folder, "gpg-agent.conf") : null;
        }, () => OriginalPin.FindDefault(bin), SelfTest, () => gnuPg.Run("gpgconf", "--reload", "gpg-agent"));
    }

    public static bool IsOurs(string? program) => program is not null && Path.GetFileName(program) is var name
        && (name.Equals(PinFile, StringComparison.OrdinalIgnoreCase) || name.StartsWith("BLIMKO~", StringComparison.OrdinalIgnoreCase));

    private static string PinFile => Here.Exe("blimko-pin");

    /// <summary>Returns the problem, or null. After a problem gpg-agent uses the same program as before.</summary>
    public string? SwitchOn()
    {
        if (!File.Exists(instance.PinExe)) return "The program for the PIN window is missing. Install Blimko again.";
        if (conf() is not { } file) return "Blimko did not find the settings of GnuPG.";
        // gpg-agent may not find a path with other characters than these, but Windows has a short name for most.
        var program = IsPlain(instance.PinExe) ? instance.PinExe : ShortPath(instance.PinExe);
        if (program is null || !IsPlain(program)) return "gpg-agent cannot use programs in a folder with special letters in its name. Blimko is in this folder: " + instance.PinExe;
        try
        {
            var agent = new AgentConf(file);
            var before = agent.Program;
            var alreadyOn = IsThisOne(before);
            var original = !IsOurs(before) && File.Exists(before) ? before : alreadyOn && Settings.Read(instance).OriginalPin is { } saved && File.Exists(saved) ? saved : defaultPin();
            if (original is null) return "Blimko did not find the PIN window of GnuPG. Blimko needs it if its own window cannot open.";
            if (test(program) is { } problem) return "Blimko's PIN window does not work on this PC. Blimko changed nothing. " + problem;
            // Saved before the file is written, so that the old value cannot get lost.
            Settings.Update(instance, s => s with { OriginalPin = original });
            agent.SwitchOn(program, change => Settings.Update(instance, s => s with { PinChange = change }));
            Settings.Update(instance, s => s with { UsePinWindow = true });
            reload();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return e.Message; }
    }

    /// <summary>Returns the problem, or null. A program that someone else has set since then stays.</summary>
    public string? SwitchOff()
    {
        try
        {
            var settings = Settings.Read(instance);
            var file = conf();
            if (file is null && settings.UsePinWindow) return "Blimko did not find the settings of GnuPG. It could not set the PIN window of GnuPG again.";
            if (file is not null)
            {
                var agent = new AgentConf(file);
                // PinChange of a crashed attempt to switch on does no harm: the file then has another program.
                if (agent.Program is { } program && IsThisOne(program) && agent.SwitchOff(program, settings.PinChange)) reload();
            }
            if (settings.UsePinWindow || settings.PinChange is not null || settings.OriginalPin is not null)
                Settings.Update(instance, s => s with { UsePinWindow = false, PinChange = null, OriginalPin = null });
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return e.Message; }
    }

    private bool IsThisOne(string? program) => program is { Length: > 0 }
        && (program.Equals(instance.PinExe, StringComparison.OrdinalIgnoreCase) || program.Equals(ShortPath(instance.PinExe), StringComparison.OrdinalIgnoreCase));

    private static bool IsPlain(string path) => path.All(c => c is >= ' ' and <= '~');

    internal static unsafe string? ShortPath(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var buffer = stackalloc char[1024];
        fixed (char* p = path) return Native.GetShortPathNameW(p, buffer, 1024) is > 0 and < 1024 and var n ? new(buffer, 0, (int)n) : null;
    }

    /// <summary>Lets the program answer a prompt, which it cancels without a window. Returns the problem, or null.</summary>
    public static string? SelfTest(string program)
    {
        if (!File.Exists(program)) return "The program is missing.";
        try
        {
            using var p = Process.Start(new ProcessStartInfo(program, ["--self-test"]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            try
            {
                p.StandardInput.Write("SETDESC Test\nSETPROMPT PIN\nGETPIN\nBYE\n");
                p.StandardInput.Flush(); // closing it would mean that gpg-agent is gone
            }
            catch (IOException) { } // it ended before it read this, so the answer below is missing
            var said = p.StandardOutput.ReadToEndAsync();
            if (!said.Wait(TimeSpan.FromSeconds(10)))
            {
                p.Kill();
                return "It did not answer.";
            }
            p.WaitForExit(2000);
            return said.Result.Contains("Operation cancelled") ? null : "It could not open its window.";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or AggregateException) { return "It did not start: " + e.Message; }
    }
}
