using System.Reflection;
using Blimko.Pin;
using Blimko.Ssh;

// One program in several roles, each a process of its own. The file name decides, because gpg-agent starts its PIN
// program without arguments.
return Path.GetFileNameWithoutExtension(Environment.ProcessPath)!.ToLowerInvariant() switch
{
    "blimko-pin" => PinProgram.Run(args, Picture),
    _ => await BridgeProgram.RunAsync(args),
};

static byte[] Picture(string name)
{
    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
    var bytes = new byte[s.Length];
    s.ReadExactly(bytes);
    return bytes;
}
