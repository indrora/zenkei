using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Editing;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Services;
using Zenkei.Storage;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Export options and dialog, the exported page's scene list, and web links that open
/// in an embedded window.
/// </summary>
public class ExportExperienceTests
{
    // ── Web links: label + embed mode ─────────────────────────────────────────

    [Fact]
    public void LinkLabelAndEmbedMode_RoundTripThroughTheProjectFile()
    {
        var doc   = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        scene.Markers.Add(new LinkMarker { Url = "https://example.org/a", Text = "Opening hours", Embed = true });
        scene.Markers.Add(new LinkMarker { Url = "https://example.org/b" });
        doc.Scenes[scene.Id] = scene;

        var yaml = TourYamlSerializer.Serialize(doc);
        // Only the embedded link mentions it, so older files and plain links are unchanged.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(yaml, "embed:"));

        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(yaml);
        var links = TourYamlSerializer.LoadFromStore(store).Scenes["lobby"].Markers.Cast<LinkMarker>().ToArray();

        Assert.Equal("Opening hours", links[0].Text);
        Assert.True(links[0].Embed);
        Assert.Null(links[1].Text);
        Assert.False(links[1].Embed);
    }

    [Fact]
    public void LinkLabelAndEmbedMode_AreUndoable()
    {
        var stack = new UndoStack();
        var doc   = new TourDocument();
        var scene = new Scene { Id = "lobby" };
        var link  = new LinkMarker { Url = "https://example.org" };
        scene.Markers.Add(link);
        doc.Scenes[scene.Id] = scene;
        new DocumentChangeTracker(stack, () => { }).Attach(doc);

        link.Embed = true;
        Assert.Equal("Change Link Mode", stack.UndoDescription);
        link.Text = "Hours";
        Assert.Equal("Edit Link Label", stack.UndoDescription);

        stack.Undo();
        stack.Undo();
        Assert.False(link.Embed);
        Assert.Null(link.Text);
    }

    [AvaloniaFact]
    public void ExplorerRow_ShowsALinksLabel_AndFallsBackToItsHost()
    {
        var scene = new Scene { Id = "lobby" };
        var link  = new LinkMarker { Url = "https://www.example.org/visit" };
        scene.Markers.Add(link);
        var row = new MarkerItemNode(link, scene, new MainWindowViewModel().SceneList);

        Assert.Equal("www.example.org", row.Label);

        link.Text  = "Opening hours";
        link.Embed = true;

        Assert.Equal("Opening hours", row.Label);
        Assert.Contains("embedded window", row.Detail);
    }

    // ── Image scaling ─────────────────────────────────────────────────────────

    [Fact]
    public void ImageScaler_ShrinksToTheRequestedWidth_KeepingTheAspectRatio()
    {
        var source = File.ReadAllBytes(TestData.File("pano_sunset.jpg")); // 4096 × 2048

        var scaled = ImageScaler.ScaleDown(source, 1000, quality: 85);

        Assert.NotNull(scaled);
        using var bitmap = SKBitmap.Decode(scaled);
        Assert.Equal(1000, bitmap.Width);
        Assert.Equal(500, bitmap.Height);
        Assert.True(scaled.Length < source.Length);
    }

    [Fact]
    public void ImageScaler_LeavesSmallEnoughImagesAlone_UnlessToldToReencode()
    {
        var source = File.ReadAllBytes(TestData.File("pano_sunset.jpg"));

        Assert.Null(ImageScaler.ScaleDown(source, 4096, 90));  // already that size
        Assert.Null(ImageScaler.ScaleDown(source, 8192, 90));  // never enlarged

        var same = ImageScaler.ScaleDown(source, 8192, 90, always: true);
        Assert.NotNull(same);
        using var bitmap = SKBitmap.Decode(same);
        Assert.Equal(4096, bitmap.Width);
    }

    [Fact]
    public void ImageScaler_ReturnsNull_ForDataItCannotDecode()
    {
        Assert.Null(ImageScaler.ScaleDown([], 100, 90));
        Assert.Null(ImageScaler.ScaleDown("not an image at all"u8.ToArray(), 100, 90, always: true));
    }

    // ── Exporter ──────────────────────────────────────────────────────────────

    private static TourDocument ThreeSceneTour()
    {
        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };
        doc.Information.Title  = "Harbour Walk";
        doc.Information.Author = "M.";
        foreach (var name in new[] { "pano_sunset", "pano_arctic", "pano_forest" })
        {
            var bytes = File.ReadAllBytes(TestData.File(name + ".jpg"));
            var key   = ZipProjectStore.ImageKeyFor(name, ".jpg");
            store.PutImageBytes(key, bytes);
            doc.Scenes[name] = new Scene { Id = name, Title = name.Replace("pano_", ""), Image = key };
        }
        var first = doc.Scenes["pano_sunset"];
        first.Markers.Add(new LinkMarker { Url = "https://example.org/hours", Text = "Opening hours", Embed = true, Coords = new YawPitch(0, 1.3) });
        first.Markers.Add(new LinkMarker { Url = "https://www.example.org/",                          Coords = new YawPitch(0, 1.8) });
        return doc;
    }

    private static JsonElement ReadTour(string outDir) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement;

    [Fact]
    public void Export_Defaults_KeepOriginalImages_AutoLoad_AndAddASceneListWithThumbnails()
    {
        var doc    = ThreeSceneTour();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        // Originals go out byte for byte.
        Assert.Equal(
            File.ReadAllBytes(TestData.File("pano_sunset.jpg")),
            File.ReadAllBytes(Path.Combine(outDir, "images", "pano_sunset.jpg")));

        var tour = ReadTour(outDir);
        Assert.True(tour.GetProperty("default").GetProperty("autoLoad").GetBoolean());
        Assert.True(tour.GetProperty("zenkei").GetProperty("sceneList").GetBoolean());
        Assert.Equal("Harbour Walk", tour.GetProperty("zenkei").GetProperty("title").GetString());
        Assert.Equal("M.", tour.GetProperty("zenkei").GetProperty("author").GetString());

        foreach (var id in doc.Scenes.Keys)
        {
            Assert.Equal($"thumbs/{id}.jpg", tour.GetProperty("scenes").GetProperty(id).GetProperty("zkThumb").GetString());
            using var thumb = SKBitmap.Decode(Path.Combine(outDir, "thumbs", id + ".jpg"));
            Assert.Equal(320, thumb.Width);
            Assert.Equal(160, thumb.Height);
        }

        var html = File.ReadAllText(Path.Combine(outDir, "index.html"));
        Assert.Contains("id=\"zk-panel\"", html);
        Assert.Contains("id=\"zk-embed\"", html);
        Assert.Contains("<title>Harbour Walk</title>", html);
        // Plain UTF-8: no byte-order mark in front of the markup or the JSON.
        Assert.Equal((byte)'<', File.ReadAllBytes(Path.Combine(outDir, "index.html"))[0]);
        Assert.Equal((byte)'{', File.ReadAllBytes(Path.Combine(outDir, "tour.json"))[0]);
    }

    [Fact]
    public void Export_WithASizeLimit_ScalesWidePanoramasDown()
    {
        var doc    = ThreeSceneTour();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        var log    = new List<string>();

        PannellumExporter.Export(doc, outDir, log: log.Add,
            options: new ExportOptions { MaxImageWidth = 2048, JpegQuality = 80 });

        using var image = SKBitmap.Decode(Path.Combine(outDir, "images", "pano_sunset.jpg"));
        Assert.Equal(2048, image.Width);
        Assert.Equal(1024, image.Height);
        Assert.Equal("images/pano_sunset.jpg",
            ReadTour(outDir).GetProperty("scenes").GetProperty("pano_sunset").GetProperty("panorama").GetString());
        Assert.Contains(log, line => line.Contains("scaled to 2048"));
    }

    [Fact]
    public void Export_OptionsOff_LeaveOutAutoLoadAndTheSceneList()
    {
        var doc    = ThreeSceneTour();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir, options: new ExportOptions { AutoLoad = false, SceneList = false });

        var tour = ReadTour(outDir);
        Assert.False(tour.GetProperty("default").TryGetProperty("autoLoad", out _));
        Assert.False(tour.GetProperty("zenkei").GetProperty("sceneList").GetBoolean());
        Assert.False(tour.GetProperty("scenes").GetProperty("pano_sunset").TryGetProperty("zkThumb", out _));
        Assert.False(Directory.Exists(Path.Combine(outDir, "thumbs")));
    }

    [Fact]
    public void Export_ASingleSceneTour_GetsNoSceneList()
    {
        var doc = ThreeSceneTour();
        doc.Scenes.Remove("pano_arctic");
        doc.Scenes.Remove("pano_forest");
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        Assert.False(ReadTour(outDir).GetProperty("zenkei").GetProperty("sceneList").GetBoolean());
        Assert.False(Directory.Exists(Path.Combine(outDir, "thumbs")));
    }

    [Fact]
    public void Export_EmbeddedLinks_AreMarkedForThePage_PlainLinksOpenANewTab()
    {
        var doc    = ThreeSceneTour();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        var spots = ReadTour(outDir).GetProperty("scenes").GetProperty("pano_sunset").GetProperty("hotSpots")
            .EnumerateArray().ToArray();

        // Embedded: no "URL" (Pannellum would open a tab), "zkEmbed" for index.html instead.
        Assert.Equal("https://example.org/hours", spots[0].GetProperty("zkEmbed").GetString());
        Assert.False(spots[0].TryGetProperty("URL", out _));
        Assert.Equal("Opening hours", spots[0].GetProperty("text").GetString());

        // Plain: "URL", and the site name as tooltip when there is no label.
        Assert.Equal("https://www.example.org/", spots[1].GetProperty("URL").GetString());
        Assert.False(spots[1].TryGetProperty("zkEmbed", out _));
        Assert.Equal("www.example.org", spots[1].GetProperty("text").GetString());
    }

    // ── Export command + dialog ───────────────────────────────────────────────

    private static async Task<MainWindowViewModel> EditorWithScenesAsync()
    {
        var picks = new Queue<string[]>([[TestData.File("pano_sunset.jpg")], [TestData.File("pano_arctic.jpg")]]);
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(picks.Dequeue()),
            ShowErrorDelegate  = (title, message) =>
                throw new Xunit.Sdk.XunitException($"Unexpected error dialog: {title}: {message}"),
        };
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        return vm;
    }

    [AvaloniaFact]
    public async Task ExportCommand_UsesTheDialogsChoices_RemembersThem_AndRevealsTheFolder()
    {
        var vm     = await EditorWithScenesAsync();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "site");
        ExportRequest? offered = null;
        var sceneCount = 0;
        string? revealed = null;
        vm.RevealFolderDelegate = folder => revealed = folder;
        vm.ExportDialogDelegate = (suggested, count) =>
        {
            offered    = suggested;
            sceneCount = count;
            return Task.FromResult<ExportRequest?>(new ExportRequest(
                outDir,
                new ExportOptions { MaxImageWidth = 2048, JpegQuality = 70, AutoLoad = false, SceneList = true },
                OpenFolderWhenDone: true));
        };

        await vm.ExportCommand.ExecuteAsync(null);

        Assert.Equal(2, sceneCount);
        Assert.Equal("", offered!.OutputDirectory); // unsaved project: nothing to suggest
        using (var image = SKBitmap.Decode(Path.Combine(outDir, "images", "pano_sunset.jpg")))
            Assert.Equal(2048, image.Width);
        Assert.False(ReadTour(outDir).GetProperty("default").TryGetProperty("autoLoad", out _));
        Assert.Equal(outDir, revealed);

        // Next time the dialog starts from these choices and this folder.
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.Equal(outDir, offered.OutputDirectory);
        Assert.Equal(2048, offered.Options.MaxImageWidth);
        Assert.Equal(70, offered.Options.JpegQuality);
        Assert.False(offered.Options.AutoLoad);
        Assert.Equal(2048, SettingsService.Current.ExportMaxImageWidth);

        // Leave the shared in-memory settings as other tests expect them.
        SettingsService.Current.ExportMaxImageWidth = null;
        SettingsService.Current.ExportJpegQuality   = 90;
        SettingsService.Current.ExportAutoLoad      = true;
    }

    [AvaloniaFact]
    public async Task ExportCommand_Cancelled_WritesNothing()
    {
        var vm = await EditorWithScenesAsync();
        var revealed = false;
        vm.RevealFolderDelegate = _ => revealed = true;
        vm.ExportDialogDelegate = (_, _) => Task.FromResult<ExportRequest?>(null);

        await vm.ExportCommand.ExecuteAsync(null);

        Assert.False(revealed);
        Assert.False(vm.IsProgressVisible);
    }

    [AvaloniaFact]
    public async Task ExportDialog_SuggestsAFolderBesideASavedProject()
    {
        var vm   = await EditorWithScenesAsync();
        var dir  = TestData.NewTempDirectory();
        var path = Path.Combine(dir, "harbour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);
        await vm.SaveDocumentCommand.ExecuteAsync(null);
        ExportRequest? offered = null;
        vm.ExportDialogDelegate = (suggested, _) => { offered = suggested; return Task.FromResult<ExportRequest?>(null); };

        await vm.ExportCommand.ExecuteAsync(null);

        Assert.Equal(Path.Combine(dir, "harbour-web"), offered!.OutputDirectory);
    }

    [AvaloniaFact]
    public void ExportDialog_ReturnsWhatWasChosen_AndNeedsAFolder()
    {
        var folder = Path.Combine(TestData.NewTempDirectory(), "site");
        var dialog = new ExportDialog(new ExportRequest("", ExportOptions.Default, OpenFolderWhenDone: false), sceneCount: 3);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var buttons   = dialog.GetVisualDescendants().OfType<Button>().ToList();
        var export    = buttons.Single(b => Equals(b.Content, "Export"));
        var folderBox = dialog.GetVisualDescendants().OfType<TextBox>().First(t => !string.IsNullOrEmpty(t.PlaceholderText));
        var size      = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        var quality   = dialog.GetVisualDescendants().OfType<NumericUpDown>().Single();
        var checks    = dialog.GetVisualDescendants().OfType<CheckBox>().ToList();

        Assert.False(export.IsEnabled);          // no folder yet
        Assert.Equal(0, size.SelectedIndex);     // original size
        Assert.False(quality.IsEnabled);         // nothing is re-encoded, so quality is moot
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "3 scenes");

        folderBox.Text     = folder;
        size.SelectedIndex = 2;                  // up to 4096 px
        quality.Value      = 75;
        checks.Single(c => Equals(c.Content, "Include a scene list")).IsChecked = false;
        checks.Single(c => Equals(c.Content, "Open the folder when finished")).IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(export.IsEnabled);
        Assert.True(quality.IsEnabled);

        // Keep a picture of the dialog when ZENKEI_TEST_ARTIFACTS is set.
        if (Environment.GetEnvironmentVariable("ZENKEI_TEST_ARTIFACTS") is { Length: > 0 } artifacts)
        {
            Directory.CreateDirectory(artifacts);
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(dialog)
                ?.Save(Path.Combine(artifacts, "export-dialog.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }

        export.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var result = dialog.Result;
        Assert.NotNull(result);
        Assert.Equal(folder, result.OutputDirectory);
        Assert.Equal(4096, result.Options.MaxImageWidth);
        Assert.Equal(75, result.Options.JpegQuality);
        Assert.True(result.Options.AutoLoad);
        Assert.False(result.Options.SceneList);
        Assert.True(result.OpenFolderWhenDone);
    }

    [AvaloniaFact]
    public void ExportDialog_Cancelled_HasNoResult_AndWarnsAboutANonEmptyFolder()
    {
        var folder = TestData.NewTempDirectory();
        File.WriteAllText(Path.Combine(folder, "index.html"), "old export");
        var dialog = new ExportDialog(new ExportRequest(folder, new ExportOptions { MaxImageWidth = 2048 }, true), 1);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text != null && t.Text.Contains("not empty"));
        Assert.Equal(3, dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex); // 2048

        var cancel = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel"));
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Null(dialog.Result);
    }
}
