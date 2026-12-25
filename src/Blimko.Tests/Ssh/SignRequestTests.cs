using System.Security.Cryptography;
using Blimko.Activity;
using Blimko.Ssh;
using Blimko;

/// <summary>Messages recorded from real OpenSSH clients with throwaway keys and servers.</summary>
public class SignRequestTests
{
    internal static byte[][] Recorded(string version) =>
        [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Samples", $"ubuntu-{version}.txt")).Select(Convert.FromHexString)];

    private static byte[] ServerKey(string version) => Convert.FromBase64String(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", $"ubuntu-{version}.known_hosts")).Split(' ')[2]);

    private static SignRequest[] Parse(string version)
    {
        var context = new ConnectionContext();
        return [.. Recorded(version).Select(context.Describe).OfType<SignRequest>()];
    }

    [Fact]
    public void New_ssh_reveals_user_and_server_key()
    {
        var login = Parse("22.04")[0];
        Assert.Equal(SignKind.Login, login.Kind);
        Assert.Equal("deploy", login.User);
        Assert.Equal(ServerKey("22.04"), login.ServerKey);
    }

    [Fact]
    public void Old_ssh_reveals_only_the_user()
    {
        var login = Parse("20.04")[0];
        Assert.Equal(SignKind.Login, login.Kind);
        Assert.Equal("deploy", login.User);
        Assert.Null(login.ServerKey);
    }

    [Theory, InlineData("22.04"), InlineData("20.04")]
    public void File_signature_is_recognised(string version)
    {
        var file = Parse(version)[1];
        Assert.Equal(SignKind.File, file.Kind);
        Assert.Null(file.User);
    }

    [Fact]
    public void Server_key_of_another_session_is_not_used()
    {
        var m = Recorded("22.04");
        var context = new ConnectionContext();
        context.Describe(m[0]);
        var old = Recorded("20.04")[1]; // another session, and it carries no server key itself
        Assert.Null(context.Describe(old)!.ServerKey);
    }

    [Fact]
    public void Broken_requests_are_other_signatures_and_never_throw()
    {
        foreach (var m in Recorded("22.04"))
            for (var cut = 5; cut < m.Length; cut++)
                new ConnectionContext().Describe(m[..cut]);
        Assert.Equal(SignKind.Other, new ConnectionContext().Describe([0, 0, 0, 1, 13])!.Kind);
    }

    [Fact]
    public void Control_characters_in_the_user_name_are_removed()
    {
        var m = Recorded("20.04")[1];
        var i = m.AsSpan().IndexOf("deploy"u8);
        m[i] = (byte)'\n';
        Assert.Equal("?eploy", new ConnectionContext().Describe(m)!.User);
    }
}

public class KnownHostsTests
{
    private static readonly byte[] Key = [0, 0, 0, 11, .. "ssh-ed25519"u8, 0, 0, 0, 2, 1, 2], Other = [9, 9, 9];
    private static string B64(byte[] k) => Convert.ToBase64String(k);
    private static string Hash(string name)
    {
        byte[] salt = [.. Enumerable.Range(1, 20).Select(i => (byte)i)];
        return $"|1|{B64(salt)}|{B64(HMACSHA1.HashData(salt, System.Text.Encoding.ASCII.GetBytes(name)))}";
    }

    [Fact]
    public void Plain_entry() =>
        Assert.Equal("example.org", KnownHosts.Find([$"other.org ssh-ed25519 {B64(Other)}", $"example.org,192.0.2.1 ssh-ed25519 {B64(Key)} note"], Key, []));

    [Fact]
    public void Name_is_preferred_to_address() =>
        Assert.Equal("example.org", KnownHosts.Find([$"192.0.2.1 x {B64(Key)}", $"example.org x {B64(Key)}"], Key, []));

    [Fact]
    public void Name_from_the_command_line_is_preferred() =>
        Assert.Equal("b.org", KnownHosts.Find([$"a.org,b.org x {B64(Key)}"], Key, ["b.org"]));

    [Fact]
    public void Entry_with_port() =>
        Assert.Equal("example.org:2222", KnownHosts.Find([$"[example.org]:2222 x {B64(Key)}"], Key, []));

    [Fact]
    public void Hashed_entry_is_found_through_the_command_line() =>
        Assert.Equal("example.org", KnownHosts.Find([$"{Hash("example.org")} x {B64(Key)}"], Key, ["nope", "example.org"]));

    [Fact]
    public void Hashed_entry_with_port() =>
        Assert.Equal("example.org:2222", KnownHosts.Find([$"{Hash("[example.org]:2222")} x {B64(Key)}"], Key, ["[example.org]:2222"]));

    [Fact]
    public void Hashed_entry_without_a_hint_stays_unknown() =>
        Assert.Null(KnownHosts.Find([$"{Hash("example.org")} x {B64(Key)}"], Key, []));

    [Theory]
    [InlineData("# example.org x KEY")]
    [InlineData("@revoked example.org x KEY")]
    [InlineData("*.example.org,!a.example.org x KEY")]
    [InlineData("example.org x not-base64")]
    [InlineData("|1|broken x KEY")]
    [InlineData("example.org")]
    public void Unusable_lines_are_skipped(string line) =>
        Assert.Null(KnownHosts.Find([line.Replace("KEY", B64(Key))], Key, ["example.org"]));

    [Theory]
    [InlineData("ssh git@github.com git-upload-pack 'a/b.git'", "github.com")]
    [InlineData("\"C:\\Program Files\\OpenSSH\\ssh.exe\" -o SendEnv=GIT_PROTOCOL -p 2222 deploy@example.org ls", "[example.org]:2222")]
    [InlineData("ssh -p2222 -v example.org", "[example.org]:2222")]
    [InlineData("ssh ssh://me@example.org:2200/x", "[example.org]:2200")]
    [InlineData("ssh -T -D 1080 Example.org", "example.org")]
    public void Hosts_from_the_command_line(string command, string expected) =>
        Assert.Contains(expected, KnownHosts.HostsFromCommandLine(command, []));

    [Fact]
    public void Alias_is_resolved_with_the_ssh_config()
    {
        string[] config = ["Host other", "  HostName no.org", "Host web w2 # note", "\tHostName = example.org", "  Port 2222"];
        Assert.Contains("[example.org]:2222", KnownHosts.HostsFromCommandLine("ssh web", config));
        Assert.DoesNotContain("no.org", KnownHosts.HostsFromCommandLine("ssh web", config));
    }

    [Fact]
    public void Fingerprint_looks_like_the_one_ssh_prints() =>
        Assert.Equal("SHA256:" + Convert.ToBase64String(SHA256.HashData(Key)).TrimEnd('='), KnownHosts.Fingerprint(Key));
}

public class OriginTests
{
    private sealed class Table : Dictionary<int, ProcessEntry>, IProcessTable
    {
        public ProcessEntry? Find(int id) => TryGetValue(id, out var p) ? p : null;
        /// <summary>Adds a chain, client first. Every process is one second older than the one before it.</summary>
        public static Table Chain(params string[] names)
        {
            var t = new Table();
            for (var i = 0; i < names.Length; i++) t[i + 1] = new(i + 1, i + 2, names[i], T0.AddSeconds(-i), "cmd " + names[i]);
            return t;
        }
        public static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    }

    [Fact]
    public void Git_started_by_vs_code() =>
        Assert.Equal(new Origin("Git", "VS Code"), Origin.Find(Table.Chain("ssh.exe", "sh.exe", "git.exe", "git.exe", "Code.exe", "explorer.exe"), 1));

    [Fact]
    public void Plain_ssh_in_a_terminal() =>
        Assert.Equal(new Origin("ssh", "Windows Terminal"), Origin.Find(Table.Chain("ssh.exe", "pwsh.exe", "WindowsTerminal.exe", "explorer.exe"), 1));

    [Fact]
    public void Ssh_in_the_terminal_of_vs_code() =>
        Assert.Equal(new Origin("ssh", "VS Code"), Origin.Find(Table.Chain("ssh.exe", "pwsh.exe", "Code.exe"), 1));

    [Fact]
    public void Shell_is_named_when_nothing_better_is_known() =>
        Assert.Equal(new Origin("ssh", "PowerShell"), Origin.Find(Table.Chain("ssh.exe", "pwsh.exe", "explorer.exe"), 1));

    [Fact]
    public void Unknown_client_keeps_its_name() =>
        Assert.Equal(new Origin("mytool", null), Origin.Find(Table.Chain("mytool.exe", "explorer.exe"), 1));

    [Theory]
    [InlineData("Code.exe", "ssh.exe", "sh.exe", "git.exe", "Code.exe")]
    [InlineData("git.exe", "ssh.exe", "git.exe", "pwsh.exe", "explorer.exe")]
    [InlineData("pwsh.exe", "ssh.exe", "pwsh.exe", "explorer.exe")]
    [InlineData("mytool.exe", "mytool.exe", "explorer.exe")]
    public void File_is_that_of_the_program_the_user_knows_best(string expected, params string[] chain)
    {
        var t = new WithFiles(Table.Chain(chain));
        Assert.Equal(@"C:\" + expected, Origin.Find(t, 1).File);
    }

    private sealed class WithFiles(IProcessTable inner) : IProcessTable
    {
        public ProcessEntry? Find(int id) => inner.Find(id) is { } p ? p with { File = @"C:\" + p.Name } : null;
    }

    [Fact]
    public void Own_process_has_a_file() =>
        Assert.Equal(Environment.ProcessPath, new ProcessTable().Find(Environment.ProcessId)!.File, ignoreCase: true);

    [Fact]
    public void Client_that_is_gone_is_unknown() => Assert.Equal(new Origin(null, null), Origin.Find(new Table(), 1));

    [Fact]
    public void Reused_process_id_is_not_a_parent()
    {
        var t = Table.Chain("ssh.exe", "git.exe");
        t[2] = t[2] with { Started = Table.T0.AddSeconds(5) }; // younger than its "child"
        Assert.Equal(new Origin("ssh", null), Origin.Find(t, 1));
    }

    [Fact]
    public void Loop_of_process_ids_ends()
    {
        var t = Table.Chain("ssh.exe", "sh.exe");
        t[2] = t[2] with { ParentId = 1, Started = Table.T0 };
        Assert.Equal("ssh", Origin.Find(t, 1).Program);
    }
}
