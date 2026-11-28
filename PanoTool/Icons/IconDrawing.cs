using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Zenkei.Icons;

/// <summary>
/// An icon drawn from a fragment of SVG, as an Avalonia image.
///
/// This is not a general SVG renderer.  It understands what the bundled icon sets
/// actually use — paths, circles, rectangles, groups, <c>use</c>, fills, strokes (width,
/// caps, joins, dashes), fill rules, opacity and transforms.  Paint written as
/// "currentColor" (which is how the sets draw) or not written at all takes the colour
/// the drawing is built with; a colour spelled out in the markup is kept, which is how
/// an icon saved in a project carries the colours chosen for it.  Path data goes
/// through Avalonia's own parser, which reads the compact notation the sets use.
///
/// Immutable once built, so one instance can be drawn anywhere, any number of times.
/// </summary>
public sealed class IconDrawing : IImage
{
    private readonly record struct Shape(Geometry Geometry, IBrush? Fill, IPen? Stroke, double Opacity);

    private readonly List<Shape> _shapes;

    /// <summary>The grid the icon was drawn on (24 × 24 for most sets).</summary>
    public Size Size { get; }

    /// <summary>
    /// True when the drawing is a complete marker badge (its own disc included) rather
    /// than a glyph to put on the marker type's disc.  Set by <see cref="WholeBadgeAttribute"/>
    /// on the document's root element.
    /// </summary>
    public bool IsWholeBadge { get; }

    /// <summary>Root attribute that marks a saved icon as a complete badge: <c>data-zk-badge="full"</c>.</summary>
    public const string WholeBadgeAttribute = "data-zk-badge";
    /// <summary>The attribute's value, and with the name what the exporter looks for.</summary>
    public const string WholeBadgeMarker = "data-zk-badge=\"full\"";

    private IconDrawing(Size size, List<Shape> shapes, bool wholeBadge)
    {
        Size         = size;
        _shapes      = shapes;
        IsWholeBadge = wholeBadge;
    }

    /// <summary>True when nothing would be drawn.</summary>
    public bool IsEmpty => _shapes.Count == 0;

    // ── Building ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds a drawing from the inside of an <c>&lt;svg&gt;</c> element (what the icon
    /// sets store), on a <paramref name="size"/> × <paramref name="size"/> grid.
    /// Returns null when the markup cannot be read or draws nothing.
    /// </summary>
    public static IconDrawing? FromBody(string? body, int size, Color color)
    {
        if (string.IsNullOrWhiteSpace(body) || size <= 0) return null;
        try
        {
            // xlink is declared in case a set writes xlink:href.
            var root = XElement.Parse(
                $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\">{body}</svg>");
            return Build(root, new Size(size, size), color, wholeBadge: false);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Builds a drawing from a whole SVG document (a custom icon saved in a project),
    /// taking the grid from its <c>viewBox</c> or <c>width</c>/<c>height</c>.
    /// Returns null when it cannot be read or draws nothing.
    /// </summary>
    public static IconDrawing? FromDocument(string? svg, Color color)
    {
        if (string.IsNullOrWhiteSpace(svg)) return null;
        try
        {
            var root = XElement.Parse(svg);
            if (root.Name.LocalName != "svg") return null;

            var size = new Size(24, 24);
            var box  = Numbers((string?)root.Attribute("viewBox"));
            if (box.Count == 4 && box[2] > 0 && box[3] > 0)
                size = new Size(box[2], box[3]);
            else if (Number(root, "width") is > 0 and var w && Number(root, "height") is > 0 and var h)
                size = new Size(w, h);
            return Build(root, size, color, wholeBadge: (string?)root.Attribute(WholeBadgeAttribute) == "full");
        }
        catch
        {
            return null;
        }
    }

    private static IconDrawing? Build(XElement root, Size size, Color color, bool wholeBadge)
    {
        var brush = new ImmutableSolidColorBrush(color);
        var byId  = root.Descendants()
            .Where(e => e.Attribute("id") != null)
            .GroupBy(e => (string)e.Attribute("id")!)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var shapes = new List<Shape>();
        foreach (var child in root.Elements())
            Walk(child, Style.Default, brush, byId, shapes, depth: 0);
        return shapes.Count == 0 ? null : new IconDrawing(size, shapes, wholeBadge);
    }

    /// <summary>
    /// What a fill or stroke is painted with: nothing, the drawing's own colour
    /// ("currentColor", or nothing said), or a colour spelled out in the markup.
    /// </summary>
    private readonly record struct Paint(bool None, Color? Explicit)
    {
        public static readonly Paint Inherit = new(false, null);
        public static readonly Paint Nothing = new(true, null);

        public static Paint Parse(string value)
        {
            var text = value.Trim();
            if (text.Equals("none", StringComparison.OrdinalIgnoreCase)) return Nothing;
            if (text.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) return Inherit;
            // Anything unreadable (a gradient reference, say) falls back to the drawing's colour.
            return Color.TryParse(text, out var color) ? new Paint(false, color) : Inherit;
        }

        public ImmutableSolidColorBrush? Brush(ImmutableSolidColorBrush own) =>
            None ? null : Explicit is { } color ? new ImmutableSolidColorBrush(color) : own;
    }

    /// <summary>The presentation attributes that are inherited down the tree.</summary>
    private readonly record struct Style(
        Paint Fill, Paint Stroke, double StrokeWidth, PenLineCap Cap, PenLineJoin Join, double MiterLimit,
        IReadOnlyList<double>? Dashes, bool EvenOdd, double Opacity, Matrix Transform)
    {
        // SVG's own defaults: filled, not stroked.
        public static readonly Style Default = new(
            Fill: Paint.Inherit, Stroke: Paint.Nothing, StrokeWidth: 1, PenLineCap.Flat, PenLineJoin.Miter, 4,
            Dashes: null, EvenOdd: false, Opacity: 1, Matrix.Identity);

        public Style With(XElement e)
        {
            var style = this;
            if ((string?)e.Attribute("fill") is { } fill)       style = style with { Fill = Paint.Parse(fill) };
            if ((string?)e.Attribute("stroke") is { } stroke)   style = style with { Stroke = Paint.Parse(stroke) };
            if (Number(e, "stroke-width") is { } width)         style = style with { StrokeWidth = Math.Max(0, width) };
            if (Number(e, "stroke-miterlimit") is { } miter)    style = style with { MiterLimit = Math.Max(1, miter) };
            if ((string?)e.Attribute("stroke-linecap") is { } cap)
                style = style with { Cap = cap switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => PenLineCap.Flat } };
            if ((string?)e.Attribute("stroke-linejoin") is { } join)
                style = style with { Join = join switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, _ => PenLineJoin.Miter } };
            if ((string?)e.Attribute("stroke-dasharray") is { } dashes)
                style = style with { Dashes = IsNone(dashes) ? null : Numbers(dashes) };
            if ((string?)e.Attribute("fill-rule") is { } rule)  style = style with { EvenOdd = rule == "evenodd" };
            // Opacity is not inherited in SVG, it compounds; multiplying down the tree
            // gives the same picture for shapes that do not overlap.
            if (Number(e, "opacity") is { } opacity)            style = style with { Opacity = Opacity * Math.Clamp(opacity, 0, 1) };
            if ((string?)e.Attribute("transform") is { } text)  style = style with { Transform = ParseTransform(text) * Transform };
            return style;
        }

        private static bool IsNone(string value) => value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);
    }

    private static void Walk(XElement element, Style inherited, ImmutableSolidColorBrush brush,
        Dictionary<string, XElement> byId, List<Shape> shapes, int depth)
    {
        if (depth > 16) return; // a <use> loop, or markup far deeper than any icon

        var style = inherited.With(element);
        switch (element.Name.LocalName)
        {
            case "g":
                foreach (var child in element.Elements())
                    Walk(child, style, brush, byId, shapes, depth + 1);
                break;

            case "use":
            {
                var href = (string?)element.Attribute("href")
                        ?? (string?)element.Attributes().FirstOrDefault(a => a.Name.LocalName == "href");
                if (href is { Length: > 1 } && href[0] == '#' && byId.TryGetValue(href[1..], out var target))
                {
                    var offset = Matrix.CreateTranslation(Number(element, "x") ?? 0, Number(element, "y") ?? 0);
                    Walk(target, style with { Transform = offset * style.Transform }, brush, byId, shapes, depth + 1);
                }
                break;
            }

            case "path":
                if ((string?)element.Attribute("d") is { Length: > 0 } data)
                    // F0 / F1 is how Avalonia's path syntax carries the fill rule.
                    Add(StreamGeometry.Parse((style.EvenOdd ? "F0 " : "F1 ") + data), style, brush, shapes);
                break;

            case "circle":
                if (Number(element, "r") is > 0 and var r)
                {
                    var cx = Number(element, "cx") ?? 0;
                    var cy = Number(element, "cy") ?? 0;
                    Add(new EllipseGeometry(new Rect(cx - r, cy - r, r * 2, r * 2)), style, brush, shapes);
                }
                break;

            case "rect":
                if (Number(element, "width") is > 0 and var w && Number(element, "height") is > 0 and var h)
                {
                    var x  = Number(element, "x") ?? 0;
                    var y  = Number(element, "y") ?? 0;
                    var rx = Number(element, "rx") ?? Number(element, "ry") ?? 0;
                    var ry = Number(element, "ry") ?? rx;
                    Add(RoundedRect(x, y, w, h, Math.Min(rx, w / 2), Math.Min(ry, h / 2)), style, brush, shapes);
                }
                break;

            // defs, title and anything else: nothing to draw here (defs are reached through <use>).
        }
    }

    private static void Add(Geometry geometry, Style style, ImmutableSolidColorBrush brush, List<Shape> shapes)
    {
        var fill   = style.Fill.Brush(brush);
        var stroke = style.StrokeWidth > 0 ? style.Stroke.Brush(brush) : null;
        if (fill is null && stroke is null) return;
        if (!style.Transform.IsIdentity)
            geometry.Transform = new MatrixTransform(style.Transform);

        IPen? pen = null;
        if (stroke is not null)
        {
            // Avalonia's dashes are in multiples of the line width; SVG's are lengths.
            var dashes = style.Dashes is { Count: > 0 } d
                ? new ImmutableDashStyle(d.Select(v => v / style.StrokeWidth), 0)
                : null;
            pen = new ImmutablePen(stroke, style.StrokeWidth, dashes, style.Cap, style.Join, style.MiterLimit);
        }
        shapes.Add(new Shape(geometry, fill, pen, style.Opacity));
    }

    private static Geometry RoundedRect(double x, double y, double w, double h, double rx, double ry)
    {
        if (rx <= 0 || ry <= 0) return new RectangleGeometry(new Rect(x, y, w, h));
        string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        return StreamGeometry.Parse(
            $"M{N(x + rx)},{N(y)} H{N(x + w - rx)} A{N(rx)},{N(ry)} 0 0 1 {N(x + w)},{N(y + ry)} " +
            $"V{N(y + h - ry)} A{N(rx)},{N(ry)} 0 0 1 {N(x + w - rx)},{N(y + h)} " +
            $"H{N(x + rx)} A{N(rx)},{N(ry)} 0 0 1 {N(x)},{N(y + h - ry)} " +
            $"V{N(y + ry)} A{N(rx)},{N(ry)} 0 0 1 {N(x + rx)},{N(y)} Z");
    }

    // ── Small parsers ─────────────────────────────────────────────────────────

    private static double? Number(XElement element, string attribute) =>
        (string?)element.Attribute(attribute) is { } text
        && double.TryParse(text.Trim().TrimEnd('p', 'x'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && double.IsFinite(value)
            ? value
            : null;

    /// <summary>The numbers in a space- or comma-separated list; empty when there are none.</summary>
    private static List<double> Numbers(string? text)
    {
        var result = new List<double>();
        foreach (var part in (text ?? "").Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
                result.Add(value);
        return result;
    }

    /// <summary>
    /// An SVG transform list ("translate(2 3) scale(1.2)") as one matrix.  Functions it
    /// does not know are skipped.  The list applies right to left, as in SVG.
    /// </summary>
    internal static Matrix ParseTransform(string? text)
    {
        var result = Matrix.Identity;
        if (string.IsNullOrWhiteSpace(text)) return result;

        foreach (var part in text.Split(')', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var open = part.IndexOf('(');
            if (open <= 0) continue;
            var name = part[..open].Trim().TrimStart(',').Trim();
            var a    = Numbers(part[(open + 1)..]);

            var matrix = name switch
            {
                "translate" when a.Count >= 1 => Matrix.CreateTranslation(a[0], a.Count > 1 ? a[1] : 0),
                "scale"     when a.Count >= 1 => Matrix.CreateScale(a[0], a.Count > 1 ? a[1] : a[0]),
                "rotate"    when a.Count == 1 => Matrix.CreateRotation(a[0] * Math.PI / 180),
                "rotate"    when a.Count >= 3 => Matrix.CreateTranslation(-a[1], -a[2])
                                                 * Matrix.CreateRotation(a[0] * Math.PI / 180)
                                                 * Matrix.CreateTranslation(a[1], a[2]),
                "matrix"    when a.Count >= 6 => new Matrix(a[0], a[1], a[2], a[3], a[4], a[5]),
                _                             => Matrix.Identity,
            };
            // Each function works in the coordinate system the ones before it set up.
            result = matrix * result;
        }
        return result;
    }

    // ── Drawing ───────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
    {
        if (context == null || sourceRect.Width <= 0 || sourceRect.Height <= 0) return;
        if (destRect.Width <= 0 || destRect.Height <= 0) return;

        var transform =
            Matrix.CreateTranslation(-sourceRect.X, -sourceRect.Y)
            * Matrix.CreateScale(destRect.Width / sourceRect.Width, destRect.Height / sourceRect.Height)
            * Matrix.CreateTranslation(destRect.X, destRect.Y);

        using (context.PushClip(destRect))
        using (context.PushTransform(transform))
        {
            foreach (var shape in _shapes)
            {
                if (shape.Opacity < 1)
                {
                    using (context.PushOpacity(shape.Opacity))
                        context.DrawGeometry(shape.Fill, shape.Stroke, shape.Geometry);
                }
                else
                {
                    context.DrawGeometry(shape.Fill, shape.Stroke, shape.Geometry);
                }
            }
        }
    }
}
