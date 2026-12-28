using System.IO.Pipes;
using System.Text;
using Blimko.Checks;
using Blimko.Install;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Ssh;
using Blimko.Wsl;
using Blimko;

var usage = $"""
    Blimko connects your YubiKey to SSH{(OperatingSystem.IsWindows() ? " on Windows and WSL" : "")}.

      blimko install     Install or update Blimko for you and start it
          --replace-ssh-auth-sock   Let SSH use Blimko even if it uses another agent now
          --keep-ssh-auth-sock      Do not change SSH_AUTH_SOCK if it is set
      blimko uninstall   Stop and remove Blimko
      blimko start       Start Blimko again after Quit
      blimko stop        Stop Blimko until the next sign-in
      blimko status      Show whether SSH can use your YubiKey
      blimko doctor      Find problems and show how to fix them
    """;

// One program in several roles, each a process of its own. The file name decides, because gpg-agent starts its PIN program
// without arguments.
switch (Path.GetFileNameWithoutExtension(Environment.ProcessPath)!.ToLowerInvariant())
{
    case "blimko-wsl": return WslHelper.Run(args);
    case "blimko-bridge": return await BridgeProgram.RunAsync(args);
    case "blimko-pin" when OperatingSystem.IsWindows(): return PinProgram.RunWindows(args, Picture);
}

try
{
    var instance = Instance.FromArgs(ref args);
    if (args is ["relay", ..]) return await RelayAsync(instance, args);
    Console.OutputEncoding = Encoding.UTF8;
    return args switch
    {
        ["install", .. var o] when o.All(x => x is "--replace-ssh-auth-sock" or "--keep-ssh-auth-sock") => await InstallAsync(instance, o),
        ["uninstall", .. var o] when o is [] or ["--keep-app"] => await new Installer(instance, Console.WriteLine, _ => null).UninstallAsync(new WslHost(), app: o is []) ? 0 : 1,
        ["start"] => await StartAsync(instance),
        ["stop"] => await StopAsync(instance),
        ["start", "--after", var setup] when int.TryParse(setup, out var id) => await StartAfterAsync(instance, id),
        ["status"] => await StatusAsync(instance),
        ["doctor"] => await DoctorAsync(instance),
        [] or ["--help" or "-h" or "help"] => Say(usage, 0),
        ["--version"] => Say(Log.Version, 0),
        _ => Say("Unknown command.\n\n" + usage, 2),
    };
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static byte[] Picture(string name)
{
    using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
    var bytes = new byte[s.Length];
    s.ReadExactly(bytes);
    return bytes;
}

static int Say(string text, int code)
{
    Console.WriteLine(text);
    return code;
}

static async Task<int> InstallAsync(Instance instance, string[] options)
{
    Ask ask = question =>
    {
        if (options.Contains("--replace-ssh-auth-sock")) return true;
        if (options.Contains("--keep-ssh-auth-sock")) return false;
        if (Console.IsInputRedirected) return null;
        Console.Write(question + " [y/n] ");
        return Console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes";
    };
    // The command lies in "bin"; the folder above has everything.
    var source = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!;
    return await new Installer(instance, Console.WriteLine, ask).InstallAsync(source, new WslHost()) ? 0 : 1;
}

static async Task<int> StopAsync(Instance instance)
{
    if (OperatingSystem.IsWindows()) new QuitMarker(instance, QuitMarker.CurrentSession()).Set(); // also without a bridge, or the task would start one
    await Starter.StopAsync(instance);
    return Say("Blimko is stopped.", 0);
}

static async Task<int> StartAsync(Instance instance)
{
    if (!File.Exists(instance.BridgeExe)) return Say("Blimko is not installed. Run: blimko install", 1);
    Starter.StartBridge(instance);
    Starter.StartApp(instance);
    return await ControlClient.GetStateAsync(instance.ControlPipe, TimeSpan.FromSeconds(10)) is null
        ? Say($"The bridge did not start. Look for the reason in {instance.LogFile}", 1) : Say("Blimko is running.", 0);
}

// The setup program runs this. It ends every app in its folder before it is done.
static async Task<int> StartAfterAsync(Instance instance, int setup)
{
    try
    {
        using var p = System.Diagnostics.Process.GetProcessById(setup);
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
    }
    catch (Exception e) when (e is ArgumentException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { } // it is done already
    if (File.Exists(instance.AppExe)) Starter.StartApp(instance);
    return 0;
}

static async Task<int> StatusAsync(Instance instance)
{
    var state = await ControlClient.GetStateAsync(instance.ControlPipe, TimeSpan.FromSeconds(3));
    var view = StatusView.From(state, Settings.Load(instance).WslSystems, otherAgent: Registration.Of(instance).AuthSock != instance.AgentPipePath);
    Console.WriteLine($"{view.Title} {view.Text}");
    foreach (var row in view.Rows) Console.WriteLine($"  {row.FullName,-20}{row.Value}");
    return view.SshWorks ? 0 : 1;
}

static async Task<int> DoctorAsync(Instance instance)
{
    var checks = Doctor.Judge(await DoctorProbe.CollectAsync(instance, new WslHost())).ToList();
    foreach (var c in checks)
    {
        Console.WriteLine($"{c.Verdict switch { Verdict.Good => "ok     ", Verdict.Note => "note   ", _ => "PROBLEM" }}  {c.Name}: {c.Text}");
        if (c.NextStep is { } next) Console.WriteLine($"         -> {next}");
    }
    var problems = checks.Count(c => c.Verdict == Verdict.Problem);
    Console.WriteLine(problems switch { 0 => "\nNo problems found.", 1 => "\nOne problem found.", _ => $"\n{problems} problems found." });
    return problems == 0 ? 0 : 1;
}

// Started by the helper in WSL for every connection: standard input and output are the ssh client.
static async Task<int> RelayAsync(Instance instance, string[] args)
{
    string Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : "";
    NamedPipeClientStream connected;
    try { connected = await UserPipe.ConnectAsync(instance.AgentPipe, 2000); }
    catch (TimeoutException) { return 1; }
    await using var pipe = connected;

    await pipe.WriteAsync(new RemoteOrigin(Option("--system"), Option("--program"), Option("--home")) { Hosts = Option("--hosts") }.ToMessage());
    if (await AgentMessage.ReadAsync(pipe) is null) return 1;

    await using var input = Console.OpenStandardInput();
    await using var output = Console.OpenStandardOutput();
    var requests = CopyAsync(input, pipe);
    var replies = CopyAsync(pipe, output);
    await Task.WhenAny(requests, replies); // either side may end the connection
    return 0;

    static async Task CopyAsync(Stream from, Stream to)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            for (int n; (n = await from.ReadAsync(buffer)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, n));
                await to.FlushAsync();
            }
        }
        catch (IOException) { }
    }
}
