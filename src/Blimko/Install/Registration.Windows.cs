using System.Security.Principal;
using System.Security;
using System.Text;
using Blimko.Ssh;
using Microsoft.Win32;

namespace Blimko.Install;

public sealed class WindowsRegistration(Instance instance) : IRegistration
{
    private readonly UserRegistry _registry = new(instance);

    public string? Obstacle => null;
    public string? AuthSock => _registry.EffectiveAuthSock;

    public Settings UseForSsh(Settings settings)
    {
        // The address without the user's ID is from an earlier build. The user's own value is saved since then.
        if (AuthSock != instance.OldAgentPipePath)
            settings = settings with { PreviousAuthSock = _registry.UserAuthSock, PreviousAuthSockExpands = _registry.UserAuthSockExpands };
        settings.Save(instance); // first, so that the old value cannot get lost
        _registry.UserAuthSock = instance.AgentPipePath;
        return settings;
    }

    public string? GiveBack(Settings settings)
    {
        if (_registry.UserAuthSock != instance.AgentPipePath && _registry.UserAuthSock != instance.OldAgentPipePath) return null;
        _registry.SetUserAuthSock(settings.PreviousAuthSock, settings.PreviousAuthSockExpands);
        return settings.PreviousAuthSock is { } old ? $"SSH_AUTH_SOCK is {old} again." : "SSH_AUTH_SOCK is removed.";
    }

    public string? SetAutostart(bool on) => _registry.SetAutostart(on);
    public bool Watches => BridgeTask.Exists(instance);
    public bool StartBridge() => BridgeTask.Exists(instance) && BridgeTask.Run(instance).Ok;
    public void ReleaseBridge() => BridgeTask.Remove(instance);
    public void RemoveAll() => _registry.RemoveAll();
}

/// <summary>
/// The scheduled task that starts the bridge at sign-in and looks every minute whether it still runs.
/// </summary>
public static class BridgeTask
{
    public static string Xml(Instance instance, string user) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>Keeps Blimko's SSH bridge running.</Description></RegistrationInfo>
          <Triggers>
            <LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(user)}</UserId></LogonTrigger>
            <TimeTrigger>
              <Repetition><Interval>PT1M</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>
              <StartBoundary>2020-01-01T00:00:00</StartBoundary><Enabled>true</Enabled>
            </TimeTrigger>
          </Triggers>
          <Principals><Principal id="User"><UserId>{SecurityElement.Escape(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <StartWhenAvailable>true</StartWhenAvailable>
            <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="User"><Exec><Command>{SecurityElement.Escape(instance.BridgeExe)}</Command><Arguments>{SecurityElement.Escape((instance.Arguments + " --task").Trim())}</Arguments></Exec></Actions>
        </Task>
        """;

    public static ToolResult Register(Instance instance)
    {
        var file = Path.Combine(Path.GetTempPath(), $"blimko-task-{Guid.NewGuid():N}.xml");
        try
        {
            using (var me = WindowsIdentity.GetCurrent()) File.WriteAllText(file, Xml(instance, me.Name), Encoding.Unicode);
            return Schtasks("/create", "/tn", instance.TaskName, "/xml", file, "/f");
        }
        finally { File.Delete(file); }
    }

    public static bool Exists(Instance instance) => Schtasks("/query", "/tn", instance.TaskName).Ok;
    public static ToolResult Run(Instance instance) => Schtasks("/run", "/tn", instance.TaskName);
    public static bool Remove(Instance instance) => !Exists(instance) || Schtasks("/delete", "/tn", instance.TaskName, "/f").Ok;

    private static ToolResult Schtasks(params string[] args) => Tool.Run(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args);
}

/// <summary>Blimko's entries in the registry of the current user.</summary>
public sealed class UserRegistry(Instance instance)
{
    public const string AuthSock = "SSH_AUTH_SOCK";

    public string? AppAutostart
    {
        get => Get(instance.RunKey, instance.RunValueName);
        set => Set(instance.RunKey, instance.RunValueName, value);
    }

    /// <summary>The user's own value, without the one for all users.</summary>
    public string? UserAuthSock
    {
        get => Get(instance.EnvironmentKey, AuthSock);
        set => SetUserAuthSock(value, expands: false);
    }

    /// <summary>Whether Windows replaces variables such as %USERPROFILE% in the value.</summary>
    public bool UserAuthSockExpands
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(instance.EnvironmentKey);
            return k?.GetValue(AuthSock) is not null && k.GetValueKind(AuthSock) == RegistryValueKind.ExpandString;
        }
    }

    public void SetUserAuthSock(string? value, bool expands)
    {
        Set(instance.EnvironmentKey, AuthSock, value, expands ? RegistryValueKind.ExpandString : RegistryValueKind.String);
        // Tells Explorer, so that newly started programs see the change.
        if (instance.IsDefault) Native.SendMessageTimeoutW(0xffff, 0x1A, 0, "Environment", 2, 2000, out _);
    }

    /// <summary>The value new programs get.</summary>
    public string? EffectiveAuthSock => UserAuthSock
        ?? (instance.IsDefault ? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment", AuthSock, null) as string : null);

    /// <summary>Autostart of app and bridge.</summary>
    public string? SetAutostart(bool on)
    {
        AppAutostart = on ? $"\"{instance.AppExe}\" --autostart {instance.Arguments}".TrimEnd() : null;
        if (!on) return BridgeTask.Remove(instance) ? null : "Blimko could not remove the scheduled task.";
        var r = BridgeTask.Register(instance);
        return r.Ok ? null : "Blimko could not create the scheduled task: " + r.Output;
    }

    public void RemoveAll() => Registry.CurrentUser.DeleteSubKeyTree(instance.RegistryKey, false);

    private static string? Get(string key, string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(key);
        return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    private static void Set(string key, string name, string? value, RegistryValueKind kind = RegistryValueKind.String)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        if (value is null) k.DeleteValue(name, false);
        else k.SetValue(name, value, kind);
    }
}

/// <summary>
/// Remembers that the user chose Quit, but only for the current Windows session. The registry key is
/// volatile, so it is also gone after a restart of the PC.
/// </summary>
public sealed class QuitMarker(Instance instance, string session)
{
    private readonly string _key = instance.RegistryKey + @"\Session";

    public bool IsSet
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(_key);
            return k?.GetValue("Quit") as string == session;
        }
    }

    public void Set()
    {
        Registry.CurrentUser.CreateSubKey(instance.RegistryKey).Dispose();
        using var k = Registry.CurrentUser.CreateSubKey(_key, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile);
        k.SetValue("Quit", session);
    }

    public void Clear() => Registry.CurrentUser.DeleteSubKeyTree(_key, false);

    /// <summary>The ID Windows gave to this sign-in. A new sign-in gets a new one.</summary>
    public static unsafe string CurrentSession()
    {
        using var me = WindowsIdentity.GetCurrent();
        var statistics = stackalloc byte[64]; // TOKEN_STATISTICS: token ID, then the ID of the sign-in
        return Native.GetTokenInformation(me.Token, 10, statistics, 64, out _) ? $"{*(long*)(statistics + 8):x}" : "unknown";
    }
}
