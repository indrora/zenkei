using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Editing;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Bookmarked markers: the flag itself, and how the exported tour lists them under
/// their scene in the Scenes panel.
/// </summary>
public class BookmarkTests
{
    // ── The flag ──────────────────────────────────────────────────────────────

    [Fact]
    public void Bookmark_RoundTripsThroughTheProjectFile_AndOnlyBookmarkedMarkersMentionIt()
    {
        var doc   = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        scene.Markers.Add(new InfoMarker { Text = "Front desk", Bookmark = true });
        scene.Markers.Add(new InfoMarker { Text = "Coat rack" });
        doc.Scenes[scene.Id] = scene;

        var yaml = TourYamlSerializer.Serialize(doc);
        // Older files and ordinary markers stay as they were.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(yaml, "bookmark:"));

        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(yaml);
        var markers = TourYamlSerializer.LoadFromStore(store).Scenes["lobby"].Markers.ToArray();

        Assert.True(markers[0].Bookmark);
        Assert.False(markers[1].Bookmark);
    }

    [Fact]
    public void Bookmark_IsUndoable()
    {
        var stack  = new UndoStack();
        var doc    = new TourDocument();
        var scene  = new Scene { Id = "lobby" };
        var marker = new InfoMarker { Text = "Front desk" };
        scene.Markers.Add(marker);
        doc.Scenes[scene.Id] = scene;
        new DocumentChangeTracker(stack, () => { }).Attach(doc);

        marker.Bookmark = true;
        Assert.Equal("Change Bookmark", stack.UndoDescription);

        stack.Undo();
        Assert.False(marker.Bookmark);
        stack.Redo();
        Assert.True(marker.Bookmark);
    }

    [AvaloniaFact]
    public void ExplorerRow_FollowsTheMarkersBookmarkFlag()
    {
        var scene  = new Scene { Id = "lobby" };
        var marker = new InfoMarker { Text = "Front desk" };
        scene.Markers.Add(marker);
        var row = new MarkerItemNode(marker, scene, new MainWindowViewModel().SceneList);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.False(row.IsBookmark);
        marker.Bookmark = true;

        Assert.True(row.IsBookmark);
        Assert.Contains(nameof(MarkerItemNode.IsBookmark), changed);
    }

    [AvaloniaFact]
    public async Task PropertiesPanel_OffersBookmarkAsACheckBox_AndTickingItIsOneUndoStep()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 900 };
        vm.FilePickerDelegate    = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        vm.ConfirmDialogDelegate = (_, _) => Task.FromResult(true);
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        var scene = vm.Document.Scenes["pano_sunset"];
        vm.GetOrCreateEditor(scene).AddInfoMarkerCommand.Execute(null); // Properties now shows the marker
        Dispatcher.UIThread.RunJobs();
        var marker = scene.Markers.Single();

        // Bookmark is the info marker's only yes/no property.
        var box = window.GetVisualDescendants().OfType<PropertiesView>().Single()
            .GetVisualDescendants().OfType<CheckBox>().Single();
        Assert.False(box.IsChecked);

        box.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(marker.Bookmark);
        Assert.Equal("_Undo Change Bookmark", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(marker.Bookmark);
        Assert.False(box.IsChecked); // the cell follows the model
        window.Close();
    }

    // ── Labels ────────────────────────────────────────────────────────────────

    [Fact]
    public void BookmarkLabel_UsesTheMarkersOwnText_ThenWhatItLeadsTo_ThenItsKind()
    {
        var doc = new TourDocument();
        doc.Scenes["pier"]  = new Scene { Id = "pier", Title = "The Pier" };
        doc.Scenes["plain"] = new Scene { Id = "plain" };

        // Own text: first line only, trimmed, and cut short when very long.
        Assert.Equal("Front desk", PannellumExporter.BookmarkLabel(new InfoMarker { Text = "  Front desk \nOpen 9 to 5" }, doc));
        var longLabel = PannellumExporter.BookmarkLabel(new InfoMarker { Text = new string('x', 200) }, doc);
        Assert.Equal(60, longLabel.Length);
        Assert.EndsWith("…", longLabel);

        // Scene links: their label, else the destination's title, else its ID.
        Assert.Equal("Out to sea", PannellumExporter.BookmarkLabel(new SceneMarker { TargetScene = "pier", Text = "Out to sea" }, doc));
        Assert.Equal("The Pier",   PannellumExporter.BookmarkLabel(new SceneMarker { TargetScene = "pier" }, doc));
        Assert.Equal("plain",      PannellumExporter.BookmarkLabel(new SceneMarker { TargetScene = "plain" }, doc));
        Assert.Equal("gone",       PannellumExporter.BookmarkLabel(new SceneMarker { TargetScene = "gone" }, doc));

        // Web links: their label, else the site.
        Assert.Equal("Opening hours",   PannellumExporter.BookmarkLabel(new LinkMarker { Url = "https://example.org/h", Text = "Opening hours" }, doc));
        Assert.Equal("www.example.org", PannellumExporter.BookmarkLabel(new LinkMarker { Url = "https://www.example.org/h" }, doc));

        // Attachments: their label, else the file's name.
        Assert.Equal("map.pdf", PannellumExporter.BookmarkLabel(new AttachmentMarker { FileName = "map.pdf" }, doc));

        // Nothing to go on: say what kind of thing it is rather than leave a blank row.
        Assert.Equal("Point of interest", PannellumExporter.BookmarkLabel(new InfoMarker(), doc));
        Assert.Equal("Scene link",        PannellumExporter.BookmarkLabel(new SceneMarker(), doc));
        Assert.Equal("Attachment",        PannellumExporter.BookmarkLabel(new AttachmentMarker(), doc));
    }

    // ── Export ────────────────────────────────────────────────────────────────

    /// <summary>Two scenes; the first has two bookmarks and an ordinary marker, the second none.</summary>
    private static TourDocument TourWithBookmarks()
    {
        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };
        doc.Information.Title = "Harbour Walk";
        foreach (var name in new[] { "pano_sunset", "pano_arctic" })
        {
            var key = ZipProjectStore.ImageKeyFor(name, ".jpg");
            store.PutImageBytes(key, File.ReadAllBytes(TestData.File(name + ".jpg")));
            doc.Scenes[name] = new Scene { Id = name, Title = name.Replace("pano_", ""), Image = key };
        }
        var sunset = doc.Scenes["pano_sunset"];
        // Yaw 90° right, on the horizon (pitch is measured from straight up).
        sunset.Markers.Add(new InfoMarker  { Text = "The old lighthouse", Bookmark = true, Marker = "star",
                                             Coords = new YawPitch(Math.PI / 2, Math.PI / 2) });
        sunset.Markers.Add(new InfoMarker  { Text = "Not listed", Coords = new YawPitch(0, 1.0) });
        // 30° above the horizon, straight ahead.
        sunset.Markers.Add(new SceneMarker { TargetScene = "pano_arctic", Bookmark = true,
                                             Coords = new YawPitch(0, Math.PI / 3) });
        return doc;
    }

    private static JsonElement ReadTour(string outDir) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement;

    [Fact]
    public void Export_ListsEachScenesBookmarks_WithWhereToLookAndTheMarkersBadge()
    {
        var doc    = TourWithBookmarks();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        var scenes = ReadTour(outDir).GetProperty("scenes");
        var sunset = scenes.GetProperty("pano_sunset");
        var points = sunset.GetProperty("zkBookmarks").EnumerateArray().ToArray();
        Assert.Equal(2, points.Length); // the unbookmarked marker is not listed

        Assert.Equal("The old lighthouse", points[0].GetProperty("label").GetString());
        Assert.Equal(90, points[0].GetProperty("yaw").GetDouble(), 3);
        Assert.Equal(0,  points[0].GetProperty("pitch").GetDouble(), 3);
        Assert.Equal("zk-type-info zk-icon-star", points[0].GetProperty("badge").GetString());

        Assert.Equal("arctic", points[1].GetProperty("label").GetString()); // the destination's title
        Assert.Equal(0,  points[1].GetProperty("yaw").GetDouble(), 3);
        Assert.Equal(30, points[1].GetProperty("pitch").GetDouble(), 3);

        // The row's badge is the hot spot's own: same colour, same icon, same place.
        var spots = sunset.GetProperty("hotSpots").EnumerateArray().ToArray();
        Assert.Equal("zk-hotspot " + points[0].GetProperty("badge").GetString(), spots[0].GetProperty("cssClass").GetString());
        Assert.Equal("zk-hotspot " + points[1].GetProperty("badge").GetString(), spots[2].GetProperty("cssClass").GetString());
        Assert.Equal(points[0].GetProperty("yaw").GetDouble(), spots[0].GetProperty("yaw").GetDouble());

        // A scene without bookmarks carries no empty list.
        Assert.False(scenes.GetProperty("pano_arctic").TryGetProperty("zkBookmarks", out _));
    }

    [Fact]
    public void Export_ASingleSceneWithBookmarks_StillGetsTheScenesPanel()
    {
        var doc = TourWithBookmarks();
        doc.Scenes.Remove("pano_arctic");
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        var tour = ReadTour(outDir);
        Assert.True(tour.GetProperty("zenkei").GetProperty("sceneList").GetBoolean());
        Assert.Equal(2, tour.GetProperty("scenes").GetProperty("pano_sunset").GetProperty("zkBookmarks").GetArrayLength());
    }

    [Fact]
    public void Export_WithTheSceneListOff_LeavesBookmarksOut()
    {
        var doc    = TourWithBookmarks();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir, options: new ExportOptions { SceneList = false });

        var tour = ReadTour(outDir);
        Assert.False(tour.GetProperty("zenkei").GetProperty("sceneList").GetBoolean());
        Assert.False(tour.GetProperty("scenes").GetProperty("pano_sunset").TryGetProperty("zkBookmarks", out _));
    }

    [Fact]
    public void ExportedPage_HasTheExpandableSceneList()
    {
        var doc    = TourWithBookmarks();
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        var html = File.ReadAllText(Path.Combine(outDir, "index.html"));
        Assert.Contains("zkBookmarks", html);          // the page reads the list
        Assert.Contains("zk-expand", html);            // the chevron that opens a scene
        Assert.Contains("aria-expanded", html);
        Assert.Contains("viewer.lookAt(", html);       // same scene: turn to the bookmark
        Assert.Contains("viewer.loadScene(sceneId, point.pitch, point.yaw)", html); // other scene: arrive looking at it
        // The scene in view opens by itself until the visitor uses its chevron.
        Assert.Contains("id === current", html);
    }
}
