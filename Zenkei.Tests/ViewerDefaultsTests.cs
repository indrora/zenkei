using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Controls;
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
/// Tour-wide viewer defaults: the settings themselves, how scenes inherit and override
/// them, the reset-to-default cells, and the view frame drawn in the point editors.
/// </summary>
public class ViewerDefaultsTests
{
    private const string ResetClass = "resetToDefault";

    // ── The defaults themselves ───────────────────────────────────────────────

    [Fact]
    public void TourDefaults_RoundTripThroughTheProjectFile_AndAreOnlyWrittenWhenSet()
    {
        var doc = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        doc.Scenes["lobby"]   = new Scene { Id = "lobby", Title = "Lobby", Compass = false, MinPitch = -10 };
        doc.Scenes["terrace"] = new Scene { Id = "terrace", Title = "Terrace", Compass = true };
        doc.Scenes["plain"]   = new Scene { Id = "plain", Title = "Plain" };

        // Nothing set: the file's default section is what it always was.
        var before = TourYamlSerializer.Serialize(doc);
        var beforeDefaults = before[before.IndexOf("default:", StringComparison.Ordinal)..before.IndexOf("scenes:", StringComparison.Ordinal)];
        foreach (var key in new[] { "minHfov", "maxHfov", "minYaw", "maxPitch", "autoRotate", "compass", "northOffset", "horizonRoll" })
            Assert.DoesNotContain(key + ":", beforeDefaults);

        doc.Default.MinHFov = 45;
        doc.Default.MaxHFov = 110;
        doc.Default.MinYaw = -120;
        doc.Default.MaxYaw = 120;
        doc.Default.MinPitch = -40;
        doc.Default.MaxPitch = 60;
        doc.Default.AutoRotate = 1.5;
        doc.Default.AutoRotateInactivityDelay = 4000;
        doc.Default.Compass = true;
        doc.Default.NorthOffset = 90;
        doc.Default.HorizonPitch = 2;
        doc.Default.HorizonRoll = -1;

        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(TourYamlSerializer.Serialize(doc));
        var loaded = TourYamlSerializer.LoadFromStore(store);

        Assert.Equal(45, loaded.Default.MinHFov);
        Assert.Equal(110, loaded.Default.MaxHFov);
        Assert.Equal(-120, loaded.Default.MinYaw);
        Assert.Equal(120, loaded.Default.MaxYaw);
        Assert.Equal(-40, loaded.Default.MinPitch);
        Assert.Equal(60, loaded.Default.MaxPitch);
        Assert.Equal(1.5, loaded.Default.AutoRotate);
        Assert.Equal(4000, loaded.Default.AutoRotateInactivityDelay);
        Assert.True(loaded.Default.Compass);
        Assert.Equal(90, loaded.Default.NorthOffset);
        Assert.Equal(2, loaded.Default.HorizonPitch);
        Assert.Equal(-1, loaded.Default.HorizonRoll);

        // A scene's compass has three states: off and on are its own choice, absent follows the tour.
        Assert.False(loaded.Scenes["lobby"].Compass);
        Assert.True(loaded.Scenes["terrace"].Compass);
        Assert.Null(loaded.Scenes["plain"].Compass);
        Assert.Equal(-10, loaded.Scenes["lobby"].MinPitch);
        Assert.Null(loaded.Scenes["plain"].MinPitch); // inherited, not copied into the scene
    }

    [Fact]
    public void TourDefaults_GoIntoPannellumsDefaultSection_AndSceneOverridesIntoTheScene()
    {
        var doc = new TourDocument();
        doc.Default.MinPitch   = -40;
        doc.Default.MaxHFov    = 110;
        doc.Default.AutoRotate = 2;
        doc.Default.Compass    = true;
        doc.Scenes["lobby"] = new Scene { Id = "lobby", Title = "Lobby", Compass = false, MinPitch = -10 };
        doc.Scenes["plain"] = new Scene { Id = "plain", Title = "Plain" };
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");

        PannellumExporter.Export(doc, outDir);

        var tour = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement;
        // The viewer applies "default" to every scene and lets a scene's own value win.
        var defaults = tour.GetProperty("default");
        Assert.Equal(-40, defaults.GetProperty("minPitch").GetDouble());
        Assert.Equal(110, defaults.GetProperty("maxHfov").GetDouble());
        Assert.Equal(2, defaults.GetProperty("autoRotate").GetDouble());
        Assert.True(defaults.GetProperty("compass").GetBoolean());
        Assert.False(defaults.TryGetProperty("minYaw", out _)); // unset: left to the viewer

        var lobby = tour.GetProperty("scenes").GetProperty("lobby");
        Assert.Equal(-10, lobby.GetProperty("minPitch").GetDouble());
        Assert.False(lobby.GetProperty("compass").GetBoolean()); // turns the tour's compass off here

        var plain = tour.GetProperty("scenes").GetProperty("plain");
        Assert.False(plain.TryGetProperty("minPitch", out _));
        Assert.False(plain.TryGetProperty("compass", out _));
        Assert.False(plain.TryGetProperty("autoRotate", out _));
    }

    [Fact]
    public void TourDefaults_AreUndoable()
    {
        var stack = new UndoStack();
        var doc   = new TourDocument();
        new DocumentChangeTracker(stack, () => { }).Attach(doc);

        doc.Default.MinYaw = -90;
        Assert.Equal("Change Default Look Limit", stack.UndoDescription);
        doc.Default.Compass = true;
        Assert.Equal("Change Default Compass", stack.UndoDescription);

        stack.Undo();
        stack.Undo();
        Assert.Null(doc.Default.MinYaw);
        Assert.False(doc.Default.Compass);
    }

    [Fact]
    public void CopyFrom_TakesEveryValue_ButAssignsOnlyWhatDiffers()
    {
        var original = new TourDefaults { HFov = 100, MinPitch = -40, Compass = true, FirstScene = "lobby" };
        var copy = original.Clone();
        Assert.Equal(100, copy.HFov);
        Assert.Equal(-40, copy.MinPitch);
        Assert.True(copy.Compass);
        Assert.Equal("lobby", copy.FirstScene);

        copy.MinPitch = -30;       // changed
        copy.MaxYaw   = 90;        // newly set
        copy.Compass  = false;     // turned off
        Assert.Equal(-40, original.MinPitch); // independent objects

        var changed = new List<string?>();
        original.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        original.CopyFrom(copy);

        Assert.Equal(-30, original.MinPitch);
        Assert.Equal(90, original.MaxYaw);
        Assert.False(original.Compass);
        changed.Sort(StringComparer.Ordinal);
        Assert.Equal([nameof(TourDefaults.Compass), nameof(TourDefaults.MaxYaw), nameof(TourDefaults.MinPitch)], changed);
    }

    // ── Project Settings ──────────────────────────────────────────────────────

    [AvaloniaFact]
    public void ProjectSettings_ViewerDefaultsTab_EditsACopy_UntilOkIsClicked()
    {
        var doc = new TourDocument();
        doc.Default.MaxHFov = 110;
        var dialog = new ProjectSettingsDialog(doc, ["lobby"]);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var tabs = dialog.GetVisualDescendants().OfType<TabControl>().Single();
        Assert.Equal(["General", "Scene defaults", "Viewer"], tabs.Items.Cast<TabItem>().Select(t => t.Header).ToArray());
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();

        // One box per setting, in the same grid the Properties panel uses.
        var grid  = dialog.GetVisualDescendants().OfType<ZenkeiPropertyGrid>().Single();
        var boxes = grid.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
        Assert.Equal(15, boxes.Length); // field of view + the fourteen optional numbers
        Assert.Single(grid.GetVisualDescendants().OfType<CheckBox>()); // show compass

        // The one that is set (Widest View) offers a reset; the unset ones do not.
        Button[] Resets() => grid.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Classes.Contains(ResetClass) && b.IsVisible).ToArray();
        Assert.Single(Resets());

        var widest = boxes.Single(b => b.Value == 110);
        widest.Value = 100;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(100, dialog.WorkingDefaults.MaxHFov);
        Assert.Equal(110, doc.Default.MaxHFov); // the document is untouched so far

        Resets().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(dialog.WorkingDefaults.MaxHFov);
        Assert.Null(widest.Value);
        Assert.Empty(Resets());

        dialog.WorkingDefaults.MinPitch = -35; // as typing in its box does
        SaveFrame(dialog, "project-settings-viewer-defaults.png");

        var ok = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"));
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Null(doc.Default.MaxHFov);
        Assert.Equal(-35, doc.Default.MinPitch);
    }

    [AvaloniaFact]
    public void ProjectSettings_Cancelled_ChangesNothing()
    {
        var doc = new TourDocument();
        doc.Default.MaxHFov = 110;
        var changed = 0;
        doc.Default.PropertyChanged += (_, _) => changed++;
        var dialog = new ProjectSettingsDialog(doc, ["lobby"]);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        dialog.WorkingDefaults.MaxHFov = 90;
        dialog.WorkingDefaults.Compass = true;
        var cancel = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel"));
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal(110, doc.Default.MaxHFov);
        Assert.False(doc.Default.Compass);
        Assert.Equal(0, changed);
    }

    // ── Reset to default in the Properties panel ──────────────────────────────

    private static async Task<(MainWindow Window, MainWindowViewModel Vm, Scene Scene)> ShowEditorAsync()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 1700 };
        vm.FilePickerDelegate    = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        vm.ConfirmDialogDelegate = (_, _) => Task.FromResult(true);
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        return (window, vm, vm.Document.Scenes["pano_sunset"]);
    }

    private static T[] InProperties<T>(Window window) where T : Control =>
        window.GetVisualDescendants().OfType<PropertiesView>().Single()
            .GetVisualDescendants().OfType<T>().ToArray();

    private static Button[] VisibleResets(Window window) =>
        InProperties<Button>(window).Where(b => b.Classes.Contains(ResetClass) && b.IsVisible).ToArray();

    [AvaloniaFact]
    public async Task SceneSetting_ShowsTheTourDefaultWhileUnset_AndAResetButtonOnceChanged()
    {
        var (window, vm, scene) = await ShowEditorAsync();

        // Nothing overridden: no reset buttons, and boxes whose default is known say so.
        Assert.Empty(VisibleResets(window));
        // Field of view (the tour's 120°) and widest view (the viewer's own 120°).
        Assert.Equal(2, InProperties<NumericUpDown>(window).Count(n => n.PlaceholderText == "120"));
        Assert.Single(InProperties<NumericUpDown>(window), n => n.PlaceholderText == "50"); // narrowest view

        // A tour default set later shows up in the scene's (still empty) box.
        vm.Document.Default.MinPitch = -40;
        Dispatcher.UIThread.RunJobs();
        var lowest = InProperties<NumericUpDown>(window).Single(n => n.PlaceholderText == "-40");
        Assert.Null(lowest.Value);
        Assert.Empty(VisibleResets(window));

        // Override it: the reset button appears, naming what it goes back to.
        lowest.Value = -10;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(-10, scene.MinPitch);
        var reset = VisibleResets(window).Single();
        Assert.Equal("Reset to the default (-40°)", ToolTip.GetTip(reset));
        SaveFrame(window, "properties-reset-to-default.png");
        vm.UndoStack.Seal();

        reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(scene.MinPitch);
        Assert.Null(lowest.Value);
        Assert.Empty(VisibleResets(window));

        // Resetting is an ordinary edit: undo brings the override back, button and all.
        vm.UndoCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(-10, scene.MinPitch);
        Assert.Single(VisibleResets(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task SceneCompass_FollowsTheTourUntilSetHere_AndCanBeReset()
    {
        var (window, vm, scene) = await ShowEditorAsync();
        vm.Document.Default.Compass = true;
        Dispatcher.UIThread.RunJobs();

        // Unset: the box shows what is in effect (the tour's "on"), marked as the default.
        var box = InProperties<CheckBox>(window).Single();
        Assert.Null(scene.Compass);
        Assert.True(box.IsChecked);
        Assert.Equal("default", box.Content);
        Assert.Empty(VisibleResets(window));

        box.IsChecked = false; // this scene: no compass
        Dispatcher.UIThread.RunJobs();
        Assert.False(scene.Compass);
        Assert.Null(box.Content);
        Assert.Equal("_Undo Change Compass", vm.UndoMenuHeader);

        VisibleResets(window).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(scene.Compass);
        Assert.True(box.IsChecked); // back to showing the tour's setting
        Assert.Empty(VisibleResets(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task InheritedValue_IsTheTourDefaultOfTheSameName_ForScenesOnly()
    {
        var (window, vm, scene) = await ShowEditorAsync();
        vm.Document.Default.MaxYaw = 100;

        Assert.Equal(120.0, vm.Properties.InheritedValue(scene, nameof(Scene.HFov)));
        Assert.Equal(100.0, vm.Properties.InheritedValue(scene, nameof(Scene.MaxYaw)));
        Assert.Equal(-180.0, vm.Properties.InheritedValue(scene, nameof(Scene.MinYaw)));    // the viewer's own
        Assert.Null(vm.Properties.InheritedValue(scene, nameof(Scene.AutoRotate)));          // off: no number to show
        Assert.Equal(false, vm.Properties.InheritedValue(scene, nameof(Scene.Compass)));
        Assert.Null(vm.Properties.InheritedValue(scene, nameof(Scene.Title)));       // not an inherited setting
        Assert.Null(vm.Properties.InheritedValue(new InfoMarker(), nameof(Scene.HFov)));
        window.Close();
    }

    // ── View frame ────────────────────────────────────────────────────────────

    [Fact]
    public void ViewFrame_UsesTheScenesValues_ThenTheTours()
    {
        var defaults = new TourDefaults { HFov = 100, MinPitch = -40, MaxHFov = 110 };
        var scene    = new Scene { Id = "lobby", MinYaw = -90, MinPitch = -10 };

        var limits = ViewFrame.For(scene, defaults, withFieldOfView: false);
        Assert.Equal(new ViewFrame(-90, null, -10, null), limits);

        var full = ViewFrame.For(scene, defaults, withFieldOfView: true);
        Assert.Equal(100, full.HFov);     // the tour's
        Assert.Null(full.MinHFov);
        Assert.Equal(110, full.MaxHFov);

        scene.HFov = 80;
        Assert.Equal(80, ViewFrame.For(scene, defaults, withFieldOfView: true).HFov);

        Assert.True(ViewFrame.For(new Scene(), null, withFieldOfView: false).IsEmpty);
        // 90° across on a 16:9 screen is a little under 59° tall.
        Assert.Equal(58.7, ViewFrame.VerticalFov(90), 1);
    }

    [AvaloniaFact]
    public async Task PointEditor_ShowsTheOpeningViewsFrame_AndFollowsEdits()
    {
        var (window, vm, scene) = await ShowEditorAsync();

        // The scene's opening view: always has a field of view to show (the tour's 120°).
        var map = InProperties<YawPitchControl>(window).Single();
        Assert.Equal(new ViewFrame(null, null, null, null, HFov: 120), map.Frame);

        scene.MinYaw = -90; // typed into its box further down the panel
        scene.HFov   = 80;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new ViewFrame(-90, null, null, null, HFov: 80), map.Frame);

        // A tour default reaches it as well (the panel rebuilds its cells for that).
        vm.Document.Default.MaxPitch = 60;
        Dispatcher.UIThread.RunJobs();
        map = InProperties<YawPitchControl>(window).Single();
        Assert.Equal(new ViewFrame(-90, null, null, 60, HFov: 80), map.Frame);
        SaveFrame(window, "point-editor-view-frame.png");

        // A marker's position map shows where visitors can look, but no field of view.
        vm.GetOrCreateEditor(scene).AddInfoMarkerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        map = InProperties<YawPitchControl>(window).Single();
        Assert.Equal(new ViewFrame(-90, null, null, 60), map.Frame);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Canvas_IsToldWhenTheFrameChanges_ByTheSceneOrTheTour()
    {
        var (window, vm, scene) = await ShowEditorAsync();
        var editor = vm.GetOrCreateEditor(scene);
        var notified = 0;
        editor.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PanoramaEditorViewModel.ViewFrame)) notified++; };

        scene.MaxYaw = 100;
        Assert.Equal(1, notified);
        Assert.Equal(100, editor.ViewFrame.MaxYaw);

        vm.Document.Default.MinPitch = -30;
        Assert.Equal(2, notified);
        Assert.Equal(-30, editor.ViewFrame.MinPitch);

        scene.Title = "Not a view setting";
        vm.Document.Default.FirstScene = scene.Id;
        Assert.Equal(2, notified);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Canvas_DrawsTheFrameOnlyWhileShowVisibleAreaIsOn()
    {
        var remembered = SettingsService.Current.ShowViewFrameOnCanvas;
        try
        {
            var (window, vm, scene) = await ShowEditorAsync();
            scene.MaxPitch = 0; // nothing above the horizon is reachable: the top half is dimmed
            var editor = vm.GetOrCreateEditor(scene);
            var item   = window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(i => ReferenceEquals(i.Command, vm.ToggleViewFrameCommand));

            // A point in the sky, well above the horizon and away from the markers.
            var canvas = window.GetVisualDescendants().OfType<PanoramaCanvas>().Single();
            var probe  = canvas.TranslatePoint(new Point(canvas.Bounds.Width * 0.25, canvas.Bounds.Height * 0.5 - 40), window)!.Value;
            int Brightness()
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var stream = new MemoryStream();
                window.CaptureRenderedFrame()!.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                using var bitmap = SKBitmap.Decode(stream.ToArray());
                var c = bitmap.GetPixel((int)probe.X, (int)probe.Y);
                return c.Red + c.Green + c.Blue;
            }

            vm.ShowViewFrame = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(editor.ShowViewFrame);
            Assert.True(item.IsChecked);
            var dimmed = Brightness();

            item.Command!.Execute(null); // View ▸ Show Visible Area
            Assert.False(vm.ShowViewFrame);
            Assert.False(editor.ShowViewFrame);
            Assert.False(SettingsService.Current.ShowViewFrameOnCanvas); // remembered
            Dispatcher.UIThread.RunJobs();
            Assert.False(item.IsChecked);
            var plain = Brightness();

            Assert.True(plain > dimmed + 30, $"expected the sky to be brighter without the frame ({plain} vs {dimmed})");

            // The point editor in Properties keeps showing it either way.
            Assert.Equal(0, InProperties<YawPitchControl>(window).Single().Frame?.MaxPitch);
            window.Close();
        }
        finally
        {
            SettingsService.Current.ShowViewFrameOnCanvas = remembered;
        }
    }

    [AvaloniaFact]
    public void ViewFramePainter_ShadesWhatIsOutOfReach_AndFramesTheOpeningView()
    {
        // A 360 × 180 picture: one pixel per degree, so positions are easy to read.
        const int w = 360, h = 180;
        using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
        {
            context.FillRectangle(Brushes.White, new Rect(0, 0, w, h));
            ViewFramePainter.Draw(context, new Rect(0, 0, w, h),
                new ViewFrame(MinYaw: -90, MaxYaw: null, MinPitch: null, MaxPitch: 45, HFov: 60),
                centerYaw: 0, centerPitch: 0, ViewFramePainter.Style.Photo);
        }
        using var stream = new MemoryStream();
        target.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        using var bitmap = SKBitmap.Decode(stream.ToArray());

        static bool IsWhite(SKColor c) => c.Red > 245 && c.Green > 245 && c.Blue > 245;

        Assert.False(IsWhite(bitmap.GetPixel(40, 120)));   // yaw −140°: left of the limit, dimmed
        Assert.False(IsWhite(bitmap.GetPixel(200, 20)));   // pitch 70°: above the limit, dimmed
        Assert.True(IsWhite(bitmap.GetPixel(120, 120)));   // yaw −60°, pitch −30°: reachable, untouched
        Assert.True(IsWhite(bitmap.GetPixel(330, 150)));   // no right or lower limit was given

        // The opening view: 60° wide around the centre, so its sides are at x = 150 and 210.
        Assert.False(IsWhite(bitmap.GetPixel(150, 90)));
        Assert.False(IsWhite(bitmap.GetPixel(210, 90)));
        Assert.True(IsWhite(bitmap.GetPixel(180, 80)));    // inside the frame: clear

        // Limits given the wrong way round are not drawn at all.
        using var target2 = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        using (var context = target2.CreateDrawingContext())
        {
            context.FillRectangle(Brushes.White, new Rect(0, 0, w, h));
            ViewFramePainter.Draw(context, new Rect(0, 0, w, h),
                new ViewFrame(MinYaw: 90, MaxYaw: -90, MinPitch: null, MaxPitch: null),
                null, null, ViewFramePainter.Style.Photo);
        }
        using var stream2 = new MemoryStream();
        target2.Save(stream2, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        using var bitmap2 = SKBitmap.Decode(stream2.ToArray());
        Assert.True(IsWhite(bitmap2.GetPixel(20, 90)));
        Assert.True(IsWhite(bitmap2.GetPixel(340, 90)));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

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
