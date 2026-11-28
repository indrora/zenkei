using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Media;
using Zenkei.Models.Markers;

namespace Zenkei.Icons;

/// <summary>
/// The drawing style of the built-in marker icons.  A tour picks one (Project Settings);
/// every icon exists in every theme, so switching never loses an icon choice.
/// </summary>
public enum MarkerIconTheme
{
    /// <summary>Microsoft Fluent System Icons (the default): filled shapes.</summary>
    Fluent,
    /// <summary>Material Design Icons: filled shapes.</summary>
    Material,
    /// <summary>Tabler Icons: line drawings with round ends.</summary>
    Tabler,
    /// <summary>Iconoir: fine line drawings.</summary>
    Iconoir,
}

/// <summary>
/// One built-in marker icon.
/// </summary>
/// <param name="Name">Stable identifier written to the project file (<c>marker: door</c>). Never rename.</param>
/// <param name="Label">Entry in Strings.resx with the label shown in the icon picker; see <see cref="DisplayName"/>.</param>
/// <param name="Fluent">Fluent System Icons name, without the "-24-filled" every one of them ends in.</param>
/// <param name="Material">Material Design Icons name.</param>
/// <param name="Tabler">Tabler Icons name.</param>
/// <param name="Iconoir">Iconoir name.</param>
public sealed record MarkerIcon(string Name, RentADeveloper.ResXLocalization.ResourceKey Label, string Fluent, string Material, string Tabler, string Iconoir)
{
    /// <summary>Label shown in the icon picker, in the user's language.</summary>
    public string DisplayName => string.IsNullOrEmpty(Label.Name) ? Name : T(Label);

    /// <summary>
    /// Optional SVG path data on a 24×24 grid, drawn (filled white) instead of the Fluent
    /// icon.  For shapes Fluent only offers inside their own circle, which reads as a
    /// blob once it is placed on a round badge.
    /// </summary>
    public string? PathData { get; init; }

    /// <summary>What this icon is called in <paramref name="theme"/>'s icon set (see <see cref="IconSets"/>).</summary>
    public string NameIn(MarkerIconTheme theme) => theme switch
    {
        MarkerIconTheme.Material => Material,
        MarkerIconTheme.Tabler   => Tabler,
        MarkerIconTheme.Iconoir  => Iconoir,
        // Filled: outlines get too thin to read at badge size on top of a photo.
        _                        => Fluent + "-24-filled",
    };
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

    /// <summary>
    /// All built-in icons in picker order (grouped: information, navigation, links).
    /// After the name and label come what the icon is called in each set: Fluent,
    /// Material, Tabler, Iconoir.  Where a set has no such picture the nearest idea is
    /// used (Iconoir has no stairs: an arrow going along and up).
    /// </summary>
    public static IReadOnlyList<MarkerIcon> All { get; } =
    [
        // ── Information / points of interest ──
        new("info",             S.Icon_Info,             "info",              "information-variant",   "info-circle",      "info-circle") { PathData = InfoGlyph },
        new("question",         S.Icon_Question,         "question",          "help",                  "question-mark",    "question-mark"),
        new("important",        S.Icon_Important,        "important",         "exclamation-thick",     "exclamation-mark", "warning-circle"),
        new("warning",          S.Icon_Warning,          "warning",           "alert",                 "alert-triangle",   "warning-triangle"),
        new("tip",              S.Icon_Tip,              "lightbulb",         "lightbulb",             "bulb",             "light-bulb"),
        new("star",             S.Icon_Star,             "star",              "star",                  "star",             "star"),
        new("heart",            S.Icon_Heart,            "heart",             "heart",                 "heart",            "heart"),
        new("flag",             S.Icon_Flag,             "flag",              "flag",                  "flag",             "white-flag"),
        new("pin",              S.Icon_Pin,              "location",          "map-marker",            "map-pin",          "map-pin"),
        new("look",             S.Icon_Look,             "eye",               "eye",                   "eye",              "eye"),
        new("detail",           S.Icon_Detail,           "search",            "magnify",               "search",           "search"),
        new("comment",          S.Icon_Comment,          "chat",              "comment",               "message",          "chat-bubble"),
        new("read",             S.Icon_ReadMore,        "book-open",         "book-open-variant",     "book",             "book"),
        new("document",         S.Icon_Document,         "document",          "file-document",         "file-text",        "page"),
        new("photo",            S.Icon_Photo,            "camera",            "camera",                "camera",           "camera"),
        new("image",            S.Icon_Image,            "image",             "image",                 "photo",            "media-image"),
        new("video",            S.Icon_Video,            "video",             "video",                 "video",            "video-camera"),
        new("play",             S.Icon_Play,             "play",              "play",                  "player-play",      "play"),
        new("audio",            S.Icon_Audio,            "speaker-2",         "volume-high",           "volume",           "sound-high"),
        new("person",           S.Icon_Person,           "person",            "account",               "user",             "user"),
        new("people",           S.Icon_People,           "people",            "account-group",         "users",            "group"),
        new("shop",             S.Icon_Shop,             "cart",              "cart",                  "shopping-cart",    "cart"),
        new("food",             S.Icon_Food,             "food",              "silverware-fork-knife", "tools-kitchen-2",  "cutlery"),
        new("bed",              S.Icon_Bed,              "bed",               "bed",                   "bed",              "bed"),
        new("restroom",         S.Icon_Restroom,         "toilet",            "toilet",                "toilet-paper",     "bathroom"),
        new("time",             S.Icon_Time,             "clock",             "clock",                 "clock",            "clock"),
        new("calendar",         S.Icon_Calendar,         "calendar",          "calendar",              "calendar",         "calendar"),

        // ── Navigation between scenes ──
        new("arrow-up",         S.Icon_ArrowUp,         "arrow-up",          "arrow-up",              "arrow-up",         "arrow-up"),
        new("arrow-down",       S.Icon_ArrowDown,       "arrow-down",        "arrow-down",            "arrow-down",       "arrow-down"),
        new("arrow-left",       S.Icon_ArrowLeft,       "arrow-left",        "arrow-left",            "arrow-left",       "arrow-left"),
        new("arrow-right",      S.Icon_ArrowRight,      "arrow-right",       "arrow-right",           "arrow-right",      "arrow-right"),
        new("arrow-up-left",    S.Icon_ArrowUpLeft,    "arrow-up-left",     "arrow-top-left",        "arrow-up-left",    "arrow-up-left"),
        new("arrow-up-right",   S.Icon_ArrowUpRight,   "arrow-up-right",    "arrow-top-right",       "arrow-up-right",   "arrow-up-right"),
        new("arrow-down-left",  S.Icon_ArrowDownLeft,  "arrow-down-left",   "arrow-bottom-left",     "arrow-down-left",  "arrow-down-left"),
        new("arrow-down-right", S.Icon_ArrowDownRight, "arrow-down-right",  "arrow-bottom-right",    "arrow-down-right", "arrow-down-right"),
        new("door",             S.Icon_Door,             "door",              "door",                  "door",             "closet"),
        new("enter",            S.Icon_Enter,            "door-arrow-right",  "login",                 "door-enter",       "log-in"),
        new("exit",             S.Icon_Exit,             "arrow-exit",        "exit-to-app",           "door-exit",        "log-out"),
        new("stairs",           S.Icon_Stairs,           "steps",             "stairs",                "stairs",           "long-arrow-right-up"),
        new("elevator",         S.Icon_Elevator,         "elevator",          "elevator",              "elevator",         "elevator"),
        new("walk",             S.Icon_Walk,             "person-walking",    "walk",                  "walk",             "walking"),
        new("home",             S.Icon_Home,             "home",              "home",                  "home",             "home"),
        new("building",         S.Icon_Building,         "building",          "office-building",       "building",         "building"),
        new("map",              S.Icon_Map,              "map",               "map",                   "map",              "map"),
        new("compass",          S.Icon_Compass,          "compass-northwest", "compass",               "compass",          "compass"),
        new("target",           S.Icon_Target,           "target",            "target",                "target",           "position"),
        new("car",              S.Icon_Car,              "vehicle-car",       "car",                   "car",              "car"),

        // ── External links and files ──
        new("link",             S.Icon_Link,             "link",              "link-variant",          "link",             "link"),
        new("open",             S.Icon_Open,             "open",              "open-in-new",           "external-link",    "open-new-window"),
        new("website",          S.Icon_Website,          "globe",             "web",                   "world",            "globe"),
        new("email",            S.Icon_Email,            "mail",              "email",                 "mail",             "mail"),
        new("phone",            S.Icon_Phone,            "call",              "phone",                 "phone",            "phone"),
        new("download",         S.Icon_Download,         "arrow-download",    "download",              "download",         "download"),
        new("attachment",       S.Icon_Attachment,       "attach",            "paperclip",             "paperclip",        "attachment"),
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
