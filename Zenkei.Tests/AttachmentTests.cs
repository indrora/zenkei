using System.IO.Compression;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>Attachment markers: a file carried by a marker, previewable in the exported tour.</summary>
public class AttachmentTests
{
    private static string NewFile(string name, string content = "hello attachment")
    {
        var path = Path.Combine(TestData.NewTempDirectory(), name);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<(MainWindowViewModel Vm, Scene Scene)> EditorAsync()
    {
        var scenePicked = false;
        var vm = new MainWindowViewModel();
        vm.FilePickerDelegate = (_, _) =>
        {
            // First call adds the scene; later calls are answered per test.
            if (scenePicked) return Task.FromResult<IEnumerable<string>>([]);
            scenePicked = true;
            return Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        };
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        return (vm, vm.Document.Scenes["pano_sunset"]);
    }

    // ── Model / project file ──────────────────────────────────────────────────

    [Fact]
    public void Attachment_RoundTripsThroughTheProjectFile()
    {
        var doc   = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        scene.Markers.Add(new AttachmentMarker
        {
            File = "attachments/1a2b3c4d-plan.pdf", FileName = "Floor plan.pdf", Text = "Floor plan",
            Coords = new YawPitch(0.2, 1.4), Marker = "document",
        });
        doc.Scenes[scene.Id] = scene;

        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(TourYamlSerializer.Serialize(doc));
        var loaded = Assert.IsType<AttachmentMarker>(
            TourYamlSerializer.LoadFromStore(store).Scenes["lobby"].Markers.Single());

        Assert.Equal("attachment", loaded.Type);
        Assert.Equal("attachments/1a2b3c4d-plan.pdf", loaded.File);
        Assert.Equal("Floor plan.pdf", loaded.FileName);
        Assert.Equal("Floor plan", loaded.Text);
        Assert.Equal("document", loaded.Marker);
        Assert.Equal(new YawPitch(0.2, 1.4), loaded.Coords);
    }

    [Fact]
    public void AttachmentKeys_AreUnique_AndSafe()
    {
        var a = ZipProjectStore.NewAttachmentKey("Floor plan (v2).pdf");
        var b = ZipProjectStore.NewAttachmentKey("Floor plan (v2).pdf");

        Assert.NotEqual(a, b);
        Assert.StartsWith(ZipProjectStore.AttachmentPrefix, a);
        Assert.EndsWith("-Floor_plan__v2_.pdf", a);
        Assert.Matches("^attachments/[0-9a-f]{8}-[A-Za-z0-9._-]+$", a);
        Assert.Matches("^attachments/[0-9a-f]{8}-file$", ZipProjectStore.NewAttachmentKey("???"));
    }

    [Fact]
    public void Attachment_HasItsOwnBadge()
    {
        Assert.Contains("attachment", MarkerIconLibrary.MarkerTypes);
        Assert.Equal("attachment", MarkerIconLibrary.Resolve(new AttachmentMarker()).Name);
        Assert.NotEqual(MarkerIconLibrary.ColorsFor("info"), MarkerIconLibrary.ColorsFor("attachment"));
        Assert.NotEqual(MarkerIconLibrary.ColorsFor("link"), MarkerIconLibrary.ColorsFor("attachment"));
    }

    // ── Editor ────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task PickingAFile_CopiesItIntoTheProject_AsOneUndoStep()
    {
        var (vm, scene) = await EditorAsync();
        vm.AddAttachmentMarkerCommand.Execute(null);
        var marker = Assert.IsType<AttachmentMarker>(scene.Markers.Single());
        Assert.Same(marker, vm.Properties.Subject);
        Assert.Null(vm.Properties.DescribeAttachment(marker));

        var first = NewFile("brochure.pdf", new string('x', 3000));
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([first]);
        var steps = vm.UndoStack.UndoCount;
        await vm.Properties.PickAttachmentAsync(marker);

        Assert.Equal(steps + 1, vm.UndoStack.UndoCount);
        Assert.Equal("_Undo Change Attachment", vm.UndoMenuHeader);
        Assert.Equal("brochure.pdf", marker.FileName);
        Assert.Equal(File.ReadAllBytes(first), vm.Document.Store!.GetImageBytes(marker.File));
        Assert.Equal("brochure.pdf · 2 KB", vm.Properties.DescribeAttachment(marker));
        var firstKey = marker.File;

        // Replace it, then undo: the first file is still there to go back to.
        var second = NewFile("map.png", "png-ish");
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([second]);
        await vm.Properties.PickAttachmentAsync(marker);
        Assert.Equal("map.png", marker.FileName);

        vm.UndoCommand.Execute(null);
        Assert.Equal(firstKey, marker.File);
        Assert.Equal("brochure.pdf", marker.FileName);
        Assert.NotNull(vm.Document.Store.GetImageBytes(firstKey));

        vm.UndoCommand.Execute(null);
        Assert.Equal("", marker.File);
        Assert.Null(marker.FileName);
    }

    [AvaloniaFact]
    public async Task CancellingThePicker_OrAnUnreadableFile_ChangesNothing()
    {
        var (vm, scene) = await EditorAsync();
        vm.AddAttachmentMarkerCommand.Execute(null);
        var marker = (AttachmentMarker)scene.Markers.Single();
        var steps  = vm.UndoStack.UndoCount;

        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([]);
        await vm.Properties.PickAttachmentAsync(marker);

        string? error = null;
        vm.ShowErrorDelegate  = (title, _) => { error = title; return Task.CompletedTask; };
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(
            [Path.Combine(TestData.NewTempDirectory(), "gone.pdf")]);
        await vm.Properties.PickAttachmentAsync(marker);

        Assert.Equal("Could not attach file", error);
        Assert.Equal("", marker.File);
        Assert.Equal(steps, vm.UndoStack.UndoCount);
    }

    [AvaloniaFact]
    public async Task Save_WritesOnlyAttachmentsStillInUse_AndTheySurviveReopening()
    {
        var (vm, scene) = await EditorAsync();
        vm.AddAttachmentMarkerCommand.Execute(null);
        var marker = (AttachmentMarker)scene.Markers.Single();

        var replaced = NewFile("old.txt", "old");
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([replaced]);
        await vm.Properties.PickAttachmentAsync(marker);
        var oldKey = marker.File;

        var kept = NewFile("new.txt", "the new one");
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([kept]);
        await vm.Properties.PickAttachmentAsync(marker);
        var newKey = marker.File;

        var path = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);
        await vm.SaveDocumentCommand.ExecuteAsync(null);

        using (var zip = ZipFile.OpenRead(path))
        {
            var entries = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains(newKey, entries);
            Assert.DoesNotContain(oldKey, entries); // replaced: not shipped…
        }
        Assert.NotNull(vm.Document.Store!.GetImageBytes(oldKey)); // …but still undoable

        Assert.True(vm.OpenDocumentFromPath(path, preCache: false));
        var reopened = (AttachmentMarker)vm.Document.Scenes["pano_sunset"].Markers.Single();
        Assert.Equal("new.txt", reopened.FileName);
        Assert.Equal("the new one"u8.ToArray(), vm.Document.Store.GetImageBytes(reopened.File));
    }

    [AvaloniaFact]
    public async Task ExplorerRow_ShowsTheLabelOrFileName_AndAPlaceholderWhenEmpty()
    {
        var (vm, scene) = await EditorAsync();
        var marker = new AttachmentMarker();
        scene.Markers.Add(marker);
        var row = vm.SceneList.TreeNodes.OfType<SceneItemNode>().Single().Children.Cast<MarkerItemNode>().Single();

        Assert.Equal("(no file)", row.Label);
        Assert.True(row.IsPlaceholder);
        Assert.Equal("attachment", row.MarkerType);

        marker.FileName = "plan.pdf";
        marker.File     = "attachments/00000000-plan.pdf";
        Assert.Equal("plan.pdf", row.Label);
        Assert.False(row.IsPlaceholder);

        marker.Text = "Floor plan";
        Assert.Equal("Floor plan", row.Label);
    }

    [AvaloniaFact]
    public async Task Properties_OfferAChooseFileButton_ThatRunsThePicker()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        vm.FilePickerDelegate    = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        vm.ConfirmDialogDelegate = (_, _) => Task.FromResult(true);
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        vm.AddAttachmentMarkerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var marker = (AttachmentMarker)vm.Document.Scenes["pano_sunset"].Markers.Single();

        var properties = window.GetVisualDescendants().OfType<PropertiesView>().Single();
        var choose = properties.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Choose File…"));
        Assert.Contains(properties.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "(no file attached)");

        var file = NewFile("notes.txt", "some notes");
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([file]);
        choose.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        // The button starts the pick without awaiting it (the file is read off the UI
        // thread), so give it a moment to finish.
        for (var i = 0; i < 300 && marker.FileName == null; i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("notes.txt", marker.FileName);
        Assert.Contains(properties.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "notes.txt · 1 KB");
        window.Close();
    }

    [AvaloniaFact]
    public void OpeningALegacyProject_BringsItsAttachmentFilesIntoTheArchive()
    {
        var dir = TestData.NewTempDirectory();
        File.WriteAllText(Path.Combine(dir, "leaflet.txt"), "leaflet text");
        File.Copy(TestData.File("pano_sunset.jpg"), Path.Combine(dir, "pano.jpg"));
        var yml = Path.Combine(dir, "tour.yml");
        File.WriteAllText(yml,
            "scenes:\n" +
            "  lobby:\n" +
            "    image: pano.jpg\n" +
            "    title: Lobby\n" +
            "    markers:\n" +
            "      - type: attachment\n" +
            "        coords: [0.0, 1.5]\n" +
            "        file: leaflet.txt\n");
        var vm = new MainWindowViewModel();

        Assert.True(vm.OpenDocumentFromPath(yml, preCache: false));

        var marker = (AttachmentMarker)vm.Document.Scenes["lobby"].Markers.Single();
        Assert.StartsWith(ZipProjectStore.AttachmentPrefix, marker.File);
        Assert.Equal("leaflet.txt", marker.FileName);
        Assert.Equal("leaflet text"u8.ToArray(), vm.Document.Store!.GetImageBytes(marker.File));
    }

    // ── Export ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("photo.JPG",   "image")]
    [InlineData("clip.mp4",    "video")]
    [InlineData("voice.mp3",   "audio")]
    [InlineData("plan.pdf",    "frame")]
    [InlineData("notes.txt",   "frame")]
    [InlineData("archive.zip", "file")]
    [InlineData("noextension", "file")]
    [InlineData(null,          "file")]
    public void Export_ChoosesAPreviewKindFromTheFileType(string? fileName, string expected)
    {
        Assert.Equal(expected, PannellumExporter.AttachmentKind(fileName));
    }

    [Fact]
    public void Export_CopiesAttachments_AndDescribesThemForThePage()
    {
        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        var key   = ZipProjectStore.NewAttachmentKey("Floor plan.pdf");
        store.PutImageBytes(key, "%PDF-fake"u8.ToArray());
        scene.Markers.Add(new AttachmentMarker { File = key, FileName = "Floor plan.pdf", Text = "Floor plan", Coords = new YawPitch(0, 1.5) });
        scene.Markers.Add(new AttachmentMarker { File = key, FileName = "Floor plan.pdf",                      Coords = new YawPitch(1, 1.5) });
        scene.Markers.Add(new AttachmentMarker { File = "attachments/00000000-lost.png", FileName = "lost.png", Coords = new YawPitch(2, 1.5) });
        scene.Markers.Add(new AttachmentMarker { Coords = new YawPitch(3, 1.5) });
        doc.Scenes[scene.Id] = scene;
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        var log    = new List<string>();

        PannellumExporter.Export(doc, outDir, log: log.Add);

        // One copy, however many markers share the file.
        var exported = Directory.GetFiles(Path.Combine(outDir, "files")).Select(f => Path.GetFileName(f) ?? "").ToArray();
        Assert.Equal([Path.GetFileName(key)], exported);
        Assert.Contains(log, line => line.Contains("attachment not found") && line.Contains("lost.png"));

        var spots = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("scenes").GetProperty("lobby").GetProperty("hotSpots").EnumerateArray().ToArray();

        var attachment = spots[0].GetProperty("zkAttachment");
        Assert.Equal("files/" + Path.GetFileName(key), attachment.GetProperty("url").GetString());
        Assert.Equal("Floor plan.pdf", attachment.GetProperty("name").GetString());
        Assert.Equal("frame", attachment.GetProperty("kind").GetString());
        Assert.Equal("Floor plan", spots[0].GetProperty("text").GetString());
        Assert.Equal("zk-hotspot zk-type-attachment zk-icon-attachment", spots[0].GetProperty("cssClass").GetString());

        Assert.Equal("Floor plan.pdf", spots[1].GetProperty("text").GetString()); // no label: the file name
        Assert.False(spots[2].TryGetProperty("zkAttachment", out _));             // file missing: tooltip only
        Assert.Equal("Attachment", spots[3].GetProperty("text").GetString());     // nothing attached yet

        var html = File.ReadAllText(Path.Combine(outDir, "index.html"));
        Assert.Contains(".zk-type-attachment {", html);
        Assert.Contains("id=\"zk-embed-save\"", html);
    }
}
