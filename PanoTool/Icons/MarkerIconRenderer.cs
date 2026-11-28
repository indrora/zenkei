using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using Material.Icons;

namespace Zenkei.Icons;

/// <summary>
/// Draws marker badges — a type-coloured disc with a white icon — for every place a
/// marker appears in the editor, and renders the bare glyphs to PNG for the exported tour.
///
/// Two things about how badges look belong to the open document and are held here so
/// that every badge on screen can follow them without knowing about the document:
/// the icon <see cref="Theme"/> and the project's custom icons (<see cref="CustomIconProvider"/>).
/// The main view-model sets both and raises <see cref="AppearanceChanged"/>.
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

    // Parsed path geometry: MarkerIcon.PathData per icon name, Material icons per kind.
    private static readonly Dictionary<string, Geometry> s_paths = [];
    private static readonly Dictionary<MaterialIconKind, Geometry> s_materialPaths = [];

    private static readonly Dictionary<string, (IBrush Fill, IPen Border)> s_palette = [];

    // ── Document-wide appearance ──────────────────────────────────────────────

    private static MarkerIconTheme s_theme = MarkerIconTheme.Fluent;

    /// <summary>The icon set built-in icons are drawn with.  Setting it redraws every badge.</summary>
    public static MarkerIconTheme Theme
    {
        get => s_theme;
        set
        {
            if (s_theme == value) return;
            s_theme = value;
            NotifyAppearanceChanged();
        }
    }

    /// <summary>
    /// Returns the image of a custom icon imported into the project, by icon name, or
    /// null if there is none by that name.  Null provider = no custom icons.
    /// </summary>
    public static Func<string, IImage?>? CustomIconProvider { get; set; }

    /// <summary>Raised when the theme or the set of custom icons changed: badges should redraw.</summary>
    public static event Action? AppearanceChanged;

    /// <summary>Tells every badge on screen to redraw (after custom icons were added or removed).</summary>
    public static void NotifyAppearanceChanged() => AppearanceChanged?.Invoke();

    // ── Drawing ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Draws the badge for a marker of <paramref name="markerType"/> whose icon is
    /// <paramref name="iconName"/>: a custom project icon of that name if there is one,
    /// else the built-in icon of that name, else the type's default.
    /// </summary>
    /// <param name="radius">Badge radius in device-independent pixels.</param>
    /// <param name="selected">Adds the yellow selection ring.</param>
    public static void Draw(DrawingContext context, Point center, double radius,
        string? markerType, string? iconName, bool selected = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (radius <= 0) return;

        if (TryGetCustomIcon(iconName) is { } image)
        {
            // A custom image is the whole badge (as in the exported tour): no disc.
            if (selected)
                context.DrawEllipse(null, SelectionPen, center, radius + 4, radius + 4);
            DrawFitted(context, image, center, radius);
            return;
        }

        Draw(context, center, radius, markerType, MarkerIconLibrary.Resolve(markerType, iconName), selected);
    }

    /// <summary>Draws a badge with a specific built-in icon.</summary>
    /// <param name="markerType">Serialised marker type ("info", "scene", …) — picks the colour.</param>
    /// <param name="theme">Icon set to draw with; null = the current <see cref="Theme"/>.</param>
    public static void Draw(DrawingContext context, Point center, double radius,
        string? markerType, MarkerIcon icon, bool selected = false, MarkerIconTheme? theme = null)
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
            DrawGlyph(context, icon, size, theme ?? s_theme);
    }

    private static IImage? TryGetCustomIcon(string? iconName)
    {
        if (string.IsNullOrWhiteSpace(iconName) || CustomIconProvider == null) return null;
        try { return CustomIconProvider(iconName.Trim()); }
        catch { return null; } // a broken image must never stop the canvas from drawing
    }

    // Scales the image to fit the badge's bounding square, keeping its aspect ratio.
    private static void DrawFitted(DrawingContext context, IImage image, Point center, double radius)
    {
        var source = image.Size;
        if (source.Width <= 0 || source.Height <= 0) return;
        var scale = Math.Min(radius * 2 / source.Width, radius * 2 / source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        context.DrawImage(image, new Rect(center.X - w / 2, center.Y - h / 2, w, h));
    }

    /// <summary>
    /// Draws the icon's white glyph into the square (0, 0, size, size).  Callers
    /// position it with a transform: SymbolImage scales to a destination rect but
    /// ignores the rect's offset, so it can only be drawn at the origin.
    /// </summary>
    private static void DrawGlyph(DrawingContext context, MarkerIcon icon, double size, MarkerIconTheme theme)
    {
        Geometry? geometry = null;
        if (theme == MarkerIconTheme.Material)
        {
            if (!s_materialPaths.TryGetValue(icon.Material, out geometry))
                s_materialPaths[icon.Material] = geometry =
                    StreamGeometry.Parse(MaterialIconDataProvider.GetData(icon.Material));
        }
        else if (icon.PathData is { Length: > 0 } data)
        {
            if (!s_paths.TryGetValue(icon.Name, out geometry))
                s_paths[icon.Name] = geometry = StreamGeometry.Parse(data);
        }

        if (geometry != null)
        {
            // Path data — ours and Material's — is authored on a 24-unit grid, like the
            // Fluent font's glyphs.
            using (context.PushTransform(Matrix.CreateScale(size / 24, size / 24)))
                context.DrawGeometry(Brushes.White, null, geometry);
            return;
        }

        context.DrawImage(GlyphFor(icon.Symbol), new Rect(0, 0, size, size));
    }

    // ── Export ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Renders the icon's glyph alone — white on transparent, square — as PNG bytes.
    /// The exported tour draws the coloured disc in CSS and layers this on top.
    /// </summary>
    /// <param name="theme">Icon set to render; null = the current <see cref="Theme"/>.</param>
    public static byte[] RenderGlyphPng(MarkerIcon icon, int pixelSize = 96, MarkerIconTheme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 8);

        using var target = new RenderTargetBitmap(new PixelSize(pixelSize, pixelSize), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
            DrawGlyph(context, icon, pixelSize, theme ?? s_theme);

        using var stream = new MemoryStream();
        target.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    /// <summary>
    /// Renders the glyph PNG for each named built-in icon.  Names that are not in the
    /// library are skipped (the exporter then draws a plain disc for them).
    /// </summary>
    public static Dictionary<string, byte[]> RenderGlyphPngs(
        IEnumerable<string> iconNames, int pixelSize = 96, MarkerIconTheme? theme = null)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in iconNames ?? [])
        {
            if (result.ContainsKey(name)) continue;
            if (MarkerIconLibrary.TryGet(name, out var icon))
                result[icon.Name] = RenderGlyphPng(icon, pixelSize, theme);
        }
        return result;
    }

    // ── Caches ────────────────────────────────────────────────────────────────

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
