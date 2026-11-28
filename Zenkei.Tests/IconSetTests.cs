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
using Zenkei.Serialization;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// The bundled icon sets (Fluent, Material, Tabler, Iconoir): the data, the drawing of
/// their SVG, the browser dialog, and icons taken from a set as custom marker icons.
/// </summary>
public class IconSetTests : IDisposable
{
    public void Dispose() => MarkerIconRenderer.Theme = MarkerIconTheme.Fluent;

    // ── Data ──────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void EverySet_Loads_WithItsCreditAndThousandsOfIcons()
    {
        foreach (var theme in IconSets.Themes)
        {
            var set = IconSets.For(theme);
            Assert.Equal(IconSets.IdOf(theme), set.Id);
            Assert.True(set.Names.Count > 1500, $"{set.Id} has only {set.Names.Count} icons");
            Assert.Equal(24, set.Size);
            Assert.False(string.IsNullOrWhiteSpace(set.Name));
            Assert.False(string.IsNullOrWhiteSpace(set.Author));
            Assert.False(string.IsNullOrWhiteSpace(set.License));
            Assert.StartsWith("https://", set.Url);
            Assert.Same(set, IconSets.For(theme)); // loaded once
        }

        Assert.Equal(MarkerIconTheme.Tabler, MarkerIconLibrary.ParseTheme("tabler"));
        Assert.Equal(MarkerIconTheme.Iconoir, MarkerIconLibrary.ParseTheme(" Iconoir "));
    }

    [AvaloniaFact]
    public void ASet_FindsIconsByNameAndByAlternativeName_AndWritesThemAsStandAloneSvg()
    {
        var tabler = IconSets.For(MarkerIconTheme.Tabler);

        Assert.Equal("anchor", tabler.Resolve(" anchor "));
        Assert.Null(tabler.Resolve("no-such-icon-anywhere"));
        Assert.Null(tabler.Resolve(null));
        Assert.True(tabler.Contains("anchor"));

        var svg = tabler.Svg("anchor")!;
        Assert.StartsWith("<svg xmlns=\"http://www.w3.org/2000/svg\"", svg);
        Assert.Contains("viewBox=\"0 0 24 24\"", svg);
        Assert.Contains("#FFFFFF", svg);
        Assert.DoesNotContain("currentColor", svg); // a file on its own has no "current colour"
        Assert.Null(tabler.Svg("no-such-icon-anywhere"));

        // Material carries thousands of second names; they lead to the real icon.
        var material = IconSets.For(MarkerIconTheme.Material);
        Assert.Equal("account", material.Resolve("account"));
        Assert.Contains("account", material.Search("person")); // "person" is another name for it
    }

    [AvaloniaFact]
    public void Search_MatchesEveryWord_BestFirst()
    {
        var tabler = IconSets.For(MarkerIconTheme.Tabler);

        Assert.Same(tabler.Names, tabler.Search(""));
        Assert.Same(tabler.Names, tabler.Search("   "));

        var anchors = tabler.Search("anchor");
        Assert.Equal("anchor", anchors[0]); // the exact name leads
        Assert.All(anchors, n => Assert.Contains("anchor", n));

        var arrows = tabler.Search("Arrow UP");
        Assert.Equal("arrow-up", arrows[0]);
        Assert.All(arrows, n => { Assert.Contains("arrow", n); Assert.Contains("up", n); });
        Assert.True(arrows.Count < tabler.Search("arrow").Count);

        Assert.Empty(tabler.Search("zzzqqq"));
    }

    // ── Drawing ───────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void EveryIconOfEverySet_CanBeDrawn()
    {
        // The browser offers all of them, so all of them must turn into a drawing.
        foreach (var theme in IconSets.Themes)
        {
            var set = IconSets.For(theme);
            var failed = set.Names.Where(n => IconDrawing.FromBody(set.Body(n), set.Size, Colors.White) == null).ToList();
            Assert.True(failed.Count == 0,
                $"{set.Id}: {failed.Count} icon(s) could not be drawn, e.g. {string.Join(", ", failed.Take(5))}");
        }
    }

    [AvaloniaFact]
    public void IconDrawing_DrawsStrokesAndFills_WhereItIsTold()
    {
        // A line drawing (Tabler) and a filled one (Material), each into the right half
        // of a 96 × 48 picture: ink there, none in the left half.
        foreach (var (theme, name) in new[] { (MarkerIconTheme.Tabler, "anchor"), (MarkerIconTheme.Material, "anchor") })
        {
            var image = IconSets.WhiteImage(theme, name);
            Assert.IsType<IconDrawing>(image);
            Assert.Equal(new Size(24, 24), image!.Size);

            using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(96, 48), new Vector(96, 96));
            using (var context = target.CreateDrawingContext())
                context.DrawImage(image, new Rect(48, 0, 48, 48));
            using var stream = new MemoryStream();
            target.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            using var bitmap = SKBitmap.Decode(stream.ToArray());

            int left = 0, right = 0;
            for (var y = 0; y < 48; y++)
                for (var x = 0; x < 96; x++)
                    if (bitmap.GetPixel(x, y).Alpha > 128) { if (x < 48) left++; else right++; }
            Assert.Equal(0, left);
            Assert.True(right > 80, $"{theme} '{name}' drew only {right} pixels");
        }

        Assert.Null(IconSets.WhiteImage(MarkerIconTheme.Tabler, "no-such-icon-anywhere"));
        Assert.Null(IconSets.WhiteImage(MarkerIconTheme.Tabler, null));
    }

    [AvaloniaFact] // building geometry needs the UI platform
    public void IconDrawing_ReadsTransforms_AndRefusesWhatIsNotAnIcon()
    {
        // Right to left, as SVG applies them: scale first, then move.
        var matrix = IconDrawing.ParseTransform("translate(2 3) scale(2)");
        Assert.Equal(new Point(4, 5), new Point(1, 1).Transform(matrix));
        Assert.Equal(new Point(1.2, 2.4), new Point(1, 2).Transform(IconDrawing.ParseTransform("scale(1.2)")));
        Assert.True(IconDrawing.ParseTransform("").IsIdentity);
        Assert.True(IconDrawing.ParseTransform("skewX(20)").IsIdentity); // unknown: left alone

        Assert.Null(IconDrawing.FromBody("", 24, Colors.White));
        Assert.Null(IconDrawing.FromBody("<path d=\"M0 0h10\" fill=\"none\"/>", 24, Colors.White)); // paints nothing
        Assert.Null(IconDrawing.FromBody("<path d=", 24, Colors.White));                               // not XML
        Assert.Null(IconDrawing.FromDocument("<html/>", Colors.White));
        Assert.Null(IconDrawing.FromDocument("not svg at all", Colors.White));

        var drawing = IconDrawing.FromDocument(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 16\"><rect x=\"1\" y=\"1\" width=\"30\" height=\"14\" rx=\"3\"/><circle cx=\"8\" cy=\"8\" r=\"3\"/></svg>",
            Colors.White);
        Assert.NotNull(drawing);
        Assert.Equal(new Size(32, 16), drawing.Size);
    }

    // ── Icons from a set as custom icons ──────────────────────────────────────

    private static async Task<(MainWindowViewModel Vm, Scene Scene)> EditorAsync()
    {
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]),
        };
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        return (vm, vm.Document.Scenes["pano_sunset"]);
    }

    [AvaloniaFact]
    public async Task AnIconFromASet_BecomesACustomIcon_DrawnLikeABuiltInOne_AndIsOneUndoStep()
    {
        var (vm, scene) = await EditorAsync();
        var marker = new InfoMarker { Text = "Harbour" };
        scene.Markers.Add(marker);
        vm.UndoStack.Seal();
        var steps = vm.UndoStack.UndoCount;

        // As the browser does: the user picks Tabler's anchor for this marker.
        vm.IconSetPickerDelegate = () => Task.FromResult<IconSetChoice?>(new IconSetChoice(MarkerIconTheme.Tabler, "anchor"));
        var name = await vm.AddIconFromSetAsync(marker);

        Assert.Equal("tabler-anchor", name);
        Assert.Equal("tabler-anchor", marker.Marker);
        Assert.Equal("icons/tabler-anchor.svg", vm.Document.Icons["tabler-anchor"]);
        Assert.Equal(steps + 1, vm.UndoStack.UndoCount);
        Assert.Equal("_Undo Add Marker Icon", vm.UndoMenuHeader);

        // Stored as a small self-contained SVG that says where it came from.
        var svg = Encoding.UTF8.GetString(vm.Document.Store!.GetImageBytes("icons/tabler-anchor.svg")!);
        Assert.StartsWith("<svg ", svg);
        Assert.Contains("<!-- Tabler Icons: anchor (MIT) https://github.com/tabler/tabler-icons -->", svg);

        // The renderer gets a vector drawing, which is what puts it on the type's disc.
        Assert.IsType<IconDrawing>(MarkerIconRenderer.CustomIconProvider!("tabler-anchor"));
        Assert.Equal([new CustomIconInfo("tabler-anchor", 1)], vm.CustomIcons);

        // A second one of the same gets its own name; an unknown icon adds nothing.
        Assert.Equal("tabler-anchor-2", vm.AddIconFromSet(MarkerIconTheme.Tabler, "anchor"));
        Assert.Null(vm.AddIconFromSet(MarkerIconTheme.Tabler, "no-such-icon-anywhere"));
        Assert.Equal(steps + 2, vm.UndoStack.UndoCount);

        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        Assert.Empty(vm.Document.Icons);
        Assert.Null(marker.Marker);

        // Cancelling the browser adds nothing.
        vm.IconSetPickerDelegate = () => Task.FromResult<IconSetChoice?>(null);
        Assert.Null(await vm.AddIconFromSetAsync(marker));
        Assert.Empty(vm.Document.Icons);
    }

    [AvaloniaFact]
    public async Task AnIconFromASet_IsDrawnOnTheMarkerTypesDisc()
    {
        var (vm, _) = await EditorAsync();
        vm.AddIconFromSet(MarkerIconTheme.Iconoir, "trekking");

        using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(64, 64), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
            MarkerIconRenderer.Draw(context, new Point(32, 32), 24, "scene", "iconoir-trekking");
        using var stream = new MemoryStream();
        target.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        using var bitmap = SKBitmap.Decode(stream.ToArray());

        // Near the rim the disc shows through in the scene-link green; inside there is white ink.
        var (fill, _) = MarkerIconLibrary.ColorsFor("scene");
        var rim = bitmap.GetPixel(32, 12);
        Assert.InRange(rim.Red, fill.R - 6, fill.R + 6);
        Assert.InRange(rim.Green, fill.G - 6, fill.G + 6);
        var white = 0;
        for (var y = 16; y < 48; y++)
            for (var x = 16; x < 48; x++)
            {
                var px = bitmap.GetPixel(x, y);
                if (px.Red > 230 && px.Green > 230 && px.Blue > 230) white++;
            }
        Assert.True(white > 30, $"only {white} white pixels inside the badge");
    }

    [AvaloniaFact]
    public async Task Export_WritesASetIconAsSvg_OnTheTypesDisc()
    {
        var (vm, scene) = await EditorAsync();
        var marker = new LinkMarker { Url = "https://example.org", Coords = new YawPitch(0, 1.5) };
        scene.Markers.Add(marker);
        vm.AddIconFromSet(MarkerIconTheme.Material, "anchor", marker);
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        Assert.Null(await vm.ExportToAsync(outDir));

        var file = Path.Combine(outDir, "icons", "mdi-anchor.svg");
        Assert.True(File.Exists(file));
        Assert.StartsWith("<svg ", File.ReadAllText(file));

        var spot = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("scenes").GetProperty("pano_sunset").GetProperty("hotSpots")[0];
        Assert.Equal("zk-hotspot zk-type-link zk-custom-mdi-anchor", spot.GetProperty("cssClass").GetString());

        // Just the picture: the disc, its colour and its border stay (unlike an imported image).
        var html = File.ReadAllText(Path.Combine(outDir, "index.html"));
        Assert.Contains(".zk-custom-mdi-anchor { background-image: url('icons/mdi-anchor.svg'); }", html);
    }

    // ── Browser dialog ────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void Browser_ListsASet_SearchesIt_AndReturnsWhatWasPicked()
    {
        var dialog = new IconSetBrowserDialog(MarkerIconTheme.Tabler);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var tabler = IconSets.For(MarkerIconTheme.Tabler);
        Assert.Equal(MarkerIconTheme.Tabler, dialog.CurrentTheme);
        Assert.Equal(tabler.Names.Count, dialog.ShownNames.Count);

        // Only what is on screen is built: a few rows, not thousands of tiles.
        var tiles = dialog.GetVisualDescendants().OfType<IconSetBrowserDialog.IconTile>().Count();
        Assert.InRange(tiles, IconSetBrowserDialog.Columns, 40 * IconSetBrowserDialog.Columns);

        var add = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Add to Project"));
        Assert.False(add.IsEnabled);
        SaveFrame(dialog, "icon-set-browser-all.png");

        var search = dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(t => t.PlaceholderText?.StartsWith("Search") == true);
        search.Text = "anchor";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("anchor", dialog.ShownNames[0]);
        Assert.True(dialog.ShownNames.Count < 20);

        // Click the first tile.
        var first = dialog.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Tag, "anchor"));
        first.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(new IconSetChoice(MarkerIconTheme.Tabler, "anchor"), dialog.Selection);
        Assert.True(add.IsEnabled);
        SaveFrame(dialog, "icon-set-browser.png");

        // Another set: the search stays, the selection does not.
        var sets = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        sets.SelectedItem = MarkerIconTheme.Iconoir;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(dialog.Selection);
        Assert.False(add.IsEnabled);
        Assert.All(dialog.ShownNames, n => Assert.Contains("anchor", n));
        Assert.All(dialog.ShownNames, n => Assert.True(IconSets.For(MarkerIconTheme.Iconoir).Contains(n)));
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task MarkerIconsDialog_AddsAnIconFromASet()
    {
        var (vm, _) = await EditorAsync();
        vm.IconSetPickerDelegate = () => Task.FromResult<IconSetChoice?>(new IconSetChoice(MarkerIconTheme.Fluent, "star-24-regular"));
        var dialog = new MarkerIconsDialog(vm);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var fromSet = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "From Icon Set…"));
        fromSet.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["fluent-star-24-regular"], vm.CustomIcons.Select(i => i.Name).ToArray());
        var list = dialog.GetVisualDescendants().OfType<ListBox>().Single();
        Assert.Equal(1, list.ItemCount);
        Assert.Equal(new CustomIconInfo("fluent-star-24-regular", 0), list.SelectedItem); // selected, ready to rename
        dialog.Close();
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
