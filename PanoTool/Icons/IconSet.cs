using System.IO.Compression;
using System.Text.Json;
using Avalonia.Media;
using Avalonia.Platform;

namespace Zenkei.Icons;

/// <summary>
/// One of the icon sets that ship with the editor (Fluent, Material, Tabler, Iconoir):
/// a few thousand icons, each a fragment of SVG on a square grid.
///
/// The data comes from <c>Assets/IconSets/&lt;id&gt;.json.gz</c>, which
/// <c>tools/iconsets/build_icon_sets.py</c> condenses from the Iconify bundle of the
/// set; see <c>Assets/IconSets/NOTICE.md</c> for authors and licences.
/// </summary>
public sealed class IconSet
{
    private readonly Dictionary<string, string> _icons;   // name → SVG body
    private readonly Dictionary<string, string> _aliases; // other name → name

    /// <summary>Short identifier: "fluent", "mdi", "tabler", "iconoir".</summary>
    public string Id { get; }
    /// <summary>The set's own name, e.g. "Tabler Icons".</summary>
    public string Name { get; }
    public string Version { get; }
    public string Author { get; }
    /// <summary>Licence identifier, e.g. "MIT".</summary>
    public string License { get; }
    /// <summary>Where the set lives (its repository).</summary>
    public string Url { get; }
    /// <summary>Icons are drawn on a Size × Size grid.</summary>
    public int Size { get; }

    /// <summary>Every icon name, sorted.  Alternative names (aliases) are not listed.</summary>
    public IReadOnlyList<string> Names { get; }

    private IconSet(string id, string name, string version, string author, string license, string url, int size,
        Dictionary<string, string> icons, Dictionary<string, string> aliases)
    {
        Id = id; Name = name; Version = version; Author = author; License = license; Url = url;
        Size     = size > 0 ? size : 24;
        _icons   = icons;
        _aliases = aliases;
        Names    = icons.Keys.OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Reads a set from the gzip-compressed JSON the build tool writes.</summary>
    public static IconSet Load(Stream compressed)
    {
        ArgumentNullException.ThrowIfNull(compressed);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var json = JsonDocument.Parse(gzip);
        var root = json.RootElement;

        static string Text(JsonElement parent, string key) =>
            parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

        static Dictionary<string, string> Map(JsonElement parent, string key)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (parent.TryGetProperty(key, out var element) && element.ValueKind == JsonValueKind.Object)
                foreach (var entry in element.EnumerateObject())
                    if (entry.Value.ValueKind == JsonValueKind.String)
                        map[entry.Name] = entry.Value.GetString() ?? "";
            return map;
        }

        var size = root.TryGetProperty("size", out var s) && s.TryGetInt32(out var n) ? n : 24;
        return new IconSet(Text(root, "id"), Text(root, "name"), Text(root, "version"), Text(root, "author"),
            Text(root, "license"), Text(root, "url"), size, Map(root, "icons"), Map(root, "aliases"));
    }

    /// <summary>The set's own name for <paramref name="name"/>: itself, the icon an alias stands for, or null.</summary>
    public string? Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        if (_icons.ContainsKey(name)) return name;
        return _aliases.TryGetValue(name, out var target) && _icons.ContainsKey(target) ? target : null;
    }

    public bool Contains(string? name) => Resolve(name) != null;

    /// <summary>The SVG markup of an icon (the inside of its &lt;svg&gt; element), or null if the set has no such icon.</summary>
    public string? Body(string? name) => Resolve(name) is { } resolved ? _icons[resolved] : null;

    /// <summary>
    /// The icon as a complete SVG document drawn in <paramref name="color"/> (the sets
    /// draw in "currentColor", which a stand-alone file has no way to set), or null if
    /// the set has no such icon.
    /// </summary>
    public string? Svg(string? name, string color = "#FFFFFF")
    {
        if (Resolve(name) is not { } resolved) return null;
        var body = _icons[resolved].Replace("currentColor", color, StringComparison.Ordinal);
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Size}\" height=\"{Size}\" viewBox=\"0 0 {Size} {Size}\">{body}</svg>";
    }

    /// <summary>
    /// The SVG file a project keeps for an icon taken from this set, or null if the set
    /// has no such icon.  The file credits its source in a comment.
    ///
    /// With no <paramref name="badgeColor"/> it is just the glyph, drawn in
    /// <paramref name="iconColor"/>, to go on the marker type's coloured disc.  With one,
    /// it is the complete badge — a disc of that colour with the glyph on it — and is
    /// marked so (<see cref="IconDrawing.WholeBadgeAttribute"/>) for the editor and the
    /// exporter, which then leave the marker type's disc out.
    /// </summary>
    /// <param name="iconColor">"#RRGGBB" for the glyph.</param>
    /// <param name="badgeColor">"#RRGGBB" for a disc of the icon's own, or null.</param>
    public string? ProjectSvg(string? name, string iconColor = "#FFFFFF", string? badgeColor = null)
    {
        if (Resolve(name) is not { } resolved) return null;
        var body   = _icons[resolved].Replace("currentColor", iconColor, StringComparison.Ordinal);
        var credit = $"<!-- {Name}: {resolved} ({License}) {Url} -->";
        var head   = $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Size}\" height=\"{Size}\" viewBox=\"0 0 {Size} {Size}\"";

        if (string.IsNullOrEmpty(badgeColor))
            return $"{head}>{credit}{body}</svg>";

        // The same proportions the editor uses for a built-in icon on its disc: the
        // glyph fills 64% of the badge, inside a slightly lighter rim.
        static string N(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        const double glyph = 0.64;
        var half   = Size / 2.0;
        var rim    = Size / 24.0 * 1.5;
        var offset = Size * (1 - glyph) / 2.0;
        return $"{head} {IconDrawing.WholeBadgeMarker}>{credit}"
             + $"<circle cx=\"{N(half)}\" cy=\"{N(half)}\" r=\"{N(half - rim / 2)}\" fill=\"{badgeColor}\" "
             + $"stroke=\"{Lighten(badgeColor)}\" stroke-width=\"{N(rim)}\"/>"
             + $"<g transform=\"translate({N(offset)} {N(offset)}) scale({N(glyph)})\">{body}</g></svg>";
    }

    /// <summary>A colour 45% of the way to white, for a badge's rim; the colour itself if it cannot be read.</summary>
    internal static string Lighten(string color)
    {
        if (!Color.TryParse(color, out var c)) return color;
        static byte Mix(byte v) => (byte)Math.Round(v + (255 - v) * 0.45);
        return $"#{Mix(c.R):X2}{Mix(c.G):X2}{Mix(c.B):X2}";
    }

    /// <summary>
    /// Icon names matching every word of <paramref name="query"/> (in the name or one of
    /// its alternative names), best matches first: exact, then names starting with the
    /// query, then the rest alphabetically.  An empty query lists everything.
    /// </summary>
    public IReadOnlyList<string> Search(string? query)
    {
        var words = (query ?? "").ToLowerInvariant()
            .Split([' ', '-', '_', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return Names;

        bool Matches(string candidate) => words.All(w => candidate.Contains(w, StringComparison.Ordinal));

        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in Names)
            if (Matches(name)) found.Add(name);
        foreach (var (alias, target) in _aliases)
            if (Matches(alias)) found.Add(target);

        var joined = string.Join('-', words);
        int Rank(string name) => name == joined ? 0 : name.StartsWith(joined, StringComparison.Ordinal) ? 1 : 2;
        return found.OrderBy(Rank).ThenBy(n => n.Length).ThenBy(n => n, StringComparer.Ordinal).ToArray();
    }
}

/// <summary>
/// The icon sets that ship with the editor, loaded on first use, and the images drawn
/// from them.  UI thread only (the images are Avalonia objects).
/// </summary>
public static class IconSets
{
    /// <summary>Every set, in the order the UI offers them (the same order as <see cref="MarkerIconTheme"/>).</summary>
    public static IReadOnlyList<MarkerIconTheme> Themes { get; } =
        [MarkerIconTheme.Fluent, MarkerIconTheme.Material, MarkerIconTheme.Tabler, MarkerIconTheme.Iconoir];

    private static readonly Dictionary<MarkerIconTheme, IconSet> s_sets = [];
    private static readonly Dictionary<(MarkerIconTheme, string), IImage?> s_images = [];

    /// <summary>File name (without extension) of a theme's data under Assets/IconSets.</summary>
    public static string IdOf(MarkerIconTheme theme) => theme switch
    {
        MarkerIconTheme.Material => "mdi",
        MarkerIconTheme.Tabler   => "tabler",
        MarkerIconTheme.Iconoir  => "iconoir",
        _                        => "fluent",
    };

    /// <summary>The icon set a theme draws with.  Loading one takes a moment the first time.</summary>
    public static IconSet For(MarkerIconTheme theme)
    {
        if (s_sets.TryGetValue(theme, out var set)) return set;
        using var stream = AssetLoader.Open(new Uri($"avares://zenkei/Assets/IconSets/{IdOf(theme)}.json.gz"));
        return s_sets[theme] = IconSet.Load(stream);
    }

    /// <summary>
    /// The icon called <paramref name="name"/> in a theme's set as a white image, or
    /// null if there is none (or it cannot be drawn).  Images are cached.
    /// </summary>
    public static IImage? WhiteImage(MarkerIconTheme theme, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var key = (theme, name);
        if (s_images.TryGetValue(key, out var cached)) return cached;

        IImage? image = null;
        try
        {
            var set = For(theme);
            image = IconDrawing.FromBody(set.Body(name), set.Size, Colors.White);
        }
        catch
        {
            image = null; // a drawing that cannot be read: the caller falls back
        }
        return s_images[key] = image;
    }
}
