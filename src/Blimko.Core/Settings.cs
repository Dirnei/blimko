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

    public static Settings Load(Instance instance)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(instance.SettingsFile), CoreJson.Default.Settings) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save(Instance instance)
    {
        Directory.CreateDirectory(instance.DataFolder);
        File.WriteAllBytes(instance.SettingsFile + ".new", JsonSerializer.SerializeToUtf8Bytes(this, CoreJson.Default.Settings));
        File.Move(instance.SettingsFile + ".new", instance.SettingsFile, overwrite: true);
    }
}
