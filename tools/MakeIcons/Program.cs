using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Blimko;

// Turns the SVG files in assets/logo into the icons of the app. Run it after changing one of them:
//   dotnet run --project tools/MakeIcons -- assets/logo src/Blimko.Desktop/Icons [preview.png]

AppBuilder.Configure<Application>().UseSkia().UseHarfBuzz().UseHeadless(new() { UseHeadlessDrawing = false }).SetupWithoutStarting();
string logos = args[0], target = args[1];
int[] small = [16, 20, 24, 32, 40, 48];
var preview = new List<(string Name, RenderTargetBitmap[] Images)>();

foreach (var mood in new[] { "ready", "touch", "missing", "asleep", "update" })
{
    // The dark outline disappears on a dark taskbar. That looks better than a light line around it.
    var images = small.Select(s => Render(Path.Combine(logos, $"tray-{mood}.svg"), s)).ToArray();
    Save(Path.Combine(target, $"tray-{mood}.ico"), images);
    preview.Add((mood, images));

    // The macOS menu bar recolors a template icon itself, so these are black and transparency only.
    var mac = small.Select(s => Render(Path.Combine(logos, $"tray-{mood}-mac.svg"), s)).ToArray();
    Save(Path.Combine(target, $"tray-{mood}-mac.ico"), mac);
    preview.Add((mood + "-mac", mac));
}
Save(Path.Combine(target, "blimko.ico"), [.. small.Append(256).Select(s => Render(Path.Combine(logos, s < 40 ? "tray-ready.svg" : "blimko-icon.svg"), s))]);

// Beside the heading of the PIN window, for screens from 100% to 300%.
Save(Path.Combine(target, "pin-face.ico"), [.. new[] { 76, 95, 114, 133, 152, 190, 228 }.Select(s => Render(Path.Combine(logos, "blimko-touch.svg"), s, tile: true))]);

if (args.Length > 2) Preview(args[2]);

static RenderTargetBitmap Render(string svg, int size, bool tile = false)
{
    var (drawing, box) = SvgDrawing.Read(File.ReadAllText(svg));
    var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
    using var dc = bitmap.CreateDrawingContext();
    var place = Matrix.CreateTranslation(-box.X, -box.Y) * Matrix.CreateScale(size / box.Width, size / box.Height);
    if (tile)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xff, 0xd2, 0x3f)), null, new RoundedRect(new(0, 0, size, size), 16 * size / 76.0));
        place = place * Matrix.CreateScale(60 / 76.0, 60 / 76.0) * Matrix.CreateTranslation(8 * size / 76.0, 8 * size / 76.0);
    }
    using (dc.PushTransform(place)) drawing.Draw(dc);
    return bitmap;
}

static void Save(string file, RenderTargetBitmap[] images)
{
    using var w = new BinaryWriter(File.Create(file));
    var data = images.Select(i => i.PixelSize.Width > 48 ? Png(i) : Dib(i)).ToArray();
    w.Write((short)0); w.Write((short)1); w.Write((short)images.Length);
    var offset = 6 + 16 * images.Length;
    for (var i = 0; i < images.Length; i++)
    {
        var size = (byte)images[i].PixelSize.Width; // 256 becomes 0, as the format wants it
        w.Write(size); w.Write(size); w.Write((short)0); w.Write((short)1); w.Write((short)32);
        w.Write(data[i].Length); w.Write(offset);
        offset += data[i].Length;
    }
    foreach (var d in data) w.Write(d);
}

static byte[] Png(Bitmap image)
{
    using var m = new MemoryStream();
    image.Save(m, PngBitmapEncoderOptions.Default);
    return m.ToArray();
}

static unsafe byte[] Dib(RenderTargetBitmap image)
{
    var size = image.PixelSize.Width;
    var pixels = new byte[size * size * 4];
    fixed (byte* p = pixels) image.CopyPixels(new PixelRect(image.PixelSize), (nint)p, pixels.Length, size * 4);
    // Avalonia stores colours multiplied with their transparency, icons do not.
    for (var i = 0; i < pixels.Length; i += 4)
        if (pixels[i + 3] is var a and > 0 and < 255)
            for (var c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Min(255, (pixels[i + c] * 255 + a / 2) / a);
    if (image.Format == PixelFormat.Rgba8888)
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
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
    var b = new RenderTargetBitmap(new PixelSize(1280, 140 * preview.Count));
    using (var dc = b.CreateDrawingContext())
    using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        for (var row = 0; row < preview.Count; row++)
            for (var dark = 0; dark < 2; dark++)
            {
                var x = dark * 640.0;
                dc.DrawRectangle(new SolidColorBrush(dark == 1 ? Color.FromRgb(0x1c, 0x1c, 0x1c) : Color.FromRgb(0xee, 0xee, 0xee)), null, new Rect(x, row * 140, 640, 140));
                foreach (var image in preview[row].Images.Take(4))
                {
                    var size = image.PixelSize.Width;
                    dc.DrawImage(image, new Rect(x + 10, row * 140 + 5, size * 4, size * 4));
                    dc.DrawImage(image, new Rect(x + 14 + size * 4, row * 140 + 5, size, size));
                    x += size * 4 + 50;
                }
            }
    File.WriteAllBytes(file, Png(b));
}
