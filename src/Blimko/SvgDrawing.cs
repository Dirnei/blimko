using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Blimko;

/// <summary>Draws the simple SVG files in assets/logo: rect, circle, ellipse, path and groups that pass on their style.</summary>
public static class SvgDrawing
{
    public static (DrawingGroup Drawing, Rect ViewBox) Read(string svg)
    {
        var root = XElement.Parse(svg);
        var v = root.Attribute("viewBox")!.Value.Split(' ').Select(Number).ToArray();
        var box = new Rect(v[0], v[1], v[2], v[3]);
        var group = new DrawingGroup();
        // Keeps the size the same for all faces, whatever they contain.
        group.Children.Add(new GeometryDrawing { Brush = Brushes.Transparent, Geometry = new RectangleGeometry(box) });
        Add(group, root, new());
        return (group, box);
    }

    private sealed record Style(string? Fill = "#000", string? Stroke = null, double Width = 1, bool Round = false);

    private static void Add(DrawingGroup group, XElement parent, Style inherited)
    {
        foreach (var e in parent.Elements())
        {
            string? Attribute(string name) => e.Attribute(name)?.Value;
            double N(string name) => Attribute(name) is { } s ? Number(s) : 0;
            var style = new Style(Attribute("fill") ?? inherited.Fill, Attribute("stroke") ?? inherited.Stroke,
                Attribute("stroke-width") is { } w ? Number(w) : inherited.Width, Attribute("stroke-linecap") is { } c ? c == "round" : inherited.Round);
            if (Attribute("transform") is { } t && !t.StartsWith("rotate(0 ")) throw new NotSupportedException("transform " + t);

            Rect Around(double rx, double ry) => new(N("cx") - rx, N("cy") - ry, 2 * rx, 2 * ry);
            Geometry? shape = e.Name.LocalName switch
            {
                "rect" => new RectangleGeometry(new(N("x"), N("y"), N("width"), N("height"))) { RadiusX = N("rx"), RadiusY = N("rx") },
                "circle" => new EllipseGeometry(Around(N("r"), N("r"))),
                "ellipse" => new EllipseGeometry(Around(N("rx"), N("ry"))),
                "path" => Geometry.Parse(Attribute("d")!),
                "g" => null,
                _ => throw new NotSupportedException(e.Name.LocalName),
            };
            if (shape is null) { Add(group, e, style); continue; }

            group.Children.Add(new GeometryDrawing
            {
                Geometry = shape,
                Brush = style.Fill is null or "none" ? null : Brush(style.Fill),
                Pen = style.Stroke is null or "none" ? null : style.Round
                    ? new ImmutablePen(Brush(style.Stroke), style.Width, null, PenLineCap.Round, PenLineJoin.Round)
                    : new ImmutablePen(Brush(style.Stroke), style.Width, null, PenLineCap.Flat, PenLineJoin.Miter, 4),
            });
        }
    }

    private static ImmutableSolidColorBrush Brush(string color) => new(Color.Parse(color));
    private static double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
