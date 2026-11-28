using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// The Explorer panel's view-model: the tour in the header, scenes at the top level of
/// the tree, markers beneath their scene.
/// </summary>
public class ExplorerTests
{
    private static async Task<MainWindowViewModel> NewEditorAsync(params string[] panos)
    {
        var picks = new Queue<string[]>(panos.Select(p => new[] { TestData.File(p) }));
        var vm = new MainWindowViewModel
        {
            FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(picks.Dequeue()),
        };
        foreach (var _ in panos)
            await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        return vm;
    }

    private static string[] RowIds(MainWindowViewModel vm) =>
        vm.SceneList.TreeNodes.Select(n => n.Label).ToArray();

    private static SceneItemNode RowOf(MainWindowViewModel vm, string id) =>
        vm.SceneList.TreeNodes.OfType<SceneItemNode>().Single(n => n.Label == id);

    // ── Header ────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Header_ShowsTourTitleAndSceneCount_AndFollowsEdits()
    {
        var vm = new MainWindowViewModel();
        Assert.Equal("Untitled Tour", vm.SceneList.TourTitle);
        Assert.Equal("No scenes", vm.SceneList.SceneSummary);
        Assert.False(vm.SceneList.HasScenes);

        var changed = new List<string?>();
        vm.SceneList.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.Document.Information.Title = "Harbour Walk";
        Assert.Equal("Harbour Walk", vm.SceneList.TourTitle);
        Assert.Contains(nameof(SceneListViewModel.TourTitle), changed);

        vm = await NewEditorAsync("pano_sunset.jpg");
        Assert.Equal("1 scene", vm.SceneList.SceneSummary);
        Assert.True(vm.SceneList.HasScenes);

        vm = await NewEditorAsync("pano_sunset.jpg", "pano_arctic.jpg");
        Assert.Equal("2 scenes", vm.SceneList.SceneSummary);
    }

    [AvaloniaFact]
    public async Task Header_FollowsTheTitleOfANewlyOpenedDocument()
    {
        var vm   = await NewEditorAsync("pano_sunset.jpg");
        vm.Document.Information.Title = "First";
        var path = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);
        await vm.SaveDocumentCommand.ExecuteAsync(null);
        var oldInfo = vm.Document.Information;

        Assert.True(vm.OpenDocumentFromPath(path, preCache: false));
        Assert.Equal("First", vm.SceneList.TourTitle);

        vm.Document.Information.Title = "Second";
        Assert.Equal("Second", vm.SceneList.TourTitle);

        oldInfo.Title = "Stale"; // the previous document no longer drives the header
        Assert.Equal("Second", vm.SceneList.TourTitle);
    }

    [AvaloniaFact]
    public async Task Header_HasASettingsButtonForProjectSettings_AndItsTitleIsPlainText()
    {
        var vm = await NewEditorAsync("pano_sunset.jpg");
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        // After Show: the window installs the real dialog when it gets its view-model.
        var opened = 0;
        vm.ProjectSettingsDialogDelegate = (_, _) => { opened++; return Task.FromResult(false); };

        var explorer = window.GetVisualDescendants().OfType<SceneListView>().Single();
        var header   = explorer.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == vm.SceneList.TourTitle);

        // The title is not inside a button: clicking it does nothing, and in particular
        // does not put the tour into the Properties panel.
        Assert.DoesNotContain(header.GetVisualAncestors(), a => a is Button);
        var subject = vm.Properties.Subject;

        // The settings button sits in the header's tool row and opens the dialog.
        var settings = explorer.GetVisualDescendants().OfType<Button>()
            .Single(b => ReferenceEquals(b.Command, vm.SceneList.ProjectSettingsCommand));
        Assert.Contains("headerTool", settings.Classes);
        Assert.Contains("Project settings", ToolTip.GetTip(settings)?.ToString());

        settings.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, opened);
        Assert.Same(subject, vm.Properties.Subject);

        // It moved here from the toolbar, rather than being offered twice.
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(),
            b => b.Classes.Contains("tool") && ReferenceEquals(b.Command, vm.ProjectSettingsCommand));
        window.Close();
    }

    // ── Tree ──────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Tree_ListsScenesAtTheTopLevel_AndStaysInDocumentOrder()
    {
        var vm = await NewEditorAsync("pano_sunset.jpg", "pano_arctic.jpg", "pano_forest.jpg");
        Assert.Equal(["pano_sunset", "pano_arctic", "pano_forest"], RowIds(vm));
        Assert.All(vm.SceneList.TreeNodes, n => Assert.IsType<SceneItemNode>(n));

        vm.SceneList.SelectedScene = vm.Document.Scenes["pano_forest"];
        vm.SceneList.MoveSceneUpCommand.Execute(null);
        Assert.Equal(["pano_sunset", "pano_forest", "pano_arctic"], RowIds(vm));
        Assert.Same(RowOf(vm, "pano_forest"), vm.SceneList.SelectedTreeNode); // selection survives the move

        vm.SceneList.RemoveSceneCommand.Execute(null);
        Assert.Equal(["pano_sunset", "pano_arctic"], RowIds(vm));

        vm.UndoCommand.Execute(null); // un-remove: back in the middle
        Assert.Equal(["pano_sunset", "pano_forest", "pano_arctic"], RowIds(vm));

        vm.UndoCommand.Execute(null); // un-move
        Assert.Equal(["pano_sunset", "pano_arctic", "pano_forest"], RowIds(vm));
        Assert.Equal(RowIds(vm), vm.Document.Scenes.Keys.ToArray());
    }

    [AvaloniaFact]
    public async Task SceneRow_ShowsItsTitleOnlyWhenItAddsToTheId_AndFlagsTheFirstScene()
    {
        var vm    = await NewEditorAsync("pano_sunset.jpg", "pano_arctic.jpg");
        var scene = vm.Document.Scenes["pano_sunset"];
        var row   = RowOf(vm, "pano_sunset");

        Assert.False(row.HasTitle); // title defaults to the ID: don't print it twice
        Assert.False(row.IsDefaultScene);

        scene.Title = "Golden Hour";
        Assert.True(row.HasTitle);
        Assert.Equal("Golden Hour", row.Title);

        row.SetAsFirstCommand.Execute(null);
        Assert.True(row.IsDefaultScene);
        Assert.False(RowOf(vm, "pano_arctic").IsDefaultScene);
        Assert.False(row.SetAsFirstCommand.CanExecute(null));

        Assert.Null(vm.TryRenameScene(scene, "dusk"));
        Assert.Equal("dusk", row.Label);
        Assert.True(row.IsDefaultScene); // the setting followed the rename
    }

    [AvaloniaFact]
    public async Task MarkerRows_SayWhatTheBadgeCannot_AndFollowEdits()
    {
        var vm    = await NewEditorAsync("pano_sunset.jpg");
        var scene = vm.Document.Scenes["pano_sunset"];
        var info  = new InfoMarker();
        var link  = new SceneMarker();
        var web   = new LinkMarker();
        scene.Markers.Add(info);
        scene.Markers.Add(link);
        scene.Markers.Add(web);
        var rows = RowOf(vm, "pano_sunset").Children.Cast<MarkerItemNode>().ToArray();

        // Nothing filled in yet: placeholders, not blank rows.
        Assert.Equal(["(no text)", "(no target scene)", "(no address)"], rows.Select(r => r.Label).ToArray());
        Assert.All(rows, r => Assert.True(r.IsPlaceholder));
        Assert.Equal(["info", "scene", "link"], rows.Select(r => r.MarkerType).ToArray());

        info.Text        = "The clock tower\nBuilt in 1890.";
        link.TargetScene = "pano_arctic";
        web.Url          = "https://www.example.org/visit?x=1";
        link.Marker      = "door";

        // No "→ " / "↗ " prefixes: the badge already shows the kind of marker.
        Assert.Equal(["The clock tower", "pano_arctic", "www.example.org"], rows.Select(r => r.Label).ToArray());
        Assert.All(rows, r => Assert.False(r.IsPlaceholder));
        Assert.Equal("door", rows[1].IconName);
        Assert.Contains("Built in 1890.", rows[0].Detail); // tooltip keeps the full text
    }

    [AvaloniaFact]
    public async Task SelectingAMarkerRow_SelectsTheMarkerInItsEditorAndInProperties()
    {
        var vm     = await NewEditorAsync("pano_sunset.jpg", "pano_arctic.jpg");
        var scene  = vm.Document.Scenes["pano_sunset"];
        var marker = new InfoMarker { Text = "hi" };
        scene.Markers.Add(marker);
        vm.SceneList.SelectedScene = vm.Document.Scenes["pano_arctic"];
        var row = RowOf(vm, "pano_sunset").Children.Single();

        vm.SceneList.SelectedTreeNode = row;

        Assert.Same(scene, vm.SceneList.SelectedScene);
        Assert.Same(marker, vm.GetOrCreateEditor(scene).SelectedMarker);
        Assert.Same(marker, vm.Properties.Subject);
        Assert.Same(row, vm.SceneList.SelectedTreeNode); // not bounced back to the scene row

        // Then picking the scene row itself goes back to the scene.
        vm.SceneList.SelectedTreeNode = RowOf(vm, "pano_sunset");
        Assert.Null(vm.GetOrCreateEditor(scene).SelectedMarker);
        Assert.Same(scene, vm.Properties.Subject);
    }
}
