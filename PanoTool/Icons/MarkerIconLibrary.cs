using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Media;
using FluentIcons.Common;
using Zenkei.Models.Markers;
using MaterialKind = Material.Icons.MaterialIconKind;

namespace Zenkei.Icons;

/// <summary>
/// The drawing style of the built-in marker icons.  A tour picks one (Project Settings);
/// every icon exists in every theme, so switching never loses an icon choice.
/// </summary>
public enum MarkerIconTheme
{
    /// <summary>Microsoft Fluent System Icons (the default).</summary>
    [Description("Fluent")]   Fluent,
    /// <summary>Material Design Icons.</summary>
    [Description("Material")] Material,
}

/// <summary>
/// One built-in marker icon.
/// </summary>
/// <param name="Name">Stable identifier written to the project file (<c>marker: door</c>). Never rename.</param>
/// <param name="DisplayName">Label shown in the icon picker.</param>
/// <param name="Symbol">Fluent System Icons glyph that draws it in the Fluent theme.</param>
/// <param name="Material">Material Design icon that draws it in the Material theme.</param>
public sealed record MarkerIcon(string Name, string DisplayName, Symbol Symbol, MaterialKind Material)
{
    /// <summary>
    /// Optional SVG path data on a 24×24 grid, drawn (filled white) instead of the Fluent
    /// font glyph.  For shapes the icon font only offers inside their own circle, which
    /// reads as a blob once it is placed on a round badge.
    /// </summary>
    public string? PathData { get; init; }
}

/// <summary>
/// The built-in set of marker icons, plus the per-marker-type defaults and colours.
///
/// A marker's <see cref="MarkerBase.Marker"/> property holds an icon <see cref="MarkerIcon.Name"/>
/// (or the name of a custom icon imported into the project); when it is empty or names
/// something unknown, the default for the marker's type is used.  The same resolution
/// feeds the editor canvas, the Explorer tree, the icon picker and the exported tour,
/// so they always agree.
/// </summary>
public static class MarkerIconLibrary
{
    // A plain lower-case "i": dot plus rounded stem.  Fluent's Info symbol is an "i"
    // in a circle; nested in the badge's own disc it turned into a white dot at tree size.
    private const string InfoGlyph =
        "M12,3.6 A2,2 0 1 1 12,7.6 A2,2 0 1 1 12,3.6 Z " +
        "M10.2,10.6 A1,1 0 0 1 11.2,9.6 H12.8 A1,1 0 0 1 13.8,10.6 " +
        "V19.4 A1,1 0 0 1 12.8,20.4 H11.2 A1,1 0 0 1 10.2,19.4 Z";

    /// <summary>Serialised marker types, in the order the UI lists them.</summary>
    public static IReadOnlyList<string> MarkerTypes { get; } = ["info", "scene", "link", "attachment"];

    /// <summary>All built-in icons in picker order (grouped: information, navigation, links).</summary>
    public static IReadOnlyList<MarkerIcon> All { get; } =
    [
        // ── Information / points of interest ──
        new("info",       "Info",        Symbol.Info,          MaterialKind.InformationVariant) { PathData = InfoGlyph },
        new("question",   "Question",    Symbol.Question,      MaterialKind.Help),
        new("important",  "Important",   Symbol.Important,     MaterialKind.ExclamationThick),
        new("warning",    "Warning",     Symbol.Warning,       MaterialKind.Alert),
        new("tip",        "Tip",         Symbol.Lightbulb,     MaterialKind.Lightbulb),
        new("star",       "Star",        Symbol.Star,          MaterialKind.Star),
        new("heart",      "Heart",       Symbol.Heart,         MaterialKind.Heart),
        new("flag",       "Flag",        Symbol.Flag,          MaterialKind.Flag),
        new("pin",        "Pin",         Symbol.Location,      MaterialKind.MapMarker),
        new("look",       "Look",        Symbol.Eye,           MaterialKind.Eye),
        new("detail",     "Detail",      Symbol.Search,        MaterialKind.Magnify),
        new("comment",    "Comment",     Symbol.Chat,          MaterialKind.Comment),
        new("read",       "Read More",   Symbol.BookOpen,      MaterialKind.BookOpenVariant),
        new("document",   "Document",    Symbol.Document,      MaterialKind.FileDocument),
        new("photo",      "Photo",       Symbol.Camera,        MaterialKind.Camera),
        new("image",      "Image",       Symbol.Image,         MaterialKind.Image),
        new("video",      "Video",       Symbol.Video,         MaterialKind.Video),
        new("play",       "Play",        Symbol.Play,          MaterialKind.Play),
        new("audio",      "Audio",       Symbol.Speaker2,      MaterialKind.VolumeHigh),
        new("person",     "Person",      Symbol.Person,        MaterialKind.Account),
        new("people",     "People",      Symbol.People,        MaterialKind.AccountGroup),
        new("shop",       "Shop",        Symbol.Cart,          MaterialKind.Cart),
        new("food",       "Food",        Symbol.Food,          MaterialKind.SilverwareForkKnife),
        new("bed",        "Bed",         Symbol.Bed,           MaterialKind.Bed),
        new("restroom",   "Restroom",    Symbol.Toilet,        MaterialKind.Toilet),
        new("time",       "Time",        Symbol.Clock,         MaterialKind.Clock),
        new("calendar",   "Calendar",    Symbol.Calendar,      MaterialKind.Calendar),

        // ── Navigation between scenes ──
        new("arrow-up",         "Arrow Up",         Symbol.ArrowUp,        MaterialKind.ArrowUp),
        new("arrow-down",       "Arrow Down",       Symbol.ArrowDown,      MaterialKind.ArrowDown),
        new("arrow-left",       "Arrow Left",       Symbol.ArrowLeft,      MaterialKind.ArrowLeft),
        new("arrow-right",      "Arrow Right",      Symbol.ArrowRight,     MaterialKind.ArrowRight),
        new("arrow-up-left",    "Arrow Up-Left",    Symbol.ArrowUpLeft,    MaterialKind.ArrowTopLeft),
        new("arrow-up-right",   "Arrow Up-Right",   Symbol.ArrowUpRight,   MaterialKind.ArrowTopRight),
        new("arrow-down-left",  "Arrow Down-Left",  Symbol.ArrowDownLeft,  MaterialKind.ArrowBottomLeft),
        new("arrow-down-right", "Arrow Down-Right", Symbol.ArrowDownRight, MaterialKind.ArrowBottomRight),
        new("door",       "Door",        Symbol.Door,             MaterialKind.Door),
        new("enter",      "Enter",       Symbol.DoorArrowRight,   MaterialKind.Login),
        new("exit",       "Exit",        Symbol.ArrowExit,        MaterialKind.ExitToApp),
        new("stairs",     "Stairs",      Symbol.Steps,            MaterialKind.Stairs),
        new("elevator",   "Elevator",    Symbol.Elevator,         MaterialKind.Elevator),
        new("walk",       "Walk",        Symbol.PersonWalking,    MaterialKind.Walk),
        new("home",       "Home",        Symbol.Home,             MaterialKind.Home),
        new("building",   "Building",    Symbol.Building,         MaterialKind.OfficeBuilding),
        new("map",        "Map",         Symbol.Map,              MaterialKind.Map),
        new("compass",    "Compass",     Symbol.CompassNorthwest, MaterialKind.Compass),
        new("target",     "Target",      Symbol.Target,           MaterialKind.Target),
        new("car",        "Car",         Symbol.VehicleCar,       MaterialKind.Car),

        // ── External links and files ──
        new("link",       "Link",        Symbol.Link,          MaterialKind.LinkVariant),
        new("open",       "Open",        Symbol.Open,          MaterialKind.OpenInNew),
        new("website",    "Website",     Symbol.Globe,         MaterialKind.Web),
        new("email",      "Email",       Symbol.Mail,          MaterialKind.Email),
        new("phone",      "Phone",       Symbol.Call,          MaterialKind.Phone),
        new("download",   "Download",    Symbol.ArrowDownload, MaterialKind.Download),
        new("attachment", "Attachment",  Symbol.Attach,        MaterialKind.Paperclip),
    ];

    // Case-insensitive: names are typed by hand in legacy .yml projects.
    private static readonly Dictionary<string, MarkerIcon> s_byName =
        All.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Icon used when a marker of <paramref name="markerType"/> names none of its own.</summary>
    public static MarkerIcon DefaultFor(string? markerType) => markerType switch
    {
        "scene"      => s_byName["arrow-up"],
        "link"       => s_byName["link"],
        "attachment" => s_byName["attachment"],
        _            => s_byName["info"],
    };

    /// <summary>Looks up a built-in icon by name; false for null, empty or unknown names.</summary>
    public static bool TryGet(string? name, [NotNullWhen(true)] out MarkerIcon? icon)
    {
        icon = null;
        return !string.IsNullOrWhiteSpace(name) && s_byName.TryGetValue(name.Trim(), out icon);
    }

    /// <summary>The built-in icon to draw for a marker of the given type and (optional) icon name.</summary>
    public static MarkerIcon Resolve(string? markerType, string? iconName) =>
        TryGet(iconName, out var icon) ? icon : DefaultFor(markerType);

    /// <inheritdoc cref="Resolve(string?, string?)"/>
    public static MarkerIcon Resolve(MarkerBase marker)
    {
        ArgumentNullException.ThrowIfNull(marker);
        return Resolve(marker.Type, marker.Marker);
    }

    /// <summary>
    /// Badge colours per marker type: the fill tells the kinds apart at a glance
    /// (grey = info, green = scene link, blue = web link, purple = attachment) whatever
    /// icon is chosen.
    /// </summary>
    public static (Color Fill, Color Border) ColorsFor(string? markerType) => markerType switch
    {
        "attachment" => (Color.FromRgb(130, 80, 200),  Color.FromRgb(185, 150, 240)),
        "link"       => (Color.FromRgb(30, 100, 220),  Color.FromRgb(100, 160, 255)),
        "scene"      => (Color.FromRgb(30, 160, 60),   Color.FromRgb(80, 200, 100)),
        _            => (Color.FromRgb(120, 120, 120), Color.FromRgb(200, 200, 200)),
    };

    /// <summary>Parses a theme name from a project file; unknown or missing names give Fluent.</summary>
    public static MarkerIconTheme ParseTheme(string? name) =>
        Enum.TryParse<MarkerIconTheme>(name?.Trim(), ignoreCase: true, out var theme) && Enum.IsDefined(theme)
            ? theme
            : MarkerIconTheme.Fluent;
}
