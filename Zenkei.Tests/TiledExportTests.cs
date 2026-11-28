using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>Tiled ("multires") export and the scene-link hover previews.</summary>
public class TiledExportTests
{
    // ── Planning ──────────────────────────────────────────────────────────────

    [Theory]
    //          width  cube  tile levels
    [InlineData(4096,  1300, 512, 3)]   // 1303 → 1300 so 1300, 650, 325 are whole
    [InlineData(6432,  2044, 512, 3)]
    [InlineData(8192,  2600, 512, 4)]   // 2607 → 2600: 2600, 1300, 650, 325
    [InlineData(1608,   511, 511, 1)]   // smaller than a tile: one level, one tile
    [InlineData(2000,   636, 512, 2)]
    public void Plan_PicksACubeThatHalvesCleanly_DownToOneTile(int width, int cube, int tile, int levels)
    {
        var plan = CubeTiler.Plan(width);

        Assert.Equal((cube, tile, levels), plan);
        var (c, t, l) = plan!.Value;
        Assert.Equal(0, c % (1 << (l - 1)));     // every level is a whole number of pixels
        Assert.True(c >> (l - 1) <= t);          // level 1 fits in a single tile
        Assert.True(l == 1 || c >> (l - 2) > t); // …and no level is wasted
    }

    [Fact]
    public void Plan_RefusesImagesTooSmallToTile()
    {
        Assert.Null(CubeTiler.Plan(100));
    }

    // ── Geometry ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A panorama whose colour says where each pixel is: red rises left→right (yaw),
    /// green rises top→bottom (pitch).  PNG, so the source is exact.
    /// </summary>
    private static byte[] PositionCodedPanorama(int width = 2048, int height = 1024)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                bitmap.SetPixel(x, y, new SKColor(
                    (byte)(x * 255 / (width - 1)), (byte)(y * 255 / (height - 1)), 128));
        using var image = SKImage.FromBitmap(bitmap);
        using var data  = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Red/green expected for a view direction given in degrees (yaw right, pitch up).</summary>
    private static (int Red, int Green) Expected(double yawDegrees, double pitchDegrees) =>
        ((int)Math.Round((yawDegrees / 360 + 0.5) * 255), (int)Math.Round((0.5 - pitchDegrees / 180) * 255));

    [Fact]
    public void Faces_ShowTheRightPartOfThePanorama_TheRightWayRound()
    {
        var dir = Path.Combine(TestData.NewTempDirectory(), "tiles");
        Assert.NotNull(CubeTiler.Generate(PositionCodedPanorama(), dir, maxSourceWidth: null, quality: 100));

        // Reads a face's fallback image at a position given as fractions of its size.
        SKColor At(char face, double fx, double fy)
        {
            using var bitmap = SKBitmap.Decode(Path.Combine(dir, "fallback", face + ".jpg"));
            return bitmap.GetPixel(
                Math.Clamp((int)(fx * bitmap.Width),  0, bitmap.Width - 1),
                Math.Clamp((int)(fy * bitmap.Height), 0, bitmap.Height - 1));
        }

        void AssertLooksAt(char face, double fx, double fy, double yaw, double pitch, bool checkYaw = true)
        {
            var pixel = At(face, fx, fy);
            var (red, green) = Expected(yaw, pitch);
            if (checkYaw)
                Assert.True(Math.Abs(pixel.Red - red) <= 6, $"face {face} at ({fx},{fy}): red {pixel.Red}, expected ~{red}");
            Assert.True(Math.Abs(pixel.Green - green) <= 6, $"face {face} at ({fx},{fy}): green {pixel.Green}, expected ~{green}");
        }

        // Centres: front = image centre, right = +90°, left = −90°, up/down = the poles.
        AssertLooksAt('f', 0.5, 0.5,   0,   0);
        AssertLooksAt('r', 0.5, 0.5,  90,   0);
        AssertLooksAt('l', 0.5, 0.5, -90,   0);
        AssertLooksAt('u', 0.5, 0.5,   0,  90, checkYaw: false); // yaw is meaningless at a pole
        AssertLooksAt('d', 0.5, 0.5,   0, -90, checkYaw: false);

        // The back face straddles the ±180° seam, where this test image jumps from one
        // end of its red ramp to the other — so look either side of the centre line:
        // left of it is just short of +180°, right of it just past −180°.
        AssertLooksAt('b', 0.4, 0.5,  168.7, 0);
        AssertLooksAt('b', 0.6, 0.5, -168.7, 0);

        // Not mirrored: the left edge of the front face looks 45° left, the right edge 45° right…
        AssertLooksAt('f', 0.02, 0.5, -44, 0);
        AssertLooksAt('f', 0.98, 0.5,  44, 0);
        // …and the top edge looks up.
        Assert.True(At('f', 0.5, 0.02).Green < At('f', 0.5, 0.98).Green);

        // Faces meet their neighbours where the viewer expects: the bottom edge of "up"
        // and the top edge of "down" both touch the front face (yaw 0, pitch ±45).
        AssertLooksAt('u', 0.5, 0.98, 0,  46);
        AssertLooksAt('d', 0.5, 0.02, 0, -46);
        // The left edge of "up" is over the left face.
        AssertLooksAt('u', 0.02, 0.5, -90, 46);
        // Going round the equator: right edge of "left" meets left edge of "front".
        AssertLooksAt('l', 0.98, 0.5, -46, 0);
        AssertLooksAt('r', 0.02, 0.5,  46, 0);
    }

    [Fact]
    public void Pyramid_HasEveryTileTheViewerWillAskFor_AtTheRightSizes()
    {
        var dir    = Path.Combine(TestData.NewTempDirectory(), "tiles");
        var result = CubeTiler.Generate(File.ReadAllBytes(TestData.File("pano_sunset.jpg")), dir, null, 85);

        Assert.NotNull(result);
        Assert.Equal((1300, 512, 3), (result.CubeResolution, result.TileResolution, result.MaxLevel));

        var written = 0;
        for (var level = 1; level <= result.MaxLevel; level++)
        {
            var size  = result.CubeResolution >> (result.MaxLevel - level);
            var tiles = (int)Math.Ceiling((double)size / result.TileResolution);
            foreach (var face in "fbudlr")
                for (var row = 0; row < tiles; row++)
                    for (var column = 0; column < tiles; column++)
                    {
                        // Named as the config path "/%l/%s%y_%x" resolves.
                        var path = Path.Combine(dir, level.ToString(), $"{face}{row}_{column}.jpg");
                        Assert.True(File.Exists(path), $"missing tile {path}");
                        using var tile = SKBitmap.Decode(path);
                        Assert.Equal(Math.Min(512, size - column * 512), tile.Width);  // edge tiles are narrower
                        Assert.Equal(Math.Min(512, size - row * 512), tile.Height);
                        written++;
                    }
        }
        Assert.Equal(result.TileCount, written);
        Assert.Equal(6 * (9 + 4 + 1), written);

        foreach (var face in "fbudlr")
        {
            using var fallback = SKBitmap.Decode(Path.Combine(dir, "fallback", face + ".jpg"));
            Assert.Equal(1024, fallback.Width);
        }
    }

    [Fact]
    public void Generate_HonoursTheSizeLimit_AndGivesUpGracefullyOnBadInput()
    {
        var dir = Path.Combine(TestData.NewTempDirectory(), "tiles");
        var limited = CubeTiler.Generate(File.ReadAllBytes(TestData.File("pano_sunset.jpg")), dir, maxSourceWidth: 2048, quality: 85);
        Assert.Equal(CubeTiler.Plan(2048)!.Value.CubeResolution, limited!.CubeResolution);

        Assert.Null(CubeTiler.Generate("not an image"u8.ToArray(), Path.Combine(dir, "bad"), null, 85));
    }

    // ── Exporter ──────────────────────────────────────────────────────────────

    private static TourDocument TwoSceneTour()
    {
        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };
        foreach (var name in new[] { "pano_sunset", "pano_arctic" })
        {
            var key = ZipProjectStore.ImageKeyFor(name, ".jpg");
            store.PutImageBytes(key, File.ReadAllBytes(TestData.File(name + ".jpg")));
            doc.Scenes[name] = new Scene { Id = name, Title = name.Replace("pano_", ""), Image = key };
        }
        doc.Scenes["pano_sunset"].Markers.Add(new SceneMarker { TargetScene = "pano_arctic", Coords = new YawPitch(0.5, 1.5) });
        doc.Scenes["pano_sunset"].Markers.Add(new SceneMarker { TargetScene = "nowhere",     Coords = new YawPitch(1.0, 1.5) });
        return doc;
    }

    [Fact]
    public void Export_WithTiles_WritesPyramids_AndDescribesThemToTheViewer()
    {
        var doc    = TwoSceneTour();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir, options: new ExportOptions { Tiles = true });

        var scene = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("scenes").GetProperty("pano_sunset");
        Assert.Equal("multires", scene.GetProperty("type").GetString());
        Assert.False(scene.TryGetProperty("panorama", out _));
        var multiRes = scene.GetProperty("multiRes");
        Assert.Equal("tiles/pano_sunset", multiRes.GetProperty("basePath").GetString());
        Assert.Equal("/%l/%s%y_%x", multiRes.GetProperty("path").GetString());
        Assert.Equal("/fallback/%s", multiRes.GetProperty("fallbackPath").GetString());
        Assert.Equal("jpg", multiRes.GetProperty("extension").GetString());
        Assert.Equal(512, multiRes.GetProperty("tileResolution").GetInt32());
        Assert.Equal(3, multiRes.GetProperty("maxLevel").GetInt32());
        Assert.Equal(1300, multiRes.GetProperty("cubeResolution").GetInt32());

        Assert.True(File.Exists(Path.Combine(outDir, "tiles", "pano_sunset", "3", "f2_2.jpg")));
        Assert.True(File.Exists(Path.Combine(outDir, "tiles", "pano_arctic", "1", "u0_0.jpg")));
        // The whole image is not shipped as well.
        Assert.Empty(Directory.GetFiles(Path.Combine(outDir, "images")));
    }

    [Fact]
    public void Export_WithTiles_FallsBackToTheWholeImage_WhenASceneCannotBeTiled()
    {
        var doc = TwoSceneTour();
        var key = ZipProjectStore.ImageKeyFor("odd", ".jpg");
        doc.Store!.PutImageBytes(key, "not really a jpeg"u8.ToArray());
        doc.Scenes["odd"] = new Scene { Id = "odd", Title = "Odd", Image = key };
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        var log = new List<string>();

        PannellumExporter.Export(doc, outDir, log: log.Add, options: new ExportOptions { Tiles = true });

        var scenes = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement.GetProperty("scenes");
        Assert.Equal("equirectangular", scenes.GetProperty("odd").GetProperty("type").GetString());
        Assert.Equal("images/odd.jpg", scenes.GetProperty("odd").GetProperty("panorama").GetString());
        Assert.True(File.Exists(Path.Combine(outDir, "images", "odd.jpg")));
        Assert.Contains(log, line => line.Contains("'odd'") && line.Contains("not tiled"));
        Assert.Equal("multires", scenes.GetProperty("pano_sunset").GetProperty("type").GetString());
    }

    [Fact]
    public void Export_GivesSceneLinksAPreviewOfTheirDestination()
    {
        var doc    = TwoSceneTour();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        // Scene list off: the previews alone must still get their thumbnails.
        PannellumExporter.Export(doc, outDir, options: new ExportOptions { SceneList = false });

        var spots = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("scenes").GetProperty("pano_sunset").GetProperty("hotSpots").EnumerateArray().ToArray();
        Assert.Equal("thumbs/pano_arctic.jpg", spots[0].GetProperty("zkPreview").GetString());
        Assert.False(spots[1].TryGetProperty("zkPreview", out _)); // points at a scene that does not exist
        Assert.True(File.Exists(Path.Combine(outDir, "thumbs", "pano_arctic.jpg")));
        Assert.False(File.Exists(Path.Combine(outDir, "thumbs", "pano_sunset.jpg"))); // nothing links to it
        Assert.Contains("previewTooltip", File.ReadAllText(Path.Combine(outDir, "index.html")));

        var plainDir = Path.Combine(TestData.NewTempDirectory(), "export");
        PannellumExporter.Export(doc, plainDir, options: new ExportOptions { SceneList = false, ScenePreviews = false });
        Assert.DoesNotContain("zkPreview", File.ReadAllText(Path.Combine(plainDir, "tour.json")));
        Assert.False(Directory.Exists(Path.Combine(plainDir, "thumbs")));
    }

    // ── Dialog ────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void ExportDialog_OffersTilesAndPreviews_AndTilesEnableTheQualityBox()
    {
        var folder = Path.Combine(TestData.NewTempDirectory(), "site");
        var dialog = new ExportDialog(new ExportRequest(folder, ExportOptions.Default, false), 2);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var checks  = dialog.GetVisualDescendants().OfType<CheckBox>().ToList();
        var tiles   = checks.Single(c => Equals(c.Content, "Split panoramas into tiles"));
        var preview = checks.Single(c => Equals(c.Content, "Preview the destination when hovering a scene link"));
        var quality = dialog.GetVisualDescendants().OfType<NumericUpDown>().Single();
        Assert.False(tiles.IsChecked);
        Assert.True(preview.IsChecked);
        Assert.False(quality.IsEnabled); // original size, no tiles: nothing is re-encoded

        tiles.IsChecked   = true;
        preview.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(quality.IsEnabled);

        dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Export"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(dialog.Result!.Options.Tiles);
        Assert.False(dialog.Result.Options.ScenePreviews);
    }
}
