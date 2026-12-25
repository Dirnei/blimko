using Blimko.Activity;
using Blimko.Checks;
using Blimko;

public class IconTests
{
    private static readonly string[] Debian =
    [
        "LargeTile.scale-200.png", "SplashScreen.scale-200.png", "Square150x150Logo.scale-200.png", "Square44x44Logo.scale-200.png",
        "Square44x44Logo.altform-lightunplated_targetsize-16.png", "Square44x44Logo.altform-lightunplated_targetsize-48.png",
        "Square44x44Logo.altform-unplated_targetsize-16.png", "Square44x44Logo.altform-unplated_targetsize-48.png", "Square44x44Logo.altform-unplated_targetsize-256.png",
    ];

    [Fact]
    public void Store_logo_fits_the_theme_and_is_large_enough()
    {
        Assert.Equal("Square44x44Logo.altform-unplated_targetsize-48.png", PictureFiles.PickLogo(Debian, light: false));
        Assert.Equal("Square44x44Logo.altform-lightunplated_targetsize-48.png", PictureFiles.PickLogo(Debian, light: true));
        Assert.Equal("Square44x44Logo.scale-200.png", PictureFiles.PickLogo(Debian[..4], light: true));
        Assert.Equal("Square150x150Logo.scale-200.png", PictureFiles.PickLogo(Debian[..3], light: true));
        Assert.Null(PictureFiles.PickLogo([], light: true));
    }

    [WindowsFact]
    public void Program_icon_comes_from_the_program() => Screen.Run(() =>
    {
        var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Assert.NotNull(Icons.Find(new(Symbol.Terminal) { File = program }, light: false));
    });

    [Theory]
    [InlineData(@"C:\not\there.exe")]
    [InlineData(@"\\server\share\x.exe")] // could wait for a network that is not there
    [InlineData("")]
    public void Without_an_icon_there_is_none(string file)
    {
        Assert.Null(Icons.Find(new(Symbol.Terminal) { File = file }, light: false));
        Assert.Null(Icons.Find(new(Symbol.Terminal) { System = "no such system" }, light: false));
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("missing")]
    [InlineData("asleep")]
    public void Faces_are_there(string face) => Screen.Run(() => Assert.NotNull(Icons.Find(new(Symbol.Key) { Face = face }, light: false)));
}
