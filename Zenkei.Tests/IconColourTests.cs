using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Colours for icons taken from an icon set: the glyph's own colour, and optionally a
/// badge colour of its own instead of the marker type's.
/// </summary>
public class IconColourTests : IDisposable
{
    public void Dispose() => MarkerIconRenderer.Theme = MarkerIconTheme.Fluent;

    private static async Task<(MainWindowViewModel Vm, Scene Scene)> EditorAsync()
    {
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]),
        };
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        return (vm, vm.Document.Scenes["pano_sunset"]);
    }

    /// <summary>Draws a marker badge 64 px across and returns its pixels.</summary>
    private static SKBitmap RenderBadge(string markerType, string iconName)
    {
        using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(64, 64), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
            MarkerIconRenderer.Draw(context, new Point(32, 32), 24, markerType, iconName);
        using var stream = new MemoryStream();
        target.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return SKBitmap.Decode(stream.ToArray());
    }

    private static int Count(SKBitmap bitmap, Func<SKColor, bool> match)
    {
        var n = 0;
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
                if (match(bitmap.GetPixel(x, y))) n++;
        return n;
    }

    private static bool Near(SKColor c, byte r, byte g, byte b, int tolerance = 24) =>
        c.Alpha > 200 && Math.Abs(c.Red - r) <= tolerance && Math.Abs(c.Green - g) <= tolerance && Math.Abs(c.Blue - b) <= tolerance;

    // ── Drawing ───────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void IconDrawing_KeepsColoursWrittenInTheSvg_AndUsesItsOwnForTheRest()
    {
        // A red square (colour spelled out) beside a square in "currentColor".
        var drawing = IconDrawing.FromDocument(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\">"
            + "<rect x=\"0\" y=\"0\" width=\"12\" height=\"24\" fill=\"#FF0000\"/>"
            + "<rect x=\"12\" y=\"0\" width=\"12\" height=\"24\" fill=\"currentColor\"/></svg>",
            Colors.Lime);
        Assert.NotNull(drawing);
        Assert.False(drawing.IsWholeBadge);

        using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(48, 48), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
            context.DrawImage(drawing, new Rect(0, 0, 48, 48));
        using var stream = new MemoryStream();
        target.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        using var bitmap = SKBitmap.Decode(stream.ToArray());

        Assert.True(Near(bitmap.GetPixel(10, 24), 255, 0, 0), "the left half should be the red written in the file");
        Assert.True(Near(bitmap.GetPixel(38, 24), 0, 255, 0), "the right half should take the drawing's own colour");

        // The root attribute is what marks a saved icon as a complete badge.
        var badge = IconDrawing.FromDocument(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" data-zk-badge=\"full\"><circle cx=\"12\" cy=\"12\" r=\"11\" fill=\"#123456\"/></svg>",
            Colors.White);
        Assert.True(badge!.IsWholeBadge);
    }

    [AvaloniaFact]
    public void ProjectSvg_IsAGlyph_OrAWholeBadgeWhenGivenABadgeColour()
    {
        var tabler = IconSets.For(MarkerIconTheme.Tabler);

        var glyph = tabler.ProjectSvg("anchor", "#FFC800")!;
        Assert.Contains("#FFC800", glyph);
        Assert.DoesNotContain("currentColor", glyph);
        Assert.DoesNotContain(IconDrawing.WholeBadgeAttribute, glyph);
        Assert.Contains("<!-- Tabler Icons: anchor (MIT)", glyph);

        var badge = tabler.ProjectSvg("anchor", "#FFFFFF", "#E53935")!;
        Assert.Contains(IconDrawing.WholeBadgeMarker, badge);
        Assert.Contains("<circle cx=\"12\" cy=\"12\"", badge);
        Assert.Contains("fill=\"#E53935\"", badge);
        Assert.Contains("scale(0.64)", badge); // the glyph sits inside the disc as a built-in one does
        Assert.True(IconDrawing.FromDocument(badge, Colors.White)!.IsWholeBadge);

        Assert.Null(tabler.ProjectSvg("no-such-icon-anywhere"));
        Assert.Equal("#739FEC", IconSet.Lighten("#0050DC")); // the rim: 45% of the way to white
        Assert.Equal("nonsense", IconSet.Lighten("nonsense"));
    }

    // ── In a project ──────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task AColouredGlyph_KeepsTheMarkerTypesDisc()
    {
        var (vm, _) = await EditorAsync();
        var name = vm.AddIconFromSet(MarkerIconTheme.Material, "anchor", iconColor: "#ffc800");

        Assert.Equal("mdi-anchor", name);
        var svg = Encoding.UTF8.GetString(vm.Document.Store!.GetImageBytes("icons/mdi-anchor.svg")!);
        Assert.Contains("#FFC800", svg); // stored normalised
        Assert.DoesNotContain(IconDrawing.WholeBadgeAttribute, svg);
        Assert.False(Assert.IsType<IconDrawing>(MarkerIconRenderer.CustomIconProvider!("mdi-anchor")).IsWholeBadge);

        // On a scene link: the green disc is still there, with yellow ink on it and no white.
        using var bitmap = RenderBadge("scene", "mdi-anchor");
        var (fill, _) = MarkerIconLibrary.ColorsFor("scene");
        Assert.True(Count(bitmap, c => Near(c, fill.R, fill.G, fill.B)) > 400, "the marker type's disc should show");
        Assert.True(Count(bitmap, c => Near(c, 0xFF, 0xC8, 0x00)) > 40, "the glyph should be yellow");
        Assert.Equal(0, Count(bitmap, c => c.Red > 235 && c.Green > 235 && c.Blue > 235));
    }

    [AvaloniaFact]
    public async Task AnIconWithItsOwnBadgeColour_IsTheWholeBadge_WhateverTheMarkerType()
    {
        var (vm, _) = await EditorAsync();
        var name = vm.AddIconFromSet(MarkerIconTheme.Tabler, "anchor", iconColor: "#FFFFFF", badgeColor: "#e53935");

        Assert.Equal("tabler-anchor", name);
        Assert.True(Assert.IsType<IconDrawing>(MarkerIconRenderer.CustomIconProvider!("tabler-anchor")).IsWholeBadge);

        // On a scene link: red, not the scene-link green; with the white glyph on it.
        using var bitmap = RenderBadge("scene", "tabler-anchor");
        var (fill, _) = MarkerIconLibrary.ColorsFor("scene");
        Assert.True(Count(bitmap, c => Near(c, 0xE5, 0x39, 0x35)) > 400, "the badge should be the chosen red");
        Assert.Equal(0, Count(bitmap, c => Near(c, fill.R, fill.G, fill.B, 12)));
        Assert.True(Count(bitmap, c => c.Red > 235 && c.Green > 235 && c.Blue > 235) > 30, "the glyph should be white");
    }

    [AvaloniaFact]
    public async Task UnreadableColours_FallBackToWhiteOnTheMarkerTypesDisc()
    {
        var (vm, _) = await EditorAsync();
        vm.AddIconFromSet(MarkerIconTheme.Tabler, "anchor", iconColor: "nonsense", badgeColor: "also nonsense");

        var svg = Encoding.UTF8.GetString(vm.Document.Store!.GetImageBytes("icons/tabler-anchor.svg")!);
        Assert.Contains("#FFFFFF", svg);
        Assert.DoesNotContain(IconDrawing.WholeBadgeAttribute, svg);
    }

    [AvaloniaFact]
    public async Task Export_TreatsABadgeColouredIconAsTheWholeHotspot_AndAColouredGlyphAsAGlyph()
    {
        var (vm, scene) = await EditorAsync();
        var a = new InfoMarker { Text = "a", Coords = new YawPitch(0, 1.5) };
        var b = new InfoMarker { Text = "b", Coords = new YawPitch(0.5, 1.5) };
        scene.Markers.Add(a);
        scene.Markers.Add(b);
        vm.AddIconFromSet(MarkerIconTheme.Tabler, "anchor", a, iconColor: "#FFC800");
        vm.AddIconFromSet(MarkerIconTheme.Tabler, "flag", b, badgeColor: "#E53935");
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        Assert.Null(await vm.ExportToAsync(outDir));

        var html = File.ReadAllText(Path.Combine(outDir, "index.html"));
        // Glyph: just the picture, on the type's disc.
        Assert.Contains(".zk-custom-tabler-anchor { background-image: url('icons/tabler-anchor.svg'); }", html);
        // Whole badge: fills the hotspot, and the type's disc and border are switched off.
        var rule = html[html.IndexOf(".zk-custom-tabler-flag {", StringComparison.Ordinal)..];
        rule = rule[..(rule.IndexOf('}') + 1)];
        Assert.Contains("background-size: cover", rule);
        Assert.Contains("background-color: transparent", rule);
        Assert.Contains("border: none", rule);
        Assert.Contains(IconDrawing.WholeBadgeMarker, File.ReadAllText(Path.Combine(outDir, "icons", "tabler-flag.svg")));

        var spots = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("scenes").GetProperty("pano_sunset").GetProperty("hotSpots");
        Assert.Equal("zk-hotspot zk-type-info zk-custom-tabler-anchor", spots[0].GetProperty("cssClass").GetString());
        Assert.Equal("zk-hotspot zk-type-info zk-custom-tabler-flag", spots[1].GetProperty("cssClass").GetString());
    }

    // ── Choosing the colours ──────────────────────────────────────────────────

    [AvaloniaFact]
    public void ColourChoice_TakesTypedHex_AndPaletteClicks_AndIgnoresWhatIsNotAColour()
    {
        var choice = new ColorChoice("#fff");
        var window = new Window { Content = choice };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("#FFFFFF", choice.Color);
        var changes = 0;
        choice.Changed += () => changes++;

        choice.Box.Text = "#36";       // not a colour yet
        Assert.Equal("#FFFFFF", choice.Color);
        choice.Box.Text = "#369";      // now it is
        Assert.Equal("#336699", choice.Color);
        Assert.Equal("#369", choice.Box.Text); // not rewritten under the cursor
        Assert.Equal(1, changes);

        var red = choice.PaletteButtons.Single(b => Equals(b.Tag, "#FFC800"));
        red.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("#FFC800", choice.Color);
        Assert.Equal("#FFC800", choice.Box.Text);
        Assert.Equal(2, changes);

        choice.Color = "nonsense";     // ignored
        Assert.Equal("#FFC800", choice.Color);
        Assert.Equal(2, changes);
        // The palette buttons plus the swatch that opens the full picker.
        Assert.Equal(ColorChoice.Palette.Count + 1, window.GetVisualDescendants().OfType<Button>().Count());
        window.Close();
    }

    [AvaloniaFact]
    public void Browser_OffersTheColours_AndReturnsThemWithTheIcon()
    {
        var dialog = new IconSetBrowserDialog(MarkerIconTheme.Tabler);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        dialog.Select(MarkerIconTheme.Tabler, "anchor");

        // As it comes: white, on the marker type's disc.
        Assert.Equal(new IconSetChoice(MarkerIconTheme.Tabler, "anchor", "#FFFFFF", null), dialog.Selection);
        var choices = dialog.GetVisualDescendants().OfType<ColorChoice>().ToArray();
        Assert.Equal(2, choices.Length);
        Assert.True(choices[0].IsEnabled);
        Assert.False(choices[1].IsEnabled); // the badge colour, until its box is ticked

        // Type an icon colour, tick "Badge colour" and pick one from the palette.
        choices[0].Box.Text = "#FFC800";
        var own = dialog.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Badge colour"));
        own.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(choices[1].IsEnabled);
        var purple = choices[1].PaletteButtons.Single(b => Equals(b.Tag, "#000000"));
        purple.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new IconSetChoice(MarkerIconTheme.Tabler, "anchor", "#FFC800", "#000000"), dialog.Selection);

        // The preview shows it as it will look on a marker.
        var preview = dialog.GetVisualDescendants().OfType<IconSetBrowserDialog.IconTile>().Last(t => t.Width == 40);
        Assert.Equal(Color.Parse("#FFC800"), preview.IconColor);
        Assert.Equal(Color.Parse("#000000"), preview.BadgeColor);
        SaveFrame(dialog, "icon-set-browser-colours.png");

        // Unticking goes back to the marker type's colour.
        own.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(dialog.Selection!.BadgeColor);
        Assert.Null(preview.BadgeColor);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task TheColoursChosenInTheBrowser_ReachTheProject()
    {
        var (vm, scene) = await EditorAsync();
        var marker = new InfoMarker { Text = "Harbour" };
        scene.Markers.Add(marker);
        vm.IconSetPickerDelegate = () => Task.FromResult<IconSetChoice?>(
            new IconSetChoice(MarkerIconTheme.Iconoir, "trekking", "#000000", "#FFC800"));

        var name = await vm.AddIconFromSetAsync(marker);

        Assert.Equal("iconoir-trekking", name);
        Assert.Equal(name, marker.Marker);
        var svg = Encoding.UTF8.GetString(vm.Document.Store!.GetImageBytes("icons/iconoir-trekking.svg")!);
        Assert.Contains(IconDrawing.WholeBadgeMarker, svg);
        Assert.Contains("fill=\"#FFC800\"", svg);  // the disc
        Assert.Contains("#000000", svg);            // the glyph
    }

    /// <summary>Keeps a picture of the window when ZENKEI_TEST_ARTIFACTS is set.</summary>
    private static void SaveFrame(Window window, string fileName)
    {
        if (Environment.GetEnvironmentVariable("ZENKEI_TEST_ARTIFACTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()
            ?.Save(Path.Combine(dir, fileName), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}
