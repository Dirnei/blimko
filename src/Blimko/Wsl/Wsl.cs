using System.Text;
using Blimko.Checks;
using Blimko.Ssh;
using Microsoft.Win32;

namespace Blimko.Wsl;

public interface IWslHost
{
    /// <summary>The installed WSL 2 systems.</summary>
    string[] Systems();
    /// <summary>Runs a shell script in a system as its default user.</summary>
    ToolResult Run(string system, string script, byte[]? input = null);
}

/// <param name="home">Tests use another home folder, so they never touch the user's shell files.</param>
public sealed class WslHost(string? home = null) : IWslHost
{
    /// <summary>From the registry, because the output of wsl.exe depends on the language of Windows.</summary>
    public string[] Systems()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
        if (root is null) return [];
        var names = new List<string>();
        foreach (var id in root.GetSubKeyNames().Where(n => n.StartsWith('{')))
        {
            using var k = root.OpenSubKey(id);
            // Docker's systems have no user who could use SSH in them.
            if (k?.GetValue("DistributionName") is string name && k.GetValue("Version") is 2 && !name.StartsWith("docker-desktop")) names.Add(name);
        }
        return [.. names.Order()];
    }

    public ToolResult Run(string system, string script, byte[]? input = null)
    {
        string[] setHome = home is null ? [] : ["env", "HOME=" + home];
        return Tool.Run(Path.Combine(Environment.SystemDirectory, "wsl.exe"), ["-d", system, "--exec", .. setHome, "sh", "-c", script],
            TimeSpan.FromSeconds(60), input, environment: new Dictionary<string, string> { ["WSL_UTF8"] = "1" });
    }
}

/// <param name="Warnings">Places that set SSH_AUTH_SOCK on their own.</param>
public sealed record WslResult(bool Ok, string Message, string[] Warnings);

/// <summary>Switches Blimko on and off in one WSL system. The helper does the work inside of it.</summary>
public sealed class WslSetup(Instance instance, IWslHost host)
{
    private string Folder => "$HOME/.local/share/blimko" + instance.Suffix;

    public WslResult SwitchOn(string system)
    {
        byte[] helper;
        try { helper = File.ReadAllBytes(instance.WslHelper); }
        catch (IOException) { return new(false, $"{instance.WslHelper} is missing. Install Blimko again.", []); }

        var isNew = !host.Run(system, $"[ -e \"{Folder}/relay\" ]").Ok;
        var r = host.Run(system, $"umask 077 && mkdir -p \"{Folder}\" && cat > \"{Folder}/blimko-wsl.new\" && chmod 700 \"{Folder}/blimko-wsl.new\" && mv -f \"{Folder}/blimko-wsl.new\" \"{Folder}/blimko-wsl\"", helper);
        if (!r.Ok)
        {
            Undo();
            return new(false, "The helper could not be copied. " + r.Output, []);
        }

        r = host.Run(system, $"\"{Folder}/blimko-wsl\" install '{instance.CliExe.Replace("'", "'\\''")}' {instance.Arguments}");
        if (!r.Ok)
        {
            Undo();
            return new(false, r.ExitCode is 126 or 127 ? "Blimko's helper does not run on this system. It needs a 64-bit Linux with glibc 2.31 or later." : "Setting it up failed. " + r.Output, []);
        }
        return new(true, "Open a new shell to use it.", Warnings(r.Output));

        // Nobody would remove it later, because the system does not count as switched on. A failed update stays.
        void Undo()
        {
            if (isNew) host.Run(system, $"\"{Folder}/blimko-wsl\" uninstall; rm -f \"{Folder}/blimko-wsl\" \"{Folder}/blimko-wsl.new\" \"{Folder}/relay\"; rmdir \"{Folder}\"");
        }
    }

    public WslResult SwitchOff(string system)
    {
        if (!host.Systems().Contains(system)) return new(true, "The system does not exist any more.", []);
        // The helper removes its shell entries first. Without a helper there is nothing to remove.
        var r = host.Run(system, $"[ ! -x \"{Folder}/blimko-wsl\" ] || \"{Folder}/blimko-wsl\" uninstall");
        return r.Ok ? new(true, "", []) : new(false, "Removing it failed. " + r.Output, []);
    }

    /// <summary>Changes nothing.</summary>
    public WslResult Check(string system)
    {
        if (!host.Systems().Contains(system)) return new(false, "The system does not exist any more.", []);
        var r = host.Run(system, $"\"{Folder}/blimko-wsl\" check");
        return new(r.Ok, r.Ok ? "" : string.Join(' ', r.Output.Split('\n').Where(l => !l.StartsWith(WarningPrefix)).Select(l => l.Trim())), Warnings(r.Output));
    }

    public const string WarningPrefix = "warning: ";

    private static string[] Warnings(string output) =>
        [.. output.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith(WarningPrefix)).Select(l => l[WarningPrefix.Length..])];
}
