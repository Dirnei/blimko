using Blimko.Activity;
using Blimko;

public sealed class PictureFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("blimko-test-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>git.exe has no icon, but its installer brings one.</summary>
    [WindowsTheory]
    [InlineData(@"cmd\git.exe")]
    [InlineData(@"mingw64\bin\git.exe")]
    [InlineData(@"mingw64\libexec\git-core\git.exe")]
    public void Git_has_the_icon_of_its_installation(string program)
    {
        var git = Create(program);
        Assert.Equal(git, PictureFiles.OfProgram(git));
        var icon = Create(@"mingw64\share\git\git-for-windows.ico");
        Assert.Equal(icon, PictureFiles.OfProgram(git));
        var other = Create(@"cmd\other.exe");
        Assert.Equal(other, PictureFiles.OfProgram(other));
    }

    [Theory]
    [InlineData(@"C:\no\such\git.exe")]
    [InlineData(@"\\server\share\git.exe")]
    [InlineData("git.exe")]
    public void Files_that_are_missing_or_in_the_network_are_not_used(string program) => Assert.Null(PictureFiles.OfProgram(program));

    private string Create(string name)
    {
        var file = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return file;
    }
}
