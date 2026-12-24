using System.Text.Json;

namespace Blimko.Core;

public sealed record Settings
{
    public bool StartWithWindows { get; init; } = true;
    public bool Notifications { get; init; } = true;
    /// <summary>The WSL systems that are switched on.</summary>
    public string[] WslSystems { get; init; } = [];
    /// <summary>The user's SSH_AUTH_SOCK before Blimko replaced it. Null means there was none.</summary>
    public string? PreviousAuthSock { get; init; }
    /// <summary>Whether that value contained variables such as %USERPROFILE% that Windows replaces.</summary>
    public bool PreviousAuthSockExpands { get; init; }

    /// <summary>gpg-agent asks for the PIN with Blimko's window.</summary>
    public bool UsePinWindow { get; init; }
    /// <summary>What Blimko changed in gpg-agent.conf for that.</summary>
    public Setup.AgentConfChange? PinChange { get; init; }
    /// <summary>The PIN program that opens when Blimko's window cannot.</summary>
    public string? OriginalPin { get; init; }

    /// <summary>For looking only. Whoever saves afterwards needs <see cref="Read"/>, or a locked file would be replaced by the defaults.</summary>
    public static Settings Load(Instance instance)
    {
        try { return Deserialize(instance) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>The defaults only when there is no file.</summary>
    /// <exception cref="IOException">The file stays locked.</exception>
    public static Settings Read(Instance instance)
    {
        try { return Patiently(() => Deserialize(instance)) ?? new(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (JsonException)
        {
            File.Copy(instance.SettingsFile, instance.SettingsFile + ".broken", overwrite: true);
            return new();
        }
    }

    /// <summary>Reads, changes and saves the settings. Throws when that is not possible, and then nothing is changed.</summary>
    public static Settings Update(Instance instance, Func<Settings, Settings> change)
    {
        var settings = change(Read(instance));
        settings.Save(instance);
        return settings;
    }

    public void Save(Instance instance)
    {
        Directory.CreateDirectory(instance.DataFolder);
        File.WriteAllBytes(instance.SettingsFile + ".new", JsonSerializer.SerializeToUtf8Bytes(this, CoreJson.Default.Settings));
        Patiently(() => { File.Move(instance.SettingsFile + ".new", instance.SettingsFile, overwrite: true); return this; });
    }

    private static Settings? Deserialize(Instance instance) => JsonSerializer.Deserialize(File.ReadAllBytes(instance.SettingsFile), CoreJson.Default.Settings);

    /// <summary>A virus scanner or a backup only holds the file for a moment.</summary>
    private static Settings? Patiently(Func<Settings?> action)
    {
        for (var i = 0; ; i++)
        {
            try { return action(); }
            catch (Exception e) when (i < 10 && e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(100); }
        }
    }
}
