using System.Text;
using Blimko.Pin;
using Blimko.Ssh;
using Blimko;

/// <summary>Only works on temporary files.</summary>
public sealed class AgentConfTests : IDisposable
{
    private const string Ours = @"C:\Users\me\AppData\Local\Programs\Blimko\bin\blimko-pin.exe";
    private readonly string _folder = Directory.CreateTempSubdirectory("blimko-conf-").FullName;
    private string File_ => Path.Combine(_folder, "gpg-agent.conf");
    private AgentConf Conf => new(File_);
    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData("", Ours)] // empty
    [InlineData("enable-putty-support\r\n", "enable-putty-support\r\n" + "pinentry-program " + Ours + "\r\n")]
    [InlineData("enable-putty-support\n", "enable-putty-support\n" + "pinentry-program " + Ours + "\n")]
    [InlineData("a\nb", "a\nb\n" + "pinentry-program " + Ours)] // no final line break
    [InlineData("# pinentry-program C:\\x.exe\n", "# pinentry-program C:\\x.exe\n" + "pinentry-program " + Ours + "\n")]
    [InlineData("a # mine\r\npinentry-program C:\\my own\\p.exe\r\nb\r\n", "a # mine\r\npinentry-program " + Ours + "\r\nb\r\n")]
    [InlineData("  pinentry-program\t \"C:\\p.exe\"  \nb", "pinentry-program " + Ours + "\nb")]
    [InlineData("pinentry-program C:\\1.exe\npinentry-program C:\\2.exe\n", "pinentry-program C:\\1.exe\npinentry-program " + Ours + "\n")] // the last one counts
    [InlineData("pinentry-program C:\\p.exe", "pinentry-program " + Ours)]
    [InlineData("pinentry-programs x\n", "pinentry-programs x\n" + "pinentry-program " + Ours + "\n")]
    public void Only_the_one_line_changes_and_comes_back_exactly(string before, string after)
    {
        File.WriteAllText(File_, before);
        var change = Conf.SwitchOn(Ours);
        Assert.Equal(after == Ours ? "pinentry-program " + Ours + Environment.NewLine : after, File.ReadAllText(File_));
        Assert.Equal(Ours, Conf.Program);
        Assert.Equal(before, File.ReadAllText(File_ + AgentConf.BackupSuffix));

        Assert.True(Conf.SwitchOff(Ours, change));
        Assert.Equal(before, File.ReadAllText(File_));
    }

    [Fact]
    public void Previous_program_is_remembered()
    {
        File.WriteAllText(File_, "  pinentry-program   C:\\my own\\p.exe  \n");
        Assert.Equal(@"C:\my own\p.exe", Conf.Program);
        Assert.Equal(@"C:\my own\p.exe", Conf.SwitchOn(Ours)!.PreviousProgram);
        File.WriteAllText(File_, "pinentry-program \"C:\\my own\\p.exe\"\n");
        Assert.Equal(@"C:\my own\p.exe", Conf.Program);
        File.WriteAllText(File_, "x\n");
        Assert.Null(Conf.Program);
        Assert.Null(Conf.SwitchOn(Ours)!.PreviousProgram);
    }

    [Fact]
    public void Missing_file_is_missing_again_afterwards()
    {
        var conf = new AgentConf(Path.Combine(_folder, "new", "gpg-agent.conf"));
        Assert.Null(conf.Program);
        var change = conf.SwitchOn(Ours);
        Assert.Equal(Ours, conf.Program);
        Assert.True(conf.SwitchOff(Ours, change));
        Assert.False(File.Exists(Path.Combine(_folder, "new", "gpg-agent.conf")));
    }

    [Fact]
    public void New_file_with_lines_of_the_user_stays()
    {
        var change = Conf.SwitchOn(Ours);
        File.AppendAllText(File_, "default-cache-ttl 60\r\n");
        Assert.True(Conf.SwitchOff(Ours, change));
        Assert.Equal("default-cache-ttl 60\r\n", File.ReadAllText(File_));
    }

    [Fact]
    public void Lines_the_user_added_meanwhile_stay()
    {
        File.WriteAllText(File_, "a\npinentry-program C:\\p.exe\n");
        var change = Conf.SwitchOn(Ours);
        File.WriteAllText(File_, "new\n" + File.ReadAllText(File_) + "last\n");
        Conf.SwitchOff(Ours, change);
        Assert.Equal("new\na\npinentry-program C:\\p.exe\nlast\n", File.ReadAllText(File_));
    }

    [Theory]
    [InlineData("pinentry-program C:\\other.exe\n")]
    [InlineData("pinentry-program C:\\Users\\me\\AppData\\Local\\Programs\\Blimko\\bin\\blimko-pin.exe\npinentry-program C:\\other.exe\n")]
    [InlineData("a\n")]
    [InlineData(null)]
    public void Changed_by_someone_else_stays_as_it_is(string? now)
    {
        File.WriteAllText(File_, "a\n");
        var change = Conf.SwitchOn(Ours);
        if (now is null) File.Delete(File_);
        else File.WriteAllText(File_, now);
        Assert.False(Conf.SwitchOff(Ours, change));
        Assert.Equal(now, File.Exists(File_) ? File.ReadAllText(File_) : null);
    }

    [Fact]
    public void Switching_on_twice_keeps_the_copy_and_the_memory()
    {
        File.WriteAllText(File_, "pinentry-program C:\\p.exe\n");
        Assert.NotNull(Conf.SwitchOn(Ours));
        Assert.Null(Conf.SwitchOn(Ours.ToUpperInvariant())); // nothing changed, so the first memory stays valid
        Assert.Equal("pinentry-program C:\\p.exe\n", File.ReadAllText(File_ + AgentConf.BackupSuffix));
    }

    [Fact]
    public void Without_a_memory_our_line_is_removed()
    {
        File.WriteAllText(File_, "a\npinentry-program " + Ours + "\n");
        Assert.True(Conf.SwitchOff(Ours, null));
        Assert.Equal("a\n", File.ReadAllText(File_));
    }

    [Fact]
    public void Other_bytes_are_kept_whatever_their_encoding()
    {
        byte[] before = [.. "# J"u8, 0xfc, .. "rgen "u8, 0xc3, 0xbc, 0x81, .. "\n"u8];
        File.WriteAllBytes(File_, before);
        var change = Conf.SwitchOn(Ours);
        Assert.Equal(before, File.ReadAllBytes(File_)[..before.Length]);
        Conf.SwitchOff(Ours, change);
        Assert.Equal(before, File.ReadAllBytes(File_));
    }

    /// <summary>GnuPG 2.2 reads such a path in the local encoding of Windows and other versions may not, so a wrong guess would lock the user out.</summary>
    [Theory]
    [InlineData("C:\\Users\\J\u00fcrgen\\blimko-pin.exe")]
    [InlineData("C:\\a\nb.exe")]
    [InlineData("")]
    public void Path_that_gpg_agent_might_not_understand_is_refused(string path)
    {
        File.WriteAllText(File_, "a\n");
        Assert.Throws<ArgumentException>(() => Conf.SwitchOn(path));
        Assert.Equal("a\n", File.ReadAllText(File_));
    }

    [Fact]
    public void File_in_a_strange_encoding_is_not_touched()
    {
        File.WriteAllText(File_, "a\r\n", Encoding.Unicode);
        var before = File.ReadAllBytes(File_);
        Assert.Throws<InvalidDataException>(() => Conf.SwitchOn(Ours));
        Assert.Equal(before, File.ReadAllBytes(File_));
    }

    [Fact]
    public void Change_can_be_kept_in_the_settings()
    {
        File.WriteAllText(File_, "  pinentry-program C:\\p.exe \n");
        var change = Conf.SwitchOn(Ours);
        var kept = System.Text.Json.JsonSerializer.Deserialize<AgentConfChange>(System.Text.Json.JsonSerializer.Serialize(change));
        Conf.SwitchOff(Ours, kept);
        Assert.Equal("  pinentry-program C:\\p.exe \n", File.ReadAllText(File_));
    }
}
