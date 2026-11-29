using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Services;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// The main window's menus, shortcuts and toolbar, and the view-model commands behind
/// them — checked through the real window on the headless platform.
/// </summary>
public class MenuAndToolbarTests
{
    private static async Task<(MainWindow Window, MainWindowViewModel Vm)> ShowEditorAsync(params string[] panos)
    {
        SettingsService.ClearRecentFiles(); // static, in-memory in tests: start each test clean
        var picks = new Queue<string[]>(panos.Select(p => new[] { TestData.File(p) }));
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        vm.FilePickerDelegate    = (_, _) => Task.FromResult<IEnumerable<string>>(picks.Count > 0 ? picks.Dequeue() : []);
        vm.ConfirmDialogDelegate = (_, _) => Task.FromResult(true);
        vm.ShowErrorDelegate     = (title, message) =>
            throw new Xunit.Sdk.XunitException($"Unexpected error dialog: {title}: {message}");
        window.Show();
        foreach (var _ in panos)
            await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
    }

    /// <summary>Every menu entry that does something (leaves; separators excluded).</summary>
    private static List<MenuItem> LeafMenuItems(Window window)
    {
        var menu = window.GetVisualDescendants().OfType<Menu>().First();
        var leaves = new List<MenuItem>();

        void Walk(MenuItem item)
        {
            var children = item.GetLogicalChildren().OfType<MenuItem>().ToList();
            if (children.Count == 0) leaves.Add(item);
            else children.ForEach(Walk);
        }

        foreach (var top in menu.GetLogicalChildren().OfType<MenuItem>())
            Walk(top);
        return leaves;
    }

    private static string HeaderOf(MenuItem item) => (item.Header?.ToString() ?? "").Replace("_", "");

    // ── Structure ─────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Menus_CoverTheWholeApplication()
    {
        var (window, _) = await ShowEditorAsync();
        var menu = window.GetVisualDescendants().OfType<Menu>().First();

        var top = menu.GetLogicalChildren().OfType<MenuItem>().Select(HeaderOf).ToArray();

        Assert.Equal(["File", "Edit", "View", "Scene", "Marker", "Project", "Help"], top);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EveryMenuEntry_IsWiredToACommand_AndAppearsOnlyOnce()
    {
        var (window, _) = await ShowEditorAsync();
        var leaves = LeafMenuItems(window)
            .Where(i => i.Name != "RecentFilesMenu") // filled at run time, empty here
            .ToList();

        Assert.True(leaves.Count >= 25, $"expected a full menu, found {leaves.Count} entries");
        Assert.All(leaves, i => Assert.True(i.Command != null, $"menu entry '{HeaderOf(i)}' has no command"));

        // The same command must not be listed in two menus (Undo/Redo captions are
        // dynamic, so compare commands rather than text).
        var duplicated = leaves.GroupBy(i => i.Command!).Where(g => g.Count() > 1)
            .Select(g => string.Join(" / ", g.Select(HeaderOf)));
        Assert.Empty(duplicated);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EveryShortcutShownInAMenu_ActuallyWorks()
    {
        // MenuItem.InputGesture only displays text.  Each one must be backed by a
        // window key binding that runs the same command — otherwise the menu lies.
        var (window, _) = await ShowEditorAsync();
        var bindings = window.KeyBindings;

        foreach (var item in LeafMenuItems(window).Where(i => i.InputGesture != null))
        {
            var gesture = item.InputGesture!;
            if (gesture is { Key: Key.F4, KeyModifiers: KeyModifiers.Alt }) continue; // handled by the OS

            var match = bindings.FirstOrDefault(b =>
                b.Gesture.Key == gesture.Key && b.Gesture.KeyModifiers == gesture.KeyModifiers);
            Assert.True(match != null, $"'{HeaderOf(item)}' shows {gesture} but no key binding exists");
            Assert.True(ReferenceEquals(match.Command, item.Command),
                $"'{HeaderOf(item)}' and its {gesture} binding run different commands");
        }

        // No gesture is bound twice.
        var clashes = bindings.GroupBy(b => (b.Gesture.Key, b.Gesture.KeyModifiers)).Where(g => g.Count() > 1);
        Assert.Empty(clashes);
        window.Close();
    }

    [AvaloniaFact]
    public async Task MenuBar_ClickingItsEmptyPart_ClosesTheOpenMenu()
    {
        // Avalonia leaves an open menu open when the bar itself is clicked beside the
        // last item (it closes for a click anywhere else); the window makes up for that.
        var (window, _) = await ShowEditorAsync();
        var menu = window.GetVisualDescendants().OfType<Menu>().First();
        var file = menu.GetLogicalChildren().OfType<MenuItem>().First();
        var last = menu.GetLogicalChildren().OfType<MenuItem>().Last();

        void Click(Avalonia.Point at)
        {
            window.MouseDown(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        var onFile   = file.TranslatePoint(new Avalonia.Point(10, 10), window)!.Value;
        var emptyBar = menu.TranslatePoint(new Avalonia.Point(menu.Bounds.Width - 30, menu.Bounds.Height / 2), window)!.Value;
        Assert.True(emptyBar.X > last.Bounds.Right + 50, "the test needs free space on the bar");

        Click(onFile);
        Assert.True(file.IsSubMenuOpen);

        Click(emptyBar);
        Assert.False(file.IsSubMenuOpen);
        Assert.False(menu.IsOpen);

        // The items themselves still work as before: open, then close on a second click.
        Click(onFile);
        Assert.True(file.IsSubMenuOpen);
        Click(onFile);
        Assert.False(file.IsSubMenuOpen);

        // And with nothing open, a click on the bar does nothing at all.
        Click(emptyBar);
        Assert.False(menu.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AddMarkerCommands_UsePlainToolbarIcons_NotMarkerBadges()
    {
        // The coloured, theme-following badges belong to markers.  The commands that
        // add them look like every other command: a plain Fluent icon.
        var (window, vm) = await ShowEditorAsync();
        System.Windows.Input.ICommand[] commands =
            [vm.AddInfoMarkerCommand, vm.AddSceneMarkerCommand, vm.AddLinkMarkerCommand, vm.AddAttachmentMarkerCommand];

        foreach (var command in commands)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Classes.Contains("tool") && ReferenceEquals(b.Command, command));
            Assert.Single(button.GetVisualDescendants().OfType<FluentIcons.Avalonia.SymbolIcon>());
            Assert.Empty(button.GetVisualDescendants().OfType<Zenkei.Controls.MarkerIconView>());

            var item = LeafMenuItems(window).Single(i => ReferenceEquals(i.Command, command));
            Assert.IsType<FluentIcons.Avalonia.SymbolIcon>(item.Icon);
        }

        // The four are told apart by their icons, and the menu and toolbar agree.
        var toolbar = commands.Select(c => window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Classes.Contains("tool") && ReferenceEquals(b.Command, c))
            .GetVisualDescendants().OfType<FluentIcons.Avalonia.SymbolIcon>().Single().Symbol).ToArray();
        var menu = commands.Select(c =>
            ((FluentIcons.Avalonia.SymbolIcon)LeafMenuItems(window).Single(i => ReferenceEquals(i.Command, c)).Icon!).Symbol).ToArray();
        Assert.Equal(4, toolbar.Distinct().Count());
        Assert.Equal(toolbar, menu);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Toolbar_ButtonsAllHaveACommandAndATooltip()
    {
        var (window, _) = await ShowEditorAsync();
        var tools = window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Classes.Contains("tool")).ToList();

        Assert.True(tools.Count >= 10, $"expected a real toolbar, found {tools.Count} buttons");
        Assert.All(tools, b =>
        {
            Assert.NotNull(b.Command);
            Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(b)?.ToString()));
        });
        window.Close();
    }

    // ── Enablement ────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task SceneAndMarkerCommands_AreDisabledUntilThereIsSomethingToActOn()
    {
        var (window, vm) = await ShowEditorAsync();

        Assert.False(vm.AddInfoMarkerCommand.CanExecute(null));
        Assert.False(vm.ZoomInCommand.CanExecute(null));
        Assert.False(vm.DeleteMarkerCommand.CanExecute(null));
        Assert.False(vm.NextSceneCommand.CanExecute(null));
        Assert.False(vm.SceneList.RenameSceneCommand.CanExecute(null));
        Assert.False(vm.SceneList.ShiftSceneHalfTurnCommand.CanExecute(null));
        Assert.False(vm.UndoCommand.CanExecute(null));

        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>(
            [TestData.File("pano_sunset.jpg"), TestData.File("pano_arctic.jpg")]);
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);

        Assert.True(vm.AddInfoMarkerCommand.CanExecute(null));
        Assert.True(vm.ZoomInCommand.CanExecute(null));
        Assert.True(vm.NextSceneCommand.CanExecute(null));
        Assert.True(vm.SceneList.RenameSceneCommand.CanExecute(null));
        Assert.True(vm.SceneList.ShiftSceneHalfTurnCommand.CanExecute(null));
        Assert.True(vm.UndoCommand.CanExecute(null));
        Assert.False(vm.DeleteMarkerCommand.CanExecute(null)); // still no marker selected

        vm.AddInfoMarkerCommand.Execute(null);
        Assert.True(vm.DeleteMarkerCommand.CanExecute(null));
        window.Close();
    }

    // ── Shortcuts end to end ──────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task MarkerShortcuts_AddToTheCurrentScene_AndDeleteRemovesTheSelection()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg");
        var scene = vm.Document.Scenes["pano_sunset"];

        window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control);

        Assert.Equal(["info", "scene", "link"], scene.Markers.Select(m => m.Type).ToArray());
        Assert.IsType<LinkMarker>(vm.Properties.Subject);

        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);

        Assert.Equal(["info", "scene"], scene.Markers.Select(m => m.Type).ToArray());
        Assert.Same(scene, vm.Properties.Subject);

        // Nothing selected now: Delete must not take anything else with it.
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Equal(2, scene.Markers.Count);
        Assert.Single(vm.Document.Scenes);
        window.Close();
    }

    [AvaloniaFact]
    public async Task FileShortcuts_SaveAndSaveAs()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg");
        var dir   = TestData.NewTempDirectory();
        var asked = new List<string>();
        vm.SaveFilePickerDelegate = (_, _) =>
        {
            var path = Path.Combine(dir, $"tour{asked.Count + 1}.zkp");
            asked.Add(path);
            return Task.FromResult<string?>(path);
        };

        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(File.Exists(Path.Combine(dir, "tour1.zkp")));
        Assert.False(vm.IsDirty);

        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control); // has a path now: no prompt
        Dispatcher.UIThread.RunJobs();
        Assert.Single(asked);

        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        Assert.True(File.Exists(Path.Combine(dir, "tour2.zkp")));
        Assert.EndsWith("tour2.zkp", vm.Document.CurrentPath);
        window.Close();
    }

    [AvaloniaFact]
    public async Task SceneShortcuts_StepThroughScenes_Reorder_AndRename()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg", "pano_arctic.jpg", "pano_forest.jpg");
        string Current() => vm.SceneList.SelectedScene!.Id;
        vm.SceneList.SelectedScene = vm.Document.Scenes["pano_sunset"];

        window.KeyPressQwerty(PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal("pano_arctic", Current());
        window.KeyPressQwerty(PhysicalKey.PageUp, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.PageUp, RawInputModifiers.Control); // wraps round
        Assert.Equal("pano_forest", Current());

        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.Equal(["pano_sunset", "pano_forest", "pano_arctic"], vm.Document.Scenes.Keys.ToArray());

        vm.InputDialogDelegate = (_, _, current) => Task.FromResult<string?>(current + "_renamed");
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("pano_forest_renamed", Current());
        window.Close();
    }

    // ── Tabs ↔ selection ──────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task ActivatingAnEditorTab_MakesItsSceneTheCurrentOne()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg", "pano_arctic.jpg");
        var sunset = vm.Document.Scenes["pano_sunset"];
        var arctic = vm.Document.Scenes["pano_arctic"];
        var marker = new InfoMarker { Text = "hi", Coords = new YawPitch(0, 1.5) };
        sunset.Markers.Add(marker);
        vm.SceneList.SelectedScene = sunset;
        vm.GetOrCreateEditor(sunset).SelectedMarker = marker;
        vm.SceneList.SelectedScene = arctic; // look at the other scene…
        Assert.Same(arctic, vm.Properties.Subject);

        // What a click on the "pano_sunset" tab does.
        vm.DockFactory!.SetActiveDockable(vm.GetOrCreateEditor(sunset));

        Assert.Same(sunset, vm.SceneList.SelectedScene);
        Assert.Same(marker, vm.Properties.Subject); // that tab's marker selection is restored

        vm.AddSceneMarkerCommand.Execute(null);     // toolbar acts on the tab in front
        Assert.Equal(2, sunset.Markers.Count);
        Assert.Empty(arctic.Markers);
        window.Close();
    }

    // ── Zoom ──────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task ZoomCommands_ReachTheCanvasOfTheCurrentScene()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg");
        var editor = vm.GetOrCreateEditor(vm.Document.Scenes["pano_sunset"]);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(editor.PanZoomScale); // fit mode

        vm.ZoomActualCommand.Execute(null);
        Assert.Equal(1f, editor.PanZoomScale);

        window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);      // Ctrl++
        Assert.Equal(1.25f, editor.PanZoomScale!.Value, 3);
        window.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.Control);      // Ctrl+-
        Assert.Equal(1f, editor.PanZoomScale!.Value, 3);

        window.KeyPressQwerty(PhysicalKey.Digit0, RawInputModifiers.Control);     // Ctrl+0
        Assert.Null(editor.PanZoomScale);
        Assert.Equal("Fit", editor.ZoomLabel);
        window.Close();
    }

    // ── Recent files ──────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task RecentFiles_ListOpenedAndSavedProjects_NewestFirst_AndFillTheMenu()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg");
        var dir = TestData.NewTempDirectory();
        var a = Path.Combine(dir, "a_tour.zkp");
        var b = Path.Combine(dir, "b.zkp");
        Assert.False(vm.HasRecentFiles);

        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(a);
        await vm.SaveDocumentAsCommand.ExecuteAsync(null);
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(b);
        await vm.SaveDocumentAsCommand.ExecuteAsync(null);
        Assert.Equal([b, a], vm.RecentFiles.ToArray());

        await vm.OpenRecentCommand.ExecuteAsync(a);
        Assert.Equal(a, vm.Document.CurrentPath);
        Assert.Equal([a, b], vm.RecentFiles.ToArray()); // moved to the top, not duplicated

        var menu = window.FindControl<MenuItem>("RecentFilesMenu")!;
        var entries = menu.Items.OfType<MenuItem>().Select(i => i.Header?.ToString() ?? "").ToArray();
        // Underscores in names are escaped so they are not swallowed as access keys.
        Assert.Equal(["_1 a__tour.zkp", "_2 b.zkp", "_Clear Recent Files"], entries);
        Assert.True(menu.IsEnabled);

        vm.ClearRecentFilesCommand.Execute(null);
        Assert.False(vm.HasRecentFiles);
        Assert.Empty(menu.Items);
        window.Close();
    }

    [AvaloniaFact]
    public async Task OpeningARecentFileThatIsGone_SaysSo_AndDropsItFromTheList()
    {
        var (window, vm) = await ShowEditorAsync();
        var gone = Path.Combine(TestData.NewTempDirectory(), "gone.zkp");
        SettingsService.AddRecentFile(gone);
        Assert.Equal([gone], vm.RecentFiles.ToArray());
        string? shown = null;
        vm.ShowErrorDelegate = (title, message) => { shown = title; return Task.CompletedTask; };

        await vm.OpenRecentCommand.ExecuteAsync(gone);

        Assert.Equal("File not found", shown);
        Assert.Empty(vm.RecentFiles);
        window.Close();
    }

    // ── Status bar / about / exit ─────────────────────────────────────────────

    [AvaloniaFact]
    public async Task StatusBar_ShowsWhereTheProjectIsAndHowBig_NotTheWindowTitleAgain()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg");
        Assert.Equal("Not saved yet  ·  1 scene, 0 markers", vm.StatusText);

        var changed = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.StatusText)) changed++; };
        vm.AddInfoMarkerCommand.Execute(null);
        vm.AddLinkMarkerCommand.Execute(null);

        Assert.Equal("Not saved yet  ·  1 scene, 2 markers", vm.StatusText);
        Assert.True(changed >= 2);

        var path = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);
        await vm.SaveDocumentCommand.ExecuteAsync(null);
        Assert.StartsWith(path, vm.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public void AboutDialog_ShowsAVersion()
    {
        var version = AboutDialog.VersionText();
        Assert.False(string.IsNullOrWhiteSpace(version));
        Assert.DoesNotContain("+", version); // no build-metadata suffix

        var dialog = new AboutDialog();
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Zenkei", texts);
        Assert.Contains($"Version {version}", texts);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Exit_ClosesTheWindow_AfterConfirmingUnsavedChanges()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg");
        Assert.True(vm.IsDirty);
        var closed = false;
        window.Closed += (_, _) => closed = true;

        var asked = 0;
        vm.ConfirmDialogDelegate = (_, _) => { asked++; return Task.FromResult(false); }; // "keep editing"
        vm.ExitCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, asked);
        Assert.False(closed);

        vm.ConfirmDialogDelegate = (_, _) => { asked++; return Task.FromResult(true); };  // "discard"
        vm.ExitCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, asked);
        Assert.True(closed);
    }
}
