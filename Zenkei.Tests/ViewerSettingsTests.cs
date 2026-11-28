using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Editing;
using Zenkei.Models;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Per-scene viewer settings, the pre-cache threshold and the memory read-out.
/// </summary>
public class ViewerSettingsTests
{
    // ── Per-scene viewer settings ─────────────────────────────────────────────

    private static Scene SceneWithViewerSettings() => new()
    {
        Id = "lobby", Title = "Lobby", Author = "A. Photographer",
        MinHFov = 40, MaxHFov = 110,
        MinYaw = -90, MaxYaw = 90, MinPitch = -30, MaxPitch = 45,
        AutoRotate = -2.5, AutoRotateInactivityDelay = 3000,
        Compass = true, NorthOffset = 135,
        HorizonPitch = 1.5, HorizonRoll = -2,
    };

    [Fact]
    public void ViewerSettings_RoundTripThroughTheProjectFile()
    {
        var doc = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        doc.Scenes["lobby"] = SceneWithViewerSettings();
        doc.Scenes["plain"] = new Scene { Id = "plain", Title = "Plain" };

        var yaml  = TourYamlSerializer.Serialize(doc);
        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(yaml);
        var loaded = TourYamlSerializer.LoadFromStore(store);

        var lobby = loaded.Scenes["lobby"];
        Assert.Equal("A. Photographer", lobby.Author);
        Assert.Equal(40, lobby.MinHFov);
        Assert.Equal(110, lobby.MaxHFov);
        Assert.Equal(-90, lobby.MinYaw);
        Assert.Equal(90, lobby.MaxYaw);
        Assert.Equal(-30, lobby.MinPitch);
        Assert.Equal(45, lobby.MaxPitch);
        Assert.Equal(-2.5, lobby.AutoRotate);
        Assert.Equal(3000, lobby.AutoRotateInactivityDelay);
        Assert.True(lobby.Compass);
        Assert.Equal(135, lobby.NorthOffset);
        Assert.Equal(1.5, lobby.HorizonPitch);
        Assert.Equal(-2, lobby.HorizonRoll);

        // A scene that sets none of them stays exactly as before in the file…
        var plainYaml = yaml[yaml.IndexOf("plain:", StringComparison.Ordinal)..];
        foreach (var key in new[] { "author", "minHfov", "maxYaw", "autoRotate", "compass", "northOffset", "horizonRoll" })
            Assert.DoesNotContain(key + ":", plainYaml);

        // …and loads with everything unset.
        var plain = loaded.Scenes["plain"];
        Assert.Null(plain.Author);
        Assert.Null(plain.MinHFov);
        Assert.Null(plain.AutoRotate);
        Assert.Null(plain.Compass); // not set: follows the tour's default
    }

    [Fact]
    public void ViewerSettings_AreExportedUnderPannellumsNames_OnlyWhenSet()
    {
        var doc = new TourDocument();
        doc.Scenes["lobby"] = SceneWithViewerSettings();
        doc.Scenes["plain"] = new Scene { Id = "plain", Title = "Plain" };
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        var scenes = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json")))
            .RootElement.GetProperty("scenes");
        var lobby = scenes.GetProperty("lobby");
        Assert.Equal("A. Photographer", lobby.GetProperty("author").GetString());
        Assert.Equal(40, lobby.GetProperty("minHfov").GetDouble());
        Assert.Equal(110, lobby.GetProperty("maxHfov").GetDouble());
        Assert.Equal(-90, lobby.GetProperty("minYaw").GetDouble());
        Assert.Equal(45, lobby.GetProperty("maxPitch").GetDouble());
        Assert.Equal(-2.5, lobby.GetProperty("autoRotate").GetDouble());
        Assert.Equal(3000, lobby.GetProperty("autoRotateInactivityDelay").GetDouble());
        Assert.True(lobby.GetProperty("compass").GetBoolean());
        Assert.Equal(135, lobby.GetProperty("northOffset").GetDouble());
        Assert.Equal(1.5, lobby.GetProperty("horizonPitch").GetDouble());
        Assert.Equal(-2, lobby.GetProperty("horizonRoll").GetDouble());

        var plain = scenes.GetProperty("plain");
        foreach (var key in new[] { "author", "minHfov", "maxHfov", "minYaw", "autoRotate", "compass", "northOffset", "horizonPitch" })
            Assert.False(plain.TryGetProperty(key, out _), $"unset '{key}' must not be exported");
    }

    [Fact]
    public void ViewerSettings_AreUndoable()
    {
        var stack = new UndoStack();
        var doc   = new TourDocument();
        var scene = new Scene { Id = "lobby" };
        doc.Scenes[scene.Id] = scene;
        new DocumentChangeTracker(stack, () => { }).Attach(doc);

        scene.AutoRotate = 2;
        scene.Compass    = true;
        scene.MinPitch   = -20;

        Assert.Equal(3, stack.UndoCount);
        stack.Undo();
        stack.Undo();
        stack.Undo();
        Assert.Null(scene.AutoRotate);
        Assert.Null(scene.Compass);
        Assert.Null(scene.MinPitch);
    }

    [AvaloniaFact]
    public async Task OptionalNumberCell_WritesTheNumber_AndClearingItUnsetsTheValue()
    {
        // The field-of-view override is a double?: typing sets it, emptying the box
        // must put it back to "use the tour default" (it used to be impossible to clear).
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 900 };
        vm.FilePickerDelegate    = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        vm.ConfirmDialogDelegate = (_, _) => Task.FromResult(true);
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var scene = vm.Document.Scenes["pano_sunset"];

        // The override is the only degrees cell with the default 0–360 range.  Unset, it
        // shows the tour's field of view (120°) as its placeholder.
        var cell = window.GetVisualDescendants().OfType<PropertiesView>().Single()
            .GetVisualDescendants().OfType<NumericUpDown>()
            .Single(n => n.Minimum == 0 && n.Maximum == 360 && n.PlaceholderText == "120");
        Assert.Null(cell.Value);

        cell.Value = 95;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(95, scene.HFov);
        vm.UndoStack.Seal(); // two quick edits to one field would otherwise be one undo step

        cell.Value = null;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(scene.HFov);

        vm.UndoCommand.Execute(null); // un-clear
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(95, scene.HFov);
        Assert.Equal(95, cell.Value);
        window.Close();
    }

    // ── Pre-cache threshold ───────────────────────────────────────────────────

    [Fact]
    public void PreCache_SkipsImagesBelowTheThreshold()
    {
        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };

        // 4096 × 2048 ≈ 8.4 MP
        var bigKey = ZipProjectStore.ImageKeyFor("big", ".jpg");
        store.PutImageBytes(bigKey, File.ReadAllBytes(TestData.File("pano_sunset.jpg")));
        doc.Scenes["big"] = new Scene { Id = "big", Image = bigKey };

        // 1024 × 512 ≈ 0.5 MP
        var smallKey = ZipProjectStore.ImageKeyFor("small", ".jpg");
        store.PutImageBytes(smallKey, ImageScaler.ScaleDown(File.ReadAllBytes(TestData.File("pano_sunset.jpg")), 1024, 80)!);
        doc.Scenes["small"] = new Scene { Id = "small", Image = smallKey };

        // Unreadable header: size unknown, so it is warmed to be safe.
        var oddKey = ZipProjectStore.ImageKeyFor("odd", ".jpg");
        store.PutImageBytes(oddKey, "definitely not an image, but long enough"u8.ToArray());
        doc.Scenes["odd"] = new Scene { Id = "odd", Image = oddKey };

        doc.Scenes["empty"] = new Scene { Id = "empty" }; // no image at all

        string[] Ids(double minMegapixels) =>
            MainWindowViewModel.ScenesWorthPreCaching(doc, minMegapixels).Select(s => s.Id).ToArray();

        Assert.Equal(["big", "small", "odd"], Ids(0));   // 0 = everything with an image
        Assert.Equal(["big", "odd"], Ids(2));
        Assert.Equal(["odd"], Ids(50));
    }

    // ── Memory read-out ───────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task MemoryReadout_BreaksDownProcessBitmapsAndProjectData()
    {
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]),
        };
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        vm.UpdateMemoryUsage();

        // Status bar: total plus the two parts that the project drives.
        Assert.Matches(@"^\d+ MB  ·  bitmaps \d+ MB  ·  project \d+ MB$", vm.MemoryUsageText);
        Assert.StartsWith("Process working set:", vm.ProcessMemoryText);
        Assert.StartsWith(".NET managed heap:", vm.ManagedMemoryText);
        Assert.StartsWith("Decoded bitmaps:", vm.CacheMemoryText);
        Assert.Contains("Project images: 1 ·", vm.StoreMemoryText);
        Assert.Contains("Other project data:", vm.StoreMemoryText);
        Assert.Equal("Undo history: 1 step", vm.HistoryMemoryText);

        vm.UndoCommand.Execute(null);
        vm.UpdateMemoryUsage();
        Assert.Equal("Undo history: 0 steps · 1 to redo", vm.HistoryMemoryText);
        Assert.Contains("Project images: 0 ·", vm.StoreMemoryText);
    }

    [Fact]
    public void StoreStats_SeparateSceneImagesFromEverythingElse()
    {
        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml("information: {}");
        store.PutImageBytes("scenes/a.jpg", new byte[1000]);
        store.PutImageBytes("scenes/b.jpg", new byte[500]);
        store.PutImageBytes("attachments/x.pdf", new byte[300]);

        var stats = store.GetStats();

        Assert.Equal(2, stats.ImageCount);
        Assert.Equal(1500, stats.ImageBytes);
        Assert.Equal(2, stats.OtherCount); // manifest + attachment
        Assert.Equal(stats.ImageBytes + stats.OtherBytes, stats.TotalBytes);
    }
}
