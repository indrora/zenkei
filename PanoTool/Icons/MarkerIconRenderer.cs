using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using FluentIcons.Avalonia;
using FluentIcons.Common;

namespace Zenkei.Icons;

/// <summary>
/// Draws marker badges — a type-coloured disc with a white icon — for every place a
/// marker appears in the editor, and renders the bare glyphs to PNG for the exported tour.
///
/// UI thread only: the glyph images are Avalonia objects.
/// </summary>
public static class MarkerIconRenderer
{
    // Glyph box as a fraction of the badge diameter; leaves a comfortable rim.
    private const double GlyphScale = 0.64;

    private static readonly IPen SelectionPen = new ImmutablePen(Brushes.Yellow, 3);

    // One image per symbol, reused for every draw.  Filled variant: outlines get too
    // thin to read at badge size on top of a photo.
    private static readonly Dictionary<Symbol, SymbolImage> s_glyphs = [];

    // Parsed MarkerIcon.PathData, per icon name.
    private static readonly Dictionary<string, Geometry> s_paths = [];

    private static readonly Dictionary<string, (IBrush Fill, IPen Border)> s_palette = [];

    /// <summary>
    /// Draws a marker badge centred on <paramref name="center"/>.
    /// </summary>
    /// <param name="radius">Disc radius in device-independent pixels.</param>
    /// <param name="markerType">Serialised marker type ("info", "scene", "link") — picks the colour.</param>
    /// <param name="selected">Adds the yellow selection ring.</param>
    public static void Draw(DrawingContext context, Point center, double radius,
        string? markerType, MarkerIcon icon, bool selected = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(icon);
        if (radius <= 0) return;

        if (selected)
            context.DrawEllipse(null, SelectionPen, center, radius + 4, radius + 4);

        var (fill, border) = PaletteFor(markerType);
        context.DrawEllipse(fill, border, center, radius, radius);

        var size = radius * 2 * GlyphScale;
        using (context.PushTransform(Matrix.CreateTranslation(center.X - size / 2, center.Y - size / 2)))
            DrawGlyph(context, icon, size);
    }

    /// <summary>
    /// Draws the icon's white glyph into the square (0, 0, size, size).  Callers
    /// position it with a transform: SymbolImage scales to a destination rect but
    /// ignores the rect's offset, so it can only be drawn at the origin.
    /// </summary>
    private static void DrawGlyph(DrawingContext context, MarkerIcon icon, double size)
    {
        if (icon.PathData is { Length: > 0 } data)
        {
            if (!s_paths.TryGetValue(icon.Name, out var geometry))
                s_paths[icon.Name] = geometry = StreamGeometry.Parse(data);
            // Path data is authored on a 24-unit grid, like the font's glyphs.
            using (context.PushTransform(Matrix.CreateScale(size / 24, size / 24)))
                context.DrawGeometry(Brushes.White, null, geometry);
            return;
        }

        context.DrawImage(GlyphFor(icon.Symbol), new Rect(0, 0, size, size));
    }

    /// <summary>
    /// Renders the icon's glyph alone — white on transparent, square — as PNG bytes.
    /// The exported tour draws the coloured disc in CSS and layers this on top.
    /// </summary>
    public static byte[] RenderGlyphPng(MarkerIcon icon, int pixelSize = 96)
    {
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 8);

        using var target = new RenderTargetBitmap(new PixelSize(pixelSize, pixelSize), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
            DrawGlyph(context, icon, pixelSize);

        using var stream = new MemoryStream();
        target.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    /// <summary>
    /// Renders the glyph PNG for each named built-in icon.  Names that are not in the
    /// library are skipped (the exporter then draws a plain disc for them).
    /// </summary>
    public static Dictionary<string, byte[]> RenderGlyphPngs(IEnumerable<string> iconNames, int pixelSize = 96)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in iconNames ?? [])
        {
            if (result.ContainsKey(name)) continue;
            if (MarkerIconLibrary.TryGet(name, out var icon))
                result[icon.Name] = RenderGlyphPng(icon, pixelSize);
        }
        return result;
    }

    private static SymbolImage GlyphFor(Symbol symbol)
    {
        if (!s_glyphs.TryGetValue(symbol, out var image))
        {
            image = new SymbolImage
            {
                Symbol      = symbol,
                IconVariant = IconVariant.Filled,
                Foreground  = Brushes.White,
                // Source size only; DrawImage scales the glyph to the destination rect.
                FontSize    = 48,
            };
            s_glyphs[symbol] = image;
        }
        return image;
    }

    private static (IBrush Fill, IPen Border) PaletteFor(string? markerType)
    {
        var key = markerType ?? "";
        if (!s_palette.TryGetValue(key, out var entry))
        {
            var (fill, border) = MarkerIconLibrary.ColorsFor(markerType);
            entry = (new ImmutableSolidColorBrush(fill),
                     new ImmutablePen(new ImmutableSolidColorBrush(border), 1.5));
            s_palette[key] = entry;
        }
        return entry;
    }
}
