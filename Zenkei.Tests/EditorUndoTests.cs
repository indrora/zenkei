using Avalonia.Headless.XUnit;
using Xunit;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;

namespace Zenkei.Tests;

/// <summary>
/// End-to-end undo/redo through the real view-models (headless — no window), driving
/// the same commands the menus, toolbar, tree and canvas use.
/// </summary>
public class EditorUndoTests
{
    private static readonly string[] Panos =
        ["pano_sunset.jpg", "pano_arctic.jpg", "pano_forest.jpg"];

    /// <summary>
    /// A view-model with dialogs stubbed out.  <paramref name="pickQueue"/> supplies the
    /// result of each successive file-picker call.
    /// </summary>
    private static MainWindowViewModel NewEditor(Queue<string[]>? pickQueue = null)
    {
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(
                pickQueue is { Count: > 0 } ? pickQueue.Dequeue() : []),
            ShowErrorDelegate = (title, message) =>
                throw new Xunit.Sdk.XunitException($"Unexpected error dialog: {title}: {message}"),
        };
        return vm;
    }

    /// <summary>An editor holding the three test panoramas, saved state reset so it starts clean.</summary>
    private static async Task<MainWindowViewModel> NewEditorWithScenesAsync()
    {
        var picks = new Queue<string[]>();
        foreach (var pano in Panos)
            picks.Enqueue([TestData.File(pano)]);

        var vm = NewEditor(picks);
        foreach (var _ in Panos)
            await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        Assert.Equal(["pano_sunset", "pano_arctic", "pano_forest"], SceneIds(vm));
        return vm;
    }

    private static string[] SceneIds(MainWindowViewModel vm) => vm.Document.Scenes.Keys.ToArray();

    private static Scene SceneOf(MainWindowViewModel vm, string id) => vm.Document.Scenes[id];

    private static bool StoreHasImage(MainWindowViewModel vm, string key) =>
        vm.Document.Store!.GetImageBytes(key) != null;

    // ── Scenes ────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task AddScene_UndoRemovesItAndItsImage_RedoBringsBothBack()
    {
        var vm = NewEditor(new Queue<string[]>([[TestData.File("pano_sunset.jpg")]]));
        Assert.False(vm.IsDirty);

        await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        Assert.Equal(["pano_sunset"], SceneIds(vm));
        Assert.True(StoreHasImage(vm, "scenes/pano_sunset.jpg"));
        Assert.True(vm.IsDirty);
        Assert.Equal("_Undo Add Scene", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);

        Assert.Empty(vm.Document.Scenes);
        Assert.Empty(vm.SceneList.Scenes);
        Assert.False(StoreHasImage(vm, "scenes/pano_sunset.jpg"));
        Assert.Null(vm.SceneList.SelectedScene);
        Assert.Null(vm.Properties.Subject);
        Assert.False(vm.IsDirty); // back to the pristine new project

        vm.RedoCommand.Execute(null);

        Assert.Equal(["pano_sunset"], SceneIds(vm));
        Assert.True(StoreHasImage(vm, "scenes/pano_sunset.jpg"));
        Assert.Same(SceneOf(vm, "pano_sunset"), vm.SceneList.SelectedScene);
    }

    [AvaloniaFact]
    public async Task AddingSeveralImagesAtOnce_IsOneUndoStep()
    {
        var vm = NewEditor(new Queue<string[]>([Panos.Select(TestData.File).ToArray()]));

        await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.Document.Scenes.Count);
        Assert.Equal("_Undo Add 3 Scenes", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);
        Assert.Empty(vm.Document.Scenes);
    }

    [AvaloniaFact]
    public async Task RemoveScene_UndoRestoresPositionImageMarkersAndSelection()
    {
        var vm     = await NewEditorWithScenesAsync();
        var arctic = SceneOf(vm, "pano_arctic");
        arctic.Markers.Add(new InfoMarker { Text = "ice" });
        var bytes = vm.Document.Store!.GetImageBytes(arctic.Image);

        vm.SceneList.SelectedScene = arctic;
        vm.SceneList.RemoveSceneCommand.Execute(null);

        Assert.Equal(["pano_sunset", "pano_forest"], SceneIds(vm));
        Assert.False(StoreHasImage(vm, "scenes/pano_arctic.jpg"));
        // Selection falls to the scene that took the removed one's place.
        Assert.Same(SceneOf(vm, "pano_forest"), vm.SceneList.SelectedScene);

        vm.UndoCommand.Execute(null);

        Assert.Equal(["pano_sunset", "pano_arctic", "pano_forest"], SceneIds(vm));
        Assert.Equal(["pano_sunset", "pano_arctic", "pano_forest"],
            vm.SceneList.Scenes.Select(s => s.Id).ToArray());
        Assert.Same(bytes, vm.Document.Store.GetImageBytes("scenes/pano_arctic.jpg"));
        Assert.Equal("ice", Assert.IsType<InfoMarker>(Assert.Single(arctic.Markers)).Text);
        Assert.Same(arctic, vm.SceneList.SelectedScene);
    }

    [AvaloniaFact]
    public async Task ReusingARemovedScenesId_DoesNotCorruptUndo()
    {
        // Remove "pano_arctic", then add a different image that gets the same ID.
        var vm       = await NewEditorWithScenesAsync();
        var original = SceneOf(vm, "pano_arctic");
        var originalBytes = vm.Document.Store!.GetImageBytes(original.Image);

        vm.SceneList.SelectedScene = original;
        vm.SceneList.RemoveSceneCommand.Execute(null);

        var temp = TestData.NewTempDirectory();
        var impostorPath = Path.Combine(temp, "pano_arctic.jpg");
        File.Copy(TestData.File("pano_desert.jpg"), impostorPath);
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([impostorPath]);
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        var impostor = SceneOf(vm, "pano_arctic");
        Assert.NotSame(original, impostor);
        // The new scene must get its own editor, not the removed scene's.
        Assert.Same(impostor, vm.GetOrCreateEditor(impostor).Scene);

        vm.UndoCommand.Execute(null); // undo add of the impostor
        vm.UndoCommand.Execute(null); // undo removal of the original

        Assert.Same(original, SceneOf(vm, "pano_arctic"));
        Assert.Same(originalBytes, vm.Document.Store.GetImageBytes("scenes/pano_arctic.jpg"));
    }

    [AvaloniaFact]
    public async Task MoveScene_ChangesSavedOrder_AndUndoRestoresIt()
    {
        var vm = await NewEditorWithScenesAsync();
        vm.SceneList.SelectedScene = SceneOf(vm, "pano_forest");

        vm.SceneList.MoveSceneUpCommand.Execute(null);
        Assert.Equal(["pano_sunset", "pano_forest", "pano_arctic"], SceneIds(vm));

        vm.UndoCommand.Execute(null);
        Assert.Equal(["pano_sunset", "pano_arctic", "pano_forest"], SceneIds(vm));

        vm.RedoCommand.Execute(null);
        Assert.Equal(["pano_sunset", "pano_forest", "pano_arctic"], SceneIds(vm));
    }

    [AvaloniaFact]
    public async Task RenameScene_CarriesLinksFirstSceneImageAndOrder_AndUndoRevertsAll()
    {
        var vm     = await NewEditorWithScenesAsync();
        var sunset = SceneOf(vm, "pano_sunset");
        var arctic = SceneOf(vm, "pano_arctic");
        var link   = new SceneMarker { TargetScene = "pano_arctic" };
        var other  = new SceneMarker { TargetScene = "pano_forest" };
        sunset.Markers.Add(link);
        sunset.Markers.Add(other);
        vm.Document.Default.FirstScene = "pano_arctic";
        var editor = vm.GetOrCreateEditor(arctic);

        Assert.Null(vm.TryRenameScene(arctic, "north_pole"));

        Assert.Equal("north_pole", arctic.Id);
        Assert.Equal(["pano_sunset", "north_pole", "pano_forest"], SceneIds(vm)); // order kept
        Assert.Equal("north_pole", link.TargetScene);
        Assert.Equal("pano_forest", other.TargetScene);
        Assert.Equal("north_pole", vm.Document.Default.FirstScene);
        Assert.Equal("scenes/north_pole.jpg", arctic.Image);
        Assert.True(StoreHasImage(vm, "scenes/north_pole.jpg"));
        Assert.False(StoreHasImage(vm, "scenes/pano_arctic.jpg"));
        Assert.Equal("north_pole", editor.Title);
        Assert.Same(editor, vm.GetOrCreateEditor(arctic));

        vm.UndoCommand.Execute(null);

        Assert.Equal("pano_arctic", arctic.Id);
        Assert.Equal(["pano_sunset", "pano_arctic", "pano_forest"], SceneIds(vm));
        Assert.Equal("pano_arctic", link.TargetScene);
        Assert.Equal("pano_arctic", vm.Document.Default.FirstScene);
        Assert.Equal("scenes/pano_arctic.jpg", arctic.Image);
        Assert.True(StoreHasImage(vm, "scenes/pano_arctic.jpg"));
        Assert.False(StoreHasImage(vm, "scenes/north_pole.jpg"));
        Assert.Equal("pano_arctic", editor.Title);
    }

    [AvaloniaFact]
    public async Task RenameScene_RejectsBadIds_WithoutTouchingHistory()
    {
        var vm     = await NewEditorWithScenesAsync();
        var arctic = SceneOf(vm, "pano_arctic");
        var steps  = vm.UndoStack.UndoCount;

        Assert.NotNull(vm.TryRenameScene(arctic, ""));
        Assert.NotNull(vm.TryRenameScene(arctic, "has space"));
        Assert.NotNull(vm.TryRenameScene(arctic, "pano_sunset")); // already taken
        Assert.Null(vm.TryRenameScene(arctic, "pano_arctic"));    // unchanged: fine, no-op

        Assert.Equal(steps, vm.UndoStack.UndoCount);
        Assert.Equal("pano_arctic", arctic.Id);
    }

    [AvaloniaFact]
    public async Task ReplaceSceneImage_UndoRestoresTheOldBytes()
    {
        var vm     = await NewEditorWithScenesAsync();
        var sunset = SceneOf(vm, "pano_sunset");
        var before = vm.Document.Store!.GetImageBytes(sunset.Image)!;

        vm.FilePickerDelegate = (_, _) =>
            Task.FromResult<IEnumerable<string>>([TestData.File("pano_desert.jpg")]);
        vm.SceneList.SelectedScene = sunset;
        await vm.SceneList.ChangeSceneImageCommand.ExecuteAsync(null);

        var after = vm.Document.Store.GetImageBytes(sunset.Image)!;
        Assert.NotEqual(before.Length, after.Length);
        Assert.Equal("_Undo Replace Scene Image", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);
        Assert.Same(before, vm.Document.Store.GetImageBytes(sunset.Image));

        vm.RedoCommand.Execute(null);
        Assert.Same(after, vm.Document.Store.GetImageBytes(sunset.Image));
    }

    [AvaloniaFact]
    public async Task UnreadableImage_IsReported_NotThrown_AndAddsNothing()
    {
        string? shown = null;
        var vm = NewEditor(new Queue<string[]>([[Path.Combine(TestData.NewTempDirectory(), "missing.jpg")]]));
        vm.ShowErrorDelegate = (title, message) => { shown = message; return Task.CompletedTask; };

        await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        Assert.Contains("missing.jpg", shown);
        Assert.Empty(vm.Document.Scenes);
        Assert.False(vm.UndoStack.CanUndo);
    }

    // ── Markers ───────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task AddMarkerCommand_SelectsIt_UndoRemovesAndDeselects_RedoRestores()
    {
        var vm     = await NewEditorWithScenesAsync();
        var scene  = SceneOf(vm, "pano_sunset");
        var editor = vm.GetOrCreateEditor(scene);

        editor.AddInfoMarkerCommand.Execute(null);

        var marker = Assert.Single(scene.Markers);
        Assert.Same(marker, editor.SelectedMarker);
        Assert.Same(marker, vm.Properties.Subject);
        Assert.Equal("_Undo Add Marker", vm.UndoMenuHeader); // one step, not add + move

        vm.UndoCommand.Execute(null);

        Assert.Empty(scene.Markers);
        Assert.Null(editor.SelectedMarker);
        Assert.Same(scene, vm.Properties.Subject); // never left showing a deleted marker

        vm.RedoCommand.Execute(null);

        Assert.Same(marker, Assert.Single(scene.Markers));
        Assert.Same(marker, editor.SelectedMarker); // revealed
    }

    [AvaloniaFact]
    public async Task MarkersAddedRepeatedly_DoNotStackOnTheSameSpot()
    {
        var vm     = await NewEditorWithScenesAsync();
        var scene  = SceneOf(vm, "pano_sunset");
        var editor = vm.GetOrCreateEditor(scene);

        editor.AddInfoMarkerCommand.Execute(null);
        editor.AddSceneMarkerCommand.Execute(null);
        editor.AddLinkMarkerCommand.Execute(null);

        Assert.Equal(3, scene.Markers.Select(m => m.Coords).Distinct().Count());
    }

    [AvaloniaFact]
    public async Task DeleteMarker_FromAnyEntryPoint_IsUndoable()
    {
        var vm     = await NewEditorWithScenesAsync();
        var scene  = SceneOf(vm, "pano_sunset");
        var editor = vm.GetOrCreateEditor(scene);
        var a = new InfoMarker { Text = "a", Coords = new YawPitch(0.1, 1.0) };
        var b = new InfoMarker { Text = "b", Coords = new YawPitch(0.2, 1.0) };
        var c = new InfoMarker { Text = "c", Coords = new YawPitch(0.3, 1.0) };
        scene.Markers.Add(a);
        scene.Markers.Add(b);
        scene.Markers.Add(c);

        // 1. editor command (canvas Delete key, overlay button)
        editor.SelectedMarker = a;
        editor.DeleteSelectedMarkerCommand.Execute(null);
        // 2. Properties panel button
        editor.SelectedMarker = b;
        vm.Properties.DeleteSelectedMarkerCommand.Execute(null);
        // 3. tree context menu
        vm.SceneList.DeleteMarker(c, scene);

        Assert.Empty(scene.Markers);
        Assert.Null(editor.SelectedMarker);

        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);

        Assert.Equal([a, b, c], scene.Markers);
    }

    [AvaloniaFact]
    public async Task Undo_RevealsTheSceneAndMarkerItChanged()
    {
        var vm     = await NewEditorWithScenesAsync();
        var sunset = SceneOf(vm, "pano_sunset");
        var forest = SceneOf(vm, "pano_forest");
        var marker = new InfoMarker { Text = "before" };
        sunset.Markers.Add(marker);
        vm.UndoStack.Seal();
        marker.Text = "after";

        // Look at a different scene, then undo the text edit made in the first.
        vm.SceneList.SelectedScene = forest;
        vm.UndoCommand.Execute(null);

        Assert.Equal("before", marker.Text);
        Assert.Same(sunset, vm.SceneList.SelectedScene);
        Assert.Same(marker, vm.GetOrCreateEditor(sunset).SelectedMarker);
        Assert.Same(marker, vm.Properties.Subject);
    }

    // ── Modified flag / save point ────────────────────────────────────────────

    [AvaloniaFact]
    public async Task ModifiedFlag_TracksTheSavePoint_ThroughUndoAndRedo()
    {
        var vm    = await NewEditorWithScenesAsync();
        var scene = SceneOf(vm, "pano_sunset");
        var path  = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);

        await vm.SaveDocumentCommand.ExecuteAsync(null);
        Assert.False(vm.IsDirty);
        Assert.Equal("tour.zkp — Zenkei", vm.WindowTitle);

        scene.Title = "Golden Hour";
        Assert.True(vm.IsDirty);
        Assert.Equal("tour.zkp* — Zenkei", vm.WindowTitle);

        vm.UndoCommand.Execute(null);
        Assert.False(vm.IsDirty); // identical to the file again

        vm.RedoCommand.Execute(null);
        Assert.True(vm.IsDirty);

        await vm.SaveDocumentCommand.ExecuteAsync(null);
        Assert.False(vm.IsDirty);

        vm.UndoCommand.Execute(null);
        Assert.True(vm.IsDirty);  // now older than the file
    }

    [AvaloniaFact]
    public async Task Save_DoesNotAddAnUndoStep_ForItsFirstSceneFixUp()
    {
        var vm   = await NewEditorWithScenesAsync();
        var path = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);
        var steps = vm.UndoStack.UndoCount;

        await vm.SaveDocumentCommand.ExecuteAsync(null);

        Assert.Equal("pano_sunset", vm.Document.Default.FirstScene); // filled in by save
        Assert.Equal(steps, vm.UndoStack.UndoCount);
    }

    [AvaloniaFact]
    public async Task OpeningADocument_ClearsHistory_AndRoundTripsEdits()
    {
        var vm    = await NewEditorWithScenesAsync();
        var scene = SceneOf(vm, "pano_sunset");
        scene.Title = "Golden Hour";
        scene.Markers.Add(new SceneMarker
        {
            TargetScene = "pano_arctic",
            Text        = "North",
            Coords      = new YawPitch(0.25, 1.5),
        });
        var path = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);
        await vm.SaveDocumentCommand.ExecuteAsync(null);
        Assert.True(vm.UndoStack.CanUndo);

        vm.OpenDocumentFromPath(path);

        Assert.False(vm.UndoStack.CanUndo);
        Assert.False(vm.UndoStack.CanRedo);
        Assert.False(vm.IsDirty);
        Assert.Equal("_Undo", vm.UndoMenuHeader);

        var reopened = SceneOf(vm, "pano_sunset");
        Assert.NotSame(scene, reopened);
        Assert.Equal("Golden Hour", reopened.Title);
        var link = Assert.IsType<SceneMarker>(Assert.Single(reopened.Markers));
        Assert.Equal("pano_arctic", link.TargetScene);
        Assert.Equal("North", link.Text);

        // The reopened document is tracked: editing it is undoable again.
        reopened.Title = "Dusk";
        Assert.True(vm.IsDirty);
        vm.UndoCommand.Execute(null);
        Assert.Equal("Golden Hour", reopened.Title);
        Assert.False(vm.IsDirty);
    }

    [AvaloniaFact]
    public async Task RemovedSceneImages_AreNotWrittenToTheProjectFile()
    {
        var vm = await NewEditorWithScenesAsync();
        vm.SceneList.SelectedScene = SceneOf(vm, "pano_arctic");
        vm.SceneList.RemoveSceneCommand.Execute(null);
        var path = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);

        await vm.SaveDocumentCommand.ExecuteAsync(null);

        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        var entries = zip.Entries.Select(e => e.FullName).Order().ToArray();
        Assert.Equal(["scenes/pano_forest.jpg", "scenes/pano_sunset.jpg", "tour.yaml"], entries);
    }

    // ── Dialog-driven edits ───────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task ProjectSettings_IsOneUndoStep_AndCancelAddsNone()
    {
        var vm = await NewEditorWithScenesAsync();
        var steps = vm.UndoStack.UndoCount;

        // Cancelled dialog: writes nothing.
        vm.ProjectSettingsDialogDelegate = (_, _) => Task.FromResult(false);
        await vm.ProjectSettingsCommand.ExecuteAsync(null);
        Assert.Equal(steps, vm.UndoStack.UndoCount);

        // Accepted dialog: changes several fields, as ProjectSettingsDialog does on OK.
        vm.ProjectSettingsDialogDelegate = (doc, _) =>
        {
            doc.Information.Title  = "Harbour Walk";
            doc.Information.Author = "M.";
            doc.Default.HFov       = 95;
            doc.Default.FirstScene = "pano_forest";
            return Task.FromResult(true);
        };
        await vm.ProjectSettingsCommand.ExecuteAsync(null);

        Assert.Equal(steps + 1, vm.UndoStack.UndoCount);
        Assert.Equal("_Undo Edit Project Settings", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);

        Assert.Equal("Untitled Tour", vm.Document.Information.Title);
        Assert.Equal("", vm.Document.Information.Author);
        Assert.Equal(120.0, vm.Document.Default.HFov);
        Assert.Null(vm.Document.Default.FirstScene);
    }

    [AvaloniaFact]
    public async Task TourProperties_EditedThroughThePropertiesSubject_AreUndoable_AndTheSubjectFollowsUndo()
    {
        var vm = await NewEditorWithScenesAsync();
        var subject = new TourSubject(vm.Document);
        var notified = new List<string?>();
        subject.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        subject.Title = "Harbour Walk";
        Assert.Equal("_Undo Edit Tour Title", vm.UndoMenuHeader);

        notified.Clear();
        vm.UndoCommand.Execute(null);

        Assert.Equal("Untitled Tour", subject.Title);
        // The grid shows TourSubject, so it must hear about a change made by undo.
        Assert.Contains(nameof(TourSubject.Title), notified);
    }
}
