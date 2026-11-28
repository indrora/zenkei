using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Models;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Images that are not full 360° × 180° panoramas: the coverage settings, the warning
/// when one is imported, the banner over its canvas, and how it is exported.
/// </summary>
public class PartialPanoramaTests
{
    /// <summary>
    /// A 2000 × 500 JPEG cut from the middle of a test panorama: four times as wide as
    /// tall, so plausibly all the way round but only 90° from top to bottom.
    /// </summary>
    private static string WideImageFile()
    {
        using var source = SKBitmap.Decode(TestData.File("pano_sunset.jpg"));
        using var strip  = new SKBitmap(2000, 500);
        using (var canvas = new SKCanvas(strip))
        {
            var band = new SKRect(0, source.Height * 0.25f, source.Width, source.Height * 0.75f);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, band, new SKRect(0, 0, 2000, 500));
        }
        var path = Path.Combine(TestData.NewTempDirectory(), "strip.jpg");
        using var encoded = strip.Encode(SKEncodedImageFormat.Jpeg, 85);
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }

    // ── Coverage ──────────────────────────────────────────────────────────────

    [Fact]
    public void Coverage_ComesFromTheScene_ThenTheTour_ThenAFullPanorama()
    {
        var defaults = new TourDefaults();
        var scene    = new Scene { Id = "lobby" };
        Assert.Equal(PanoramaCoverage.Full, PanoramaCoverage.For(scene, defaults));
        Assert.True(PanoramaCoverage.For(scene, defaults).IsFull);
        Assert.False(PanoramaCoverage.IsSetFor(scene, defaults));

        defaults.Vaov = 90;
        Assert.Equal(new PanoramaCoverage(360, 90, 0), PanoramaCoverage.For(scene, defaults));
        Assert.True(PanoramaCoverage.IsSetFor(scene, defaults));

        scene.Haov = 200;
        scene.Vaov = 60;
        scene.VOffset = 10;
        Assert.Equal(new PanoramaCoverage(200, 60, 10), PanoramaCoverage.For(scene, defaults));
        Assert.False(PanoramaCoverage.For(scene, defaults).IsFull);

        // Nonsense is clamped rather than trusted.
        scene.Haov = 5000;
        scene.Vaov = 0;
        Assert.Equal(new PanoramaCoverage(360, 1, 10), PanoramaCoverage.For(scene, defaults));
    }

    [Fact]
    public void Coverage_JudgesAnImagesShape_AndSuggestsWhatItMightCover()
    {
        Assert.True(PanoramaCoverage.LooksFull(4096, 2048));
        Assert.True(PanoramaCoverage.LooksFull(4096, 2040));  // a few rows short is still a full panorama
        Assert.False(PanoramaCoverage.LooksFull(2000, 500));
        Assert.False(PanoramaCoverage.LooksFull(1000, 1000));
        Assert.True(PanoramaCoverage.LooksFull(0, 0));         // size unknown: nothing to warn about

        // Wide: all the way round, top and bottom missing.  Tall: top to bottom, not all the way round.
        Assert.Equal(new PanoramaCoverage(360, 90, 0), PanoramaCoverage.Suggest(2000, 500));
        Assert.Equal(new PanoramaCoverage(180, 180, 0), PanoramaCoverage.Suggest(1000, 1000));
        Assert.Equal(PanoramaCoverage.Full, PanoramaCoverage.Suggest(4096, 2048));

        Assert.True(new PanoramaCoverage(360, 90, 0).Fits(2000, 500));
        Assert.False(new PanoramaCoverage(360, 150, 0).Fits(2000, 500));
        Assert.False(PanoramaCoverage.Full.Fits(2000, 500));
    }

    [Fact]
    public void Coverage_MapsDirectionsToTheImage_AndBack()
    {
        // A full panorama: the horizon ahead is the centre, straight up the top edge.
        Assert.Equal((0.5, 0.5), PanoramaCoverage.Full.ToImage(0, 0));
        Assert.Equal((0.0, 0.0), PanoramaCoverage.Full.ToImage(-180, 90));
        Assert.Equal((1.0, 1.0), PanoramaCoverage.Full.ToImage(180, -90));

        // 360° × 90°: the image's top edge is only 45° up; straight up is off the image.
        var strip = new PanoramaCoverage(360, 90, 0);
        Assert.Equal((0.5, 0.0), strip.ToImage(0, 45));
        Assert.Equal(-0.5, strip.ToImage(0, 90).Y, 6);

        // 180° wide, centred 20° above the horizon.
        var front = new PanoramaCoverage(180, 100, 20);
        Assert.Equal((1.0, 0.5), front.ToImage(90, 20));
        Assert.Equal((0.5, 1.0), front.ToImage(0, -30));

        var (yaw, pitch) = front.FromImage(0.25, 0.75);
        Assert.Equal(-45, yaw, 6);
        Assert.Equal(-5, pitch, 6);
        var (x, y) = front.ToImage(yaw, pitch);
        Assert.Equal(0.25, x, 6);
        Assert.Equal(0.75, y, 6);
    }

    // ── File and export ───────────────────────────────────────────────────────

    [Fact]
    public void Coverage_RoundTripsThroughTheProjectFile_ForScenesAndTheTour()
    {
        var doc = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        doc.Default.Vaov = 120;
        doc.Scenes["strip"] = new Scene { Id = "strip", Haov = 200, Vaov = 60, VOffset = -5 };
        doc.Scenes["plain"] = new Scene { Id = "plain" };

        var yaml  = TourYamlSerializer.Serialize(doc);
        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(yaml);
        var loaded = TourYamlSerializer.LoadFromStore(store);

        Assert.Equal(120, loaded.Default.Vaov);
        Assert.Null(loaded.Default.Haov);
        Assert.Equal(200, loaded.Scenes["strip"].Haov);
        Assert.Equal(60, loaded.Scenes["strip"].Vaov);
        Assert.Equal(-5, loaded.Scenes["strip"].VOffset);
        Assert.Null(loaded.Scenes["plain"].Haov);

        var plainYaml = yaml[yaml.IndexOf("plain:", StringComparison.Ordinal)..];
        Assert.DoesNotContain("haov:", plainYaml);
        Assert.DoesNotContain("vOffset:", plainYaml);
    }

    [Fact]
    public void Export_GivesTheViewerTheCoverage_AndNeverTilesAPartialPanorama()
    {
        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };
        var fullKey  = ZipProjectStore.ImageKeyFor("full", ".jpg");
        var stripKey = ZipProjectStore.ImageKeyFor("strip", ".jpg");
        store.PutImageBytes(fullKey, File.ReadAllBytes(TestData.File("pano_sunset.jpg")));
        store.PutImageBytes(stripKey, File.ReadAllBytes(WideImageFile()));
        doc.Scenes["full"]  = new Scene { Id = "full", Title = "Full", Image = fullKey };
        doc.Scenes["strip"] = new Scene { Id = "strip", Title = "Strip", Image = stripKey, Haov = 360, Vaov = 90, VOffset = 5 };
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        var log    = new List<string>();

        PannellumExporter.Export(doc, outDir, log: log.Add, options: new ExportOptions { Tiles = true });

        var scenes = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement.GetProperty("scenes");
        Assert.Equal("multires", scenes.GetProperty("full").GetProperty("type").GetString());

        var strip = scenes.GetProperty("strip");
        Assert.Equal("equirectangular", strip.GetProperty("type").GetString()); // whole image, not tiles
        Assert.Equal("images/strip.jpg", strip.GetProperty("panorama").GetString());
        Assert.Equal(360, strip.GetProperty("haov").GetDouble());
        Assert.Equal(90, strip.GetProperty("vaov").GetDouble());
        Assert.Equal(5, strip.GetProperty("vOffset").GetDouble());
        Assert.True(File.Exists(Path.Combine(outDir, "images", "strip.jpg")));
        Assert.False(Directory.Exists(Path.Combine(outDir, "tiles", "strip")));
        Assert.Contains(log, line => line.Contains("'strip' is a partial panorama"));
    }

    // ── Import warning ────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task AddingAnImageThatIsNotTwoToOne_Warns_ButStillAddsIt()
    {
        var wide  = WideImageFile();
        var picks = new Queue<string[]>([[TestData.File("pano_sunset.jpg")], [wide]]);
        var shown = new List<(string Title, string Message)>();
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(picks.Dequeue()),
            ShowErrorDelegate  = (title, message) => { shown.Add((title, message)); return Task.CompletedTask; },
        };

        await vm.SceneList.AddImageCommand.ExecuteAsync(null); // a proper 2:1 panorama
        Assert.Empty(shown);

        await vm.SceneList.AddImageCommand.ExecuteAsync(null); // the strip

        Assert.True(vm.Document.Scenes.ContainsKey("strip")); // added all the same
        var (title, message) = Assert.Single(shown);
        Assert.Equal("Not a full panorama", title);
        Assert.Contains("strip.jpg — 2000 × 500 (perhaps 360° × 90°)", message);
        Assert.Contains("Panorama Coverage", message);
    }

    [Fact]
    public void ImportNote_IsSkipped_WhenTheToursDefaultCoverageAlreadyFits()
    {
        var bytes = File.ReadAllBytes(WideImageFile());

        Assert.NotNull(SceneListViewModel.PartialPanoramaNote("strip.jpg", bytes, new TourDefaults()));
        Assert.Null(SceneListViewModel.PartialPanoramaNote("strip.jpg", bytes, new TourDefaults { Haov = 360, Vaov = 90 }));
        Assert.NotNull(SceneListViewModel.PartialPanoramaNote("strip.jpg", bytes, new TourDefaults { Vaov = 150 }));
        Assert.Null(SceneListViewModel.PartialPanoramaNote("pano.jpg", File.ReadAllBytes(TestData.File("pano_sunset.jpg")), null));
        Assert.Null(SceneListViewModel.PartialPanoramaNote("junk.jpg", "not an image"u8.ToArray(), null));
        Assert.Null(SceneListViewModel.PartialPanoramaNote("empty.jpg", [], null));
    }

    // ── Banner ────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Canvas_ShowsABannerForAPartialPanorama_UntilItsCoverageFits()
    {
        var picks = new Queue<string[]>([[WideImageFile()], [TestData.File("pano_sunset.jpg")]]);
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(picks.Dequeue());
        vm.ShowErrorDelegate  = (_, _) => Task.CompletedTask; // the import warning, checked elsewhere
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var scene  = vm.Document.Scenes["strip"];
        var editor = vm.GetOrCreateEditor(scene);

        // Nothing set yet: a warning, with a first guess.
        Assert.True(editor.CoverageBannerIsWarning);
        Assert.Contains("2000 × 500", editor.CoverageBanner);
        Assert.Contains("360° wide by 90° tall", editor.CoverageBanner);

        var banner = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "CoverageBanner");
        Assert.True(banner.IsVisible);
        Assert.Contains("warning", banner.Classes);
        Assert.Contains(banner.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == editor.CoverageBanner);
        SaveFrame(window, "partial-panorama-banner.png");

        // Coverage that does not match the image's shape is still a problem.
        var changed = new List<string?>();
        editor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        scene.Haov = 360;
        scene.Vaov = 150;
        Assert.Contains(nameof(PanoramaEditorViewModel.CoverageBanner), changed);
        Assert.Contains(nameof(PanoramaEditorViewModel.Coverage), changed);
        Assert.True(editor.CoverageBannerIsWarning);
        Assert.Contains("different shape", editor.CoverageBanner);

        // Coverage that fits: the banner stays, but only says what the image covers.
        scene.Vaov = 90;
        Dispatcher.UIThread.RunJobs();
        Assert.False(editor.CoverageBannerIsWarning);
        Assert.Equal("Partial panorama: 360° wide by 90° tall.", editor.CoverageBanner);
        Assert.DoesNotContain("warning", banner.Classes);
        Assert.Equal(new PanoramaCoverage(360, 90, 0), editor.Coverage);

        scene.VOffset = -10;
        Assert.Equal("Partial panorama: 360° wide by 90° tall, centred 10° below the horizon.", editor.CoverageBanner);

        // The tour's defaults count too, and a full panorama gets no banner at all.
        scene.Haov = null;
        scene.Vaov = null;
        scene.VOffset = null;
        Assert.True(editor.CoverageBannerIsWarning);
        vm.Document.Default.Vaov = 90;
        Assert.False(editor.CoverageBannerIsWarning);

        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var full = vm.GetOrCreateEditor(vm.Document.Scenes["pano_sunset"]);
        Assert.Null(full.CoverageBanner);
        Assert.False(full.CoverageBannerIsWarning);
        window.Close();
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
