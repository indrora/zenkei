using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using Xunit;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.ViewModels;

namespace Zenkei.Tests;

public partial class MarkerIconTests
{
    [GeneratedRegex("^[a-z]+(-[a-z]+)*$")]
    private static partial Regex KebabCase();

    // ── Library ───────────────────────────────────────────────────────────────

    [Fact]
    public void Library_NamesAreUniqueKebabCase_SoTheyAreSafeInFilesAndCss()
    {
        var names = MarkerIconLibrary.All.Select(i => i.Name).ToList();

        Assert.NotEmpty(names);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, n => Assert.Matches(KebabCase(), n));
        Assert.All(MarkerIconLibrary.All, i => Assert.False(string.IsNullOrWhiteSpace(i.DisplayName)));
    }

    [Theory]
    [InlineData("info",  "info")]
    [InlineData("scene", "arrow-up")]
    [InlineData("link",  "link")]
    [InlineData("attachment", "attachment")]
    [InlineData(null,    "info")]
    [InlineData("bogus", "info")]
    public void Library_HasADefaultIconForEveryMarkerType(string? type, string expected)
    {
        Assert.Equal(expected, MarkerIconLibrary.DefaultFor(type).Name);
    }

    [Fact]
    public void Resolve_UsesTheNamedIcon_AndFallsBackToTheTypeDefault()
    {
        Assert.Equal("door",     MarkerIconLibrary.Resolve(new SceneMarker { Marker = "door" }).Name);
        Assert.Equal("door",     MarkerIconLibrary.Resolve(new SceneMarker { Marker = " DOOR " }).Name);
        Assert.Equal("arrow-up", MarkerIconLibrary.Resolve(new SceneMarker()).Name);
        Assert.Equal("arrow-up", MarkerIconLibrary.Resolve(new SceneMarker { Marker = "" }).Name);
        // Unknown names (custom icons from older projects) must not crash drawing.
        Assert.Equal("link",     MarkerIconLibrary.Resolve(new LinkMarker { Marker = "no-such-icon" }).Name);
    }

    // ── Project file ──────────────────────────────────────────────────────────

    [Fact]
    public void MarkerIcon_RoundTripsThroughTheProjectFile_AndDefaultIsNotWritten()
    {
        var doc   = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        scene.Markers.Add(new SceneMarker { TargetScene = "roof", Marker = "stairs", Coords = new YawPitch(0.5, 1.5) });
        scene.Markers.Add(new InfoMarker  { Text = "plain", Coords = new YawPitch(0.1, 1.5) });
        doc.Scenes[scene.Id] = scene;

        var yaml = TourYamlSerializer.Serialize(doc);
        Assert.Contains("marker: stairs", yaml);
        Assert.Single(Regex.Matches(yaml, "marker:")); // nothing written for the default icon

        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(yaml);
        var loaded = TourYamlSerializer.LoadFromStore(store).Scenes["lobby"].Markers;

        Assert.Equal("stairs", loaded[0].Marker);
        Assert.Null(loaded[1].Marker);
    }

    // ── Rendering ─────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void EveryLibraryIcon_RendersAVisibleWhiteGlyph()
    {
        foreach (var icon in MarkerIconLibrary.All)
        {
            var png = MarkerIconRenderer.RenderGlyphPng(icon, 64);
            using var bitmap = SKBitmap.Decode(png);

            Assert.NotNull(bitmap);
            Assert.Equal(64, bitmap.Width);
            Assert.Equal(64, bitmap.Height);

            // A symbol missing from the font would render as an empty (fully
            // transparent) image, which would export as a blank badge.
            var inked = 0;
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                    if (bitmap.GetPixel(x, y).Alpha > 128) inked++;
            Assert.True(inked > 40, $"icon '{icon.Name}' rendered only {inked} opaque pixels");
        }
    }

    [AvaloniaFact]
    public void Badges_DrawTheirGlyphInsideTheDisc_WhereverTheyArePlaced()
    {
        // Contact sheet of every icon in the three marker colours.  Besides being a
        // handy catalogue (kept when ZENKEI_TEST_ARTIFACTS is set), it checks that the
        // glyph lands inside its badge at positions far from the origin, as on the canvas.
        const int cell = 56, columns = 12, radius = 18;
        const int smallCell = 28, smallRadius = 8;   // the size used in the Explorer tree
        string[] types = ["info", "scene", "link"];
        var icons = MarkerIconLibrary.All;
        var rows  = (icons.Count + columns - 1) / columns * types.Length;
        var smallColumns = columns * cell / smallCell;
        var smallRows    = (icons.Count + smallColumns - 1) / smallColumns;

        using var sheet = new Avalonia.Media.Imaging.RenderTargetBitmap(
            new Avalonia.PixelSize(columns * cell, rows * cell + smallRows * smallCell), new Avalonia.Vector(96, 96));
        using (var context = sheet.CreateDrawingContext())
        {
            context.FillRectangle(Avalonia.Media.Brushes.Black,
                new Avalonia.Rect(0, 0, columns * cell, rows * cell + smallRows * smallCell));
            for (var i = 0; i < icons.Count; i++)
            {
                var center = new Avalonia.Point(
                    i % smallColumns * smallCell + smallCell / 2.0,
                    rows * cell + i / smallColumns * smallCell + smallCell / 2.0);
                MarkerIconRenderer.Draw(context, center, smallRadius, types[i % types.Length], icons[i]);
            }
            for (var t = 0; t < types.Length; t++)
                for (var i = 0; i < icons.Count; i++)
                {
                    var row = t * ((icons.Count + columns - 1) / columns) + i / columns;
                    var center = new Avalonia.Point(i % columns * cell + cell / 2.0, row * cell + cell / 2.0);
                    MarkerIconRenderer.Draw(context, center, radius, types[t], icons[i], selected: i == 0);
                }
        }

        using var stream = new MemoryStream();
        sheet.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        var dir = Environment.GetEnvironmentVariable("ZENKEI_TEST_ARTIFACTS");
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "marker-badges.png"), stream.ToArray());
        }

        // The last badge sits bottom-right-ish, far from (0,0): white glyph pixels must
        // be found within its disc.
        using var bitmap = SKBitmap.Decode(stream.ToArray());
        var last = icons.Count - 1;
        var lastRow = (types.Length - 1) * ((icons.Count + columns - 1) / columns) + last / columns;
        var cx = last % columns * cell + cell / 2;
        var cy = lastRow * cell + cell / 2;
        var white = 0;
        for (var y = cy - radius; y <= cy + radius; y++)
            for (var x = cx - radius; x <= cx + radius; x++)
            {
                var px = bitmap.GetPixel(x, y);
                if (px.Red > 230 && px.Green > 230 && px.Blue > 230) white++;
            }
        Assert.True(white > 20, $"expected a white glyph inside the last badge, found {white} white pixels");
    }

    // ── Export ────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Export_WritesIconGlyphs_HotspotClasses_AndHonoursTheFirstScene()
    {
        var picks = new Queue<string[]>([[TestData.File("pano_sunset.jpg")], [TestData.File("pano_arctic.jpg")]]);
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(picks.Dequeue()),
        };
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        var sunset = vm.Document.Scenes["pano_sunset"];
        sunset.Markers.Add(new InfoMarker  { Text = "Hello",              Coords = new YawPitch(0.0, 1.2) });
        sunset.Markers.Add(new SceneMarker { TargetScene = "pano_arctic", Coords = new YawPitch(0.5, 1.5), Marker = "door" });
        sunset.Markers.Add(new LinkMarker  { Url = "https://example.org", Coords = new YawPitch(1.0, 1.5) });
        vm.Document.Information.Title  = "Fish & Chips <Tour>";
        vm.Document.Default.FirstScene = "pano_arctic";

        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        var error  = await vm.ExportToAsync(outDir);

        Assert.Null(error);
        foreach (var file in new[]
                 {
                     "index.html", "tour.json", "pannellum.min.js", "pannellum.min.css",
                     "images/pano_sunset.jpg", "images/pano_arctic.jpg",
                     "icons/zk-info.png", "icons/zk-door.png", "icons/zk-link.png",
                 })
            Assert.True(File.Exists(Path.Combine(outDir, file)), $"missing {file}");

        // Only icons that are actually used are shipped.
        Assert.Equal(3, Directory.GetFiles(Path.Combine(outDir, "icons")).Length);

        using var tour = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json")));
        Assert.Equal("pano_arctic", tour.RootElement.GetProperty("default").GetProperty("firstScene").GetString());

        var classes = tour.RootElement.GetProperty("scenes").GetProperty("pano_sunset").GetProperty("hotSpots")
            .EnumerateArray().Select(h => h.GetProperty("cssClass").GetString() ?? "").ToArray();
        Assert.Equal(
            ["zk-hotspot zk-type-info zk-icon-info",
             "zk-hotspot zk-type-scene zk-icon-door",
             "zk-hotspot zk-type-link zk-icon-link"],
            classes);

        var html = File.ReadAllText(Path.Combine(outDir, "index.html"));
        Assert.Contains("<title>Fish &amp; Chips &lt;Tour&gt;</title>", html);
        Assert.Contains(".zk-icon-door { background-image: url('icons/zk-door.png'); }", html);
        Assert.Contains(".zk-type-scene { background-color: rgb(30,160,60); }", html);
        Assert.DoesNotContain("zk-icon-star", html);
    }

    [Fact]
    public void Export_WithoutIconImages_StillProducesATour_AndSaysWhatIsMissing()
    {
        // The exporter is also callable without the UI (no glyphs rendered).
        var doc   = new TourDocument();
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        scene.Markers.Add(new InfoMarker { Text = "hi", Coords = new YawPitch(0, 1.5) });
        doc.Scenes[scene.Id] = scene;
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        var log = new List<string>();

        PannellumExporter.Export(doc, outDir, log: log.Add);

        Assert.True(File.Exists(Path.Combine(outDir, "tour.json")));
        Assert.Contains(log, line => line.Contains("marker icon 'info'"));
        Assert.Contains(".zk-hotspot {", File.ReadAllText(Path.Combine(outDir, "index.html")));
    }

    [Fact]
    public void Export_CustomIconFromALegacyProject_IsCopiedUnderItsIconName()
    {
        var temp = TestData.NewTempDirectory();
        var iconSource = Path.Combine(temp, "Some Fancy File.png");
        File.Copy(Path.Combine(TestData.RepoRoot, "art", "fullIcon", "fullIcon32.png"), iconSource);

        var doc   = new TourDocument();
        doc.Icons["my icon"] = iconSource;
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        scene.Markers.Add(new InfoMarker { Text = "hi", Marker = "my icon", Coords = new YawPitch(0, 1.5) });
        doc.Scenes[scene.Id] = scene;
        var outDir = Path.Combine(temp, "export");

        PannellumExporter.Export(doc, outDir);

        // The copy and the CSS must agree on the file name (they did not before).
        Assert.True(File.Exists(Path.Combine(outDir, "icons", "my_icon.png")));
        Assert.Contains(".zk-custom-my_icon { background-image: url('icons/my_icon.png');",
            File.ReadAllText(Path.Combine(outDir, "index.html")));
        Assert.Contains("zk-hotspot zk-type-info zk-custom-my_icon",
            File.ReadAllText(Path.Combine(outDir, "tour.json")));
        Assert.Empty(PannellumExporter.UsedBuiltInIconNames(doc));
    }
}
