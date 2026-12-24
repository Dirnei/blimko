using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace Blimko.App;

/// <summary>Draws the simple SVG files in assets/logo: rect, circle, ellipse, path and groups that pass on their style.</summary>
public static class SvgDrawing
{
    /// <param name="edge">Draws a light line of this width around the whole figure, for dark backgrounds.</param>
    public static (DrawingGroup Drawing, Rect ViewBox) Read(string svg, double edge = 0)
    {
        var root = XElement.Parse(svg);
        var v = root.Attribute("viewBox")!.Value.Split(' ').Select(Number).ToArray();
        var box = new Rect(v[0], v[1], v[2], v[3]);
        var group = new DrawingGroup();
        // Keeps the size the same for all faces, whatever they contain.
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(box)));
        if (edge > 0) Add(group, root, new(), edge);
        Add(group, root, new(), 0);
        group.Freeze();
        return (group, box);
    }

    private sealed record Style(string? Fill = "#000", string? Stroke = null, double Width = 1, bool Round = false);

    private static void Add(DrawingGroup group, XElement parent, Style inherited, double edge)
    {
        foreach (var e in parent.Elements())
        {
            string? Attribute(string name) => e.Attribute(name)?.Value;
            double N(string name) => Attribute(name) is { } s ? Number(s) : 0;
            var style = new Style(Attribute("fill") ?? inherited.Fill, Attribute("stroke") ?? inherited.Stroke,
                Attribute("stroke-width") is { } w ? Number(w) : inherited.Width, Attribute("stroke-linecap") is { } c ? c == "round" : inherited.Round);
            if (Attribute("transform") is { } t && !t.StartsWith("rotate(0 ")) throw new NotSupportedException("transform " + t);

            Geometry? shape = e.Name.LocalName switch
            {
                "rect" => new RectangleGeometry(new(N("x"), N("y"), N("width"), N("height")), N("rx"), N("rx")),
                "circle" => new EllipseGeometry(new(N("cx"), N("cy")), N("r"), N("r")),
                "ellipse" => new EllipseGeometry(new(N("cx"), N("cy")), N("rx"), N("ry")),
                "path" => Geometry.Parse(Attribute("d")!),
                "g" => null,
                _ => throw new NotSupportedException(e.Name.LocalName),
            };
            if (shape is null) { Add(group, e, style, edge); continue; }

            var pen = style.Stroke is null or "none" ? null : Pen(Brush(style.Stroke), style.Width, style.Round);
            var fill = style.Fill is null or "none" ? null : Brush(style.Fill);
            if (edge > 0)
            {
                pen = Pen(Brushes.White, (pen?.Thickness ?? 0) + 2 * edge, true);
                fill = fill is null ? null : Brushes.White;
            }
            group.Children.Add(new GeometryDrawing(fill, pen, shape));
        }
    }

    private static Pen Pen(Brush brush, double width, bool round) => round
        ? new(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }
        : new(brush, width) { MiterLimit = 4 };

    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    private static double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
