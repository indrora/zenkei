using System.Diagnostics.CodeAnalysis;
using Avalonia.Media;
using FluentIcons.Common;
using Zenkei.Models.Markers;

namespace Zenkei.Icons;

/// <summary>
/// One built-in marker icon.
/// </summary>
/// <param name="Name">Stable identifier written to the project file (<c>marker: door</c>). Never rename.</param>
/// <param name="DisplayName">Label shown in the icon picker.</param>
/// <param name="Symbol">Fluent System Icons glyph that draws it.</param>
public sealed record MarkerIcon(string Name, string DisplayName, Symbol Symbol);

/// <summary>
/// The built-in set of marker icons, plus the per-marker-type defaults and colours.
///
/// A marker's <see cref="MarkerBase.Marker"/> property holds an icon <see cref="MarkerIcon.Name"/>;
/// when it is empty (or names something unknown) the default for the marker's type is
/// used.  The same resolution feeds the editor canvas, the Explorer tree, the icon
/// picker and the exported tour, so they always agree.
/// </summary>
public static class MarkerIconLibrary
{
    /// <summary>All built-in icons in picker order (grouped: information, navigation, links).</summary>
    public static IReadOnlyList<MarkerIcon> All { get; } =
    [
        // ── Information / points of interest ──
        new("info",       "Info",        Symbol.Info),
        new("question",   "Question",    Symbol.Question),
        new("important",  "Important",   Symbol.Important),
        new("warning",    "Warning",     Symbol.Warning),
        new("tip",        "Tip",         Symbol.Lightbulb),
        new("star",       "Star",        Symbol.Star),
        new("heart",      "Heart",       Symbol.Heart),
        new("flag",       "Flag",        Symbol.Flag),
        new("pin",        "Pin",         Symbol.Location),
        new("look",       "Look",        Symbol.Eye),
        new("detail",     "Detail",      Symbol.Search),
        new("comment",    "Comment",     Symbol.Chat),
        new("read",       "Read More",   Symbol.BookOpen),
        new("document",   "Document",    Symbol.Document),
        new("photo",      "Photo",       Symbol.Camera),
        new("image",      "Image",       Symbol.Image),
        new("video",      "Video",       Symbol.Video),
        new("play",       "Play",        Symbol.Play),
        new("audio",      "Audio",       Symbol.Speaker2),
        new("person",     "Person",      Symbol.Person),
        new("people",     "People",      Symbol.People),
        new("shop",       "Shop",        Symbol.Cart),
        new("food",       "Food",        Symbol.Food),
        new("bed",        "Bed",         Symbol.Bed),
        new("restroom",   "Restroom",    Symbol.Toilet),
        new("time",       "Time",        Symbol.Clock),
        new("calendar",   "Calendar",    Symbol.Calendar),

        // ── Navigation between scenes ──
        new("arrow-up",         "Arrow Up",         Symbol.ArrowUp),
        new("arrow-down",       "Arrow Down",       Symbol.ArrowDown),
        new("arrow-left",       "Arrow Left",       Symbol.ArrowLeft),
        new("arrow-right",      "Arrow Right",      Symbol.ArrowRight),
        new("arrow-up-left",    "Arrow Up-Left",    Symbol.ArrowUpLeft),
        new("arrow-up-right",   "Arrow Up-Right",   Symbol.ArrowUpRight),
        new("arrow-down-left",  "Arrow Down-Left",  Symbol.ArrowDownLeft),
        new("arrow-down-right", "Arrow Down-Right", Symbol.ArrowDownRight),
        new("door",       "Door",        Symbol.Door),
        new("enter",      "Enter",       Symbol.DoorArrowRight),
        new("exit",       "Exit",        Symbol.ArrowExit),
        new("stairs",     "Stairs",      Symbol.Steps),
        new("elevator",   "Elevator",    Symbol.Elevator),
        new("walk",       "Walk",        Symbol.PersonWalking),
        new("home",       "Home",        Symbol.Home),
        new("building",   "Building",    Symbol.Building),
        new("map",        "Map",         Symbol.Map),
        new("compass",    "Compass",     Symbol.CompassNorthwest),
        new("target",     "Target",      Symbol.Target),
        new("car",        "Car",         Symbol.VehicleCar),

        // ── External links ──
        new("link",       "Link",        Symbol.Link),
        new("open",       "Open",        Symbol.Open),
        new("website",    "Website",     Symbol.Globe),
        new("email",      "Email",       Symbol.Mail),
        new("phone",      "Phone",       Symbol.Call),
        new("download",   "Download",    Symbol.ArrowDownload),
    ];

    // Case-insensitive: names are typed by hand in legacy .yml projects.
    private static readonly Dictionary<string, MarkerIcon> s_byName =
        All.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Icon used when a marker of <paramref name="markerType"/> names none of its own.</summary>
    public static MarkerIcon DefaultFor(string? markerType) => markerType switch
    {
        "scene" => s_byName["arrow-up"],
        "link"  => s_byName["link"],
        _       => s_byName["info"],
    };

    /// <summary>Looks up a built-in icon by name; false for null, empty or unknown names.</summary>
    public static bool TryGet(string? name, [NotNullWhen(true)] out MarkerIcon? icon)
    {
        icon = null;
        return !string.IsNullOrWhiteSpace(name) && s_byName.TryGetValue(name.Trim(), out icon);
    }

    /// <summary>The icon to draw for a marker of the given type and (optional) icon name.</summary>
    public static MarkerIcon Resolve(string? markerType, string? iconName) =>
        TryGet(iconName, out var icon) ? icon : DefaultFor(markerType);

    /// <inheritdoc cref="Resolve(string?, string?)"/>
    public static MarkerIcon Resolve(MarkerBase marker)
    {
        ArgumentNullException.ThrowIfNull(marker);
        return Resolve(marker.Type, marker.Marker);
    }

    /// <summary>
    /// Badge colours per marker type: the fill tells the three kinds apart at a glance
    /// (grey = info, green = scene link, blue = web link) whatever icon is chosen.
    /// </summary>
    public static (Color Fill, Color Border) ColorsFor(string? markerType) => markerType switch
    {
        "link"  => (Color.FromRgb(30, 100, 220),  Color.FromRgb(100, 160, 255)),
        "scene" => (Color.FromRgb(30, 160, 60),   Color.FromRgb(80, 200, 100)),
        _       => (Color.FromRgb(120, 120, 120), Color.FromRgb(200, 200, 200)),
    };
}
