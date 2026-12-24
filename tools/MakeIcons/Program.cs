using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Blimko.App;

// Turns the SVG files in assets/logo into the icons of the app. Run it after changing one of them:
//   dotnet run --project tools/MakeIcons -- assets/logo src/Blimko.App/Icons [preview.png]

#pragma warning disable
string logos = args[0], target = args[1];
int[] small = [16, 20, 24, 32, 40, 48];
var preview = new List<(string Name, BitmapSource[] Images)>();

foreach (var mood in new[] { "ready", "touch", "missing", "asleep" })
{
    // The dark outline disappears on a dark taskbar, so there is a light edge around it.
    var images = small.Select(s => Render(Path.Combine(logos, $"tray-{mood}.svg"), s, edge: 1.25)).ToArray();
    Save(Path.Combine(target, $"tray-{mood}.ico"), images);
    preview.Add((mood, images));
}
Save(Path.Combine(target, "blimko.ico"), [.. small.Append(256).Select(s => Render(Path.Combine(logos, s < 40 ? "tray-ready.svg" : "blimko-icon.svg"), s, s < 40 ? 1.25 : 0))]);

if (args.Length > 2) Preview(args[2]);

static BitmapSource Render(string svg, int size, double edge)
{
    var (drawing, box) = SvgDrawing.Read(File.ReadAllText(svg), edge);
    box.Inflate(edge > 0 ? 0.75 : 0, edge > 0 ? 0.75 : 0);
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
    {
        dc.PushTransform(new MatrixTransform(size / box.Width, 0, 0, size / box.Height, -box.X * size / box.Width, -box.Y * size / box.Height));
        dc.DrawDrawing(drawing);
    }
    var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(visual);
    return new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
}

static void Save(string file, BitmapSource[] images)
{
    using var w = new BinaryWriter(File.Create(file));
    var data = images.Select(i => i.PixelWidth == 256 ? Png(i) : Dib(i)).ToArray();
    w.Write((short)0); w.Write((short)1); w.Write((short)images.Length);
    var offset = 6 + 16 * images.Length;
    for (var i = 0; i < images.Length; i++)
    {
        var size = (byte)images[i].PixelWidth; // 256 becomes 0, as the format wants it
        w.Write(size); w.Write(size); w.Write((short)0); w.Write((short)1); w.Write((short)32);
        w.Write(data[i].Length); w.Write(offset);
        offset += data[i].Length;
    }
    foreach (var d in data) w.Write(d);
}

static byte[] Png(BitmapSource image)
{
    var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
    using var m = new MemoryStream();
    encoder.Save(m);
    return m.ToArray();
}

static byte[] Dib(BitmapSource image)
{
    var size = image.PixelWidth;
    var pixels = new byte[size * size * 4];
    image.CopyPixels(pixels, size * 4, 0);
    using var m = new MemoryStream();
    using var w = new BinaryWriter(m);
    w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
    for (var i = 0; i < 6; i++) w.Write(0);
    for (var y = size - 1; y >= 0; y--) w.Write(pixels, y * size * 4, size * 4);
    w.Write(new byte[(size + 31) / 32 * 4 * size]); // the old transparency mask, unused with 32 bits
    w.Flush();
    return m.ToArray();
}

void Preview(string file)
{
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
        for (var row = 0; row < preview.Count; row++)
            for (var dark = 0; dark < 2; dark++)
            {
                var x = dark * 640.0;
                dc.DrawRectangle(new SolidColorBrush(dark == 1 ? Color.FromRgb(0x1c, 0x1c, 0x1c) : Color.FromRgb(0xee, 0xee, 0xee)), null, new(x, row * 140, 640, 140));
                foreach (var image in preview[row].Images.Take(4))
                {
                    var s = image.PixelWidth * 4;
                    dc.DrawImage(image, new(x + 10, row * 140 + 5, s, s));
                    dc.DrawImage(image, new(x + 10 + s + 4, row * 140 + 5, image.PixelWidth, image.PixelWidth));
                    x += s + 50;
                }
            }
    RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
    var b = new RenderTargetBitmap(1280, 140 * preview.Count, 96, 96, PixelFormats.Pbgra32);
    b.Render(visual);
    File.WriteAllBytes(file, Png(b));
}
