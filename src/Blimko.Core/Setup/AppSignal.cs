namespace Blimko.Core.Setup;

/// <summary>Lets a second start of the app, or the commands, reach the running app.</summary>
public static class AppSignal
{
    public static string Name(Instance instance, string what) => $@"Local\BlimkoApp{instance.Suffix}-{what}";
    public const string Show = "show", Quit = "quit";

    /// <summary>Returns false when the app is not running.</summary>
    public static bool Send(Instance instance, string what)
    {
        if (!EventWaitHandle.TryOpenExisting(Name(instance, what), out var e)) return false;
        using (e) return e.Set();
    }
}
