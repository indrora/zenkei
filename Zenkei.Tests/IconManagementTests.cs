using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Managing a project's custom marker icons, and the destination picture shown for
/// scene links in Properties.
/// </summary>
public class IconManagementTests : IDisposable
{
    public void Dispose() => MarkerIconRenderer.Theme = MarkerIconTheme.Fluent;

    private static string IconFile() => Path.Combine(TestData.RepoRoot, "art", "fullIcon", "fullIcon32.png");

    /// <summary>An editor with two scenes, and the file picker answering with the icon image from then on.</summary>
    private static async Task<(MainWindowViewModel Vm, Scene Sunset, Scene Arctic)> EditorAsync()
    {
        var picks = new Queue<string[]>([[TestData.File("pano_sunset.jpg")], [TestData.File("pano_arctic.jpg")]]);
        var vm = new MainWindowViewModel();
        vm.FilePickerDelegate = (_, _) =>
            Task.FromResult<IEnumerable<string>>(picks.Count > 0 ? picks.Dequeue() : [IconFile()]);
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        return (vm, vm.Document.Scenes["pano_sunset"], vm.Document.Scenes["pano_arctic"]);
    }

    // ── Listing / importing ───────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task CustomIcons_ListEachIconWithHowManyMarkersUseIt()
    {
        var (vm, sunset, arctic) = await EditorAsync();
        Assert.Empty(vm.CustomIcons);

        var name = await vm.ImportCustomIconAsync(); // not assigned to anything
        Assert.Equal("fullicon32", name);
        Assert.Equal([new CustomIconInfo("fullicon32", 0)], vm.CustomIcons);
        Assert.Equal("Not used", vm.CustomIcons[0].UsageText);
        Assert.Equal("_Undo Import Marker Icon", vm.UndoMenuHeader);

        sunset.Markers.Add(new InfoMarker { Marker = "fullicon32" });
        arctic.Markers.Add(new LinkMarker { Marker = "FULLICON32" }); // names are case-insensitive
        Assert.Equal(2, vm.CustomIcons[0].UsageCount);
        Assert.Equal("Used by 2 markers", vm.CustomIcons[0].UsageText);
    }

    // ── Renaming ──────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Rename_UpdatesTheIconAndItsMarkers_AsOneUndoStep()
    {
        var (vm, sunset, arctic) = await EditorAsync();
        await vm.ImportCustomIconAsync();
        var a = new InfoMarker { Marker = "fullicon32" };
        var b = new SceneMarker { Marker = "fullicon32" };
        var other = new InfoMarker { Marker = "star" };
        sunset.Markers.Add(a);
        arctic.Markers.Add(b);
        arctic.Markers.Add(other);
        var steps = vm.UndoStack.UndoCount;

        Assert.Null(vm.TryRenameCustomIcon("fullicon32", "  Company Logo! ", out var newName));

        Assert.Equal("company-logo", newName);
        Assert.Equal(steps + 1, vm.UndoStack.UndoCount);
        Assert.Equal(["company-logo"], vm.Document.Icons.Keys.ToArray());
        Assert.Equal("icons/fullicon32.png", vm.Document.Icons["company-logo"]); // same file, new name
        Assert.Equal("company-logo", a.Marker);
        Assert.Equal("company-logo", b.Marker);
        Assert.Equal("star", other.Marker);
        Assert.NotNull(MarkerIconRenderer.CustomIconProvider!("company-logo"));
        Assert.Null(MarkerIconRenderer.CustomIconProvider("fullicon32"));

        vm.UndoCommand.Execute(null);
        Assert.Equal(["fullicon32"], vm.Document.Icons.Keys.ToArray());
        Assert.Equal("fullicon32", a.Marker);
        Assert.Equal("fullicon32", b.Marker);
    }

    [AvaloniaFact]
    public async Task Rename_RefusesNamesThatWouldClashOrAreEmpty_AndChangesNothing()
    {
        var (vm, _, _) = await EditorAsync();
        await vm.ImportCustomIconAsync(); // fullicon32
        await vm.ImportCustomIconAsync(); // fullicon32-2
        var steps = vm.UndoStack.UndoCount;

        Assert.Contains("already exists", vm.TryRenameCustomIcon("fullicon32", "fullicon32-2", out _));
        Assert.Contains("built-in",       vm.TryRenameCustomIcon("fullicon32", "Star", out _));
        Assert.Contains("at least one",   vm.TryRenameCustomIcon("fullicon32", " ?! ", out _));
        Assert.Contains("no custom icon", vm.TryRenameCustomIcon("nope", "x", out _));
        Assert.Null(vm.TryRenameCustomIcon("fullicon32", "FullIcon32", out _)); // same name: fine, no-op

        Assert.Equal(steps, vm.UndoStack.UndoCount);
        Assert.Equal(["fullicon32", "fullicon32-2"], vm.CustomIcons.Select(i => i.Name).ToArray());
    }

    // ── Removing ──────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Remove_PutsMarkersBackOnTheirDefaultIcon_AndUndoRestoresEverything()
    {
        var (vm, sunset, _) = await EditorAsync();
        await vm.ImportCustomIconAsync();
        var user  = new InfoMarker { Marker = "fullicon32" };
        var other = new InfoMarker { Marker = "flag" };
        sunset.Markers.Add(user);
        sunset.Markers.Add(other);

        vm.RemoveCustomIcon("fullicon32");

        Assert.Empty(vm.CustomIcons);
        Assert.Null(user.Marker);
        Assert.Equal("flag", other.Marker);
        Assert.Null(MarkerIconRenderer.CustomIconProvider!("fullicon32"));
        Assert.Equal("_Undo Remove Marker Icon", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);

        Assert.Equal("fullicon32", user.Marker);
        Assert.Equal([new CustomIconInfo("fullicon32", 1)], vm.CustomIcons);
        Assert.NotNull(MarkerIconRenderer.CustomIconProvider("fullicon32"));

        vm.RemoveCustomIcon("does-not-exist"); // harmless
        Assert.Single(vm.CustomIcons);
    }

    // ── Dialog ────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task MarkerIconsDialog_ListsIcons_AndItsButtonsActOnTheSelection()
    {
        var (vm, sunset, _) = await EditorAsync();
        await vm.ImportCustomIconAsync();
        sunset.Markers.Add(new InfoMarker { Marker = "fullicon32" });

        var dialog = new MarkerIconsDialog(vm);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var list   = dialog.GetVisualDescendants().OfType<ListBox>().Single();
        var remove = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Remove"));
        var rename = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Rename…"));
        Assert.Equal(1, list.ItemCount);
        Assert.False(remove.IsEnabled); // nothing selected yet
        Assert.False(rename.IsEnabled);
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Used by 1 marker");

        list.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.True(remove.IsEnabled);
        Assert.True(rename.IsEnabled);

        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(vm.CustomIcons);
        Assert.Equal(0, list.ItemCount);
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsVisible && t.Text != null && t.Text.StartsWith("This project has no custom icons"));
        dialog.Close();
    }

    // ── Scene-link destination picture in Properties ──────────────────────────

    [AvaloniaFact]
    public async Task SceneLink_ShowsAPictureOfItsDestination_InProperties()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 900 };
        var picks = new Queue<string[]>([[TestData.File("pano_sunset.jpg")], [TestData.File("pano_arctic.jpg")]]);
        vm.FilePickerDelegate    = (_, _) => Task.FromResult<IEnumerable<string>>(picks.Dequeue());
        vm.ConfirmDialogDelegate = (_, _) => Task.FromResult(true);
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        var sunset = vm.Document.Scenes["pano_sunset"];
        vm.SceneList.SelectedScene = sunset;
        vm.AddSceneMarkerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var link = (SceneMarker)sunset.Markers.Single();

        // The scene picker is the combo listing the two scene IDs; its preview sits below it.
        var properties = window.GetVisualDescendants().OfType<PropertiesView>().Single();
        var picker  = properties.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemCount == 2);
        var preview = picker.GetVisualParent()!.GetVisualDescendants().OfType<Image>().Single();
        Assert.Null(preview.Source); // no destination chosen yet
        Assert.False(preview.GetVisualParent()!.IsVisible);

        link.TargetScene = "pano_arctic";
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(preview.Source);
        Assert.Same(vm.Properties.SceneThumbnail("pano_arctic"), preview.Source);
        Assert.True(preview.GetVisualParent()!.IsVisible);

        Assert.Null(vm.Properties.SceneThumbnail("no_such_scene"));
        window.Close();
    }
}
