using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Controls;
using Zenkei.Models;
using Zenkei.PropertyGrid;
using Zenkei.Serialization;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// View limits that cannot work together are found and called out: in the model, in
/// the property grids, in the point editor and in the export log.
/// </summary>
public class ViewLimitTests
{
    // ── The checks ────────────────────────────────────────────────────────────

    [Fact]
    public void NothingIsWrong_WithUntouchedSettings()
    {
        Assert.Empty(ViewLimitCheck.ForTour(new TourDefaults()));
        Assert.Empty(ViewLimitCheck.ForScene(new Scene { Id = "lobby" }, new TourDefaults()));
        Assert.Empty(ViewLimitCheck.ForScene(new Scene { Id = "lobby" }, null));
        // Ordinary limits around the opening view are fine too.
        Assert.Empty(ViewLimitCheck.ForScene(
            new Scene { Id = "lobby", MinYaw = -90, MaxYaw = 90, MinPitch = -30, MaxPitch = 45, MinHFov = 40, MaxHFov = 110, HFov = 90 },
            new TourDefaults()));
    }

    [Fact]
    public void BoundsTheWrongWayRound_AreReportedOnBothOfThem()
    {
        var problems = ViewLimitCheck.ForScene(
            new Scene { Id = "lobby", MinYaw = 90, MaxYaw = 10, MinPitch = 20, MaxPitch = 20, MinHFov = 100, MaxHFov = 60, HFov = 80 },
            new TourDefaults());

        Assert.Equal("Leftmost yaw (90°) must be less than rightmost yaw (10°): as set, there is nowhere to look.",
            problems[nameof(Scene.MinYaw)]);
        Assert.Equal(problems[nameof(Scene.MinYaw)], problems[nameof(Scene.MaxYaw)]);
        Assert.StartsWith("Lowest pitch (20°) must be less than highest pitch (20°)", problems[nameof(Scene.MinPitch)]);
        Assert.Equal(problems[nameof(Scene.MinPitch)], problems[nameof(Scene.MaxPitch)]);
        Assert.Equal("Narrowest view (100°) is wider than widest view (60°).", problems[nameof(Scene.MinHFov)]);
        Assert.Equal(problems[nameof(Scene.MinHFov)], problems[nameof(Scene.MaxHFov)]);
        // The field of view is not blamed for limits that are themselves impossible.
        Assert.False(problems.ContainsKey(nameof(Scene.HFov)));
    }

    [Fact]
    public void AProblem_IsReportedWhereItCanBeFixed()
    {
        // The scene's own lower limit collides with the tour's upper limit: the scene's
        // box is the one to flag.  The tour's two defaults are fine with each other.
        var defaults = new TourDefaults { MaxYaw = 50 };
        var scene    = new Scene { Id = "lobby", MinYaw = 100 };

        var problems = ViewLimitCheck.ForScene(scene, defaults);
        Assert.Contains("must be less than rightmost yaw (50°)", problems[nameof(Scene.MinYaw)]);
        Assert.False(problems.ContainsKey(nameof(Scene.MaxYaw)));
        Assert.Empty(ViewLimitCheck.ForTour(defaults));

        // A conflict that is entirely the tour's is the tour's to report, not every scene's.
        defaults.MinYaw = 80;
        Assert.Equal(2, ViewLimitCheck.ForTour(defaults).Count);
        Assert.DoesNotContain(nameof(Scene.MaxYaw), ViewLimitCheck.ForScene(new Scene { Id = "plain" }, defaults).Keys);
    }

    [Fact]
    public void LimitsTooTightForTheNarrowestView_AreReported()
    {
        // 30° between the yaw limits, but the viewer's own narrowest view is 50°.
        var problems = ViewLimitCheck.ForScene(new Scene { Id = "lobby", MinYaw = -15, MaxYaw = 15 }, new TourDefaults());
        Assert.Contains("leave 30° from left to right, less than the narrowest view (50°)", problems[nameof(Scene.MinYaw)]);
        Assert.Equal(problems[nameof(Scene.MinYaw)], problems[nameof(Scene.MaxYaw)]);

        // Letting the view zoom in further makes it fit.
        Assert.Empty(ViewLimitCheck.ForScene(
            new Scene { Id = "lobby", MinYaw = -15, MaxYaw = 15, MinHFov = 20, HFov = 30 }, new TourDefaults { HFov = 30 }));
    }

    [Fact]
    public void AnOpeningFieldOfViewOutsideTheZoomLimits_IsReported()
    {
        var scene = new Scene { Id = "lobby", HFov = 150 }; // the viewer's widest is 120°
        var problems = ViewLimitCheck.ForScene(scene, new TourDefaults());
        Assert.Equal(
            "The opening field of view (150°) is outside the zoom limits (50° to 120°); the viewer will open at 120° instead.",
            problems[nameof(Scene.HFov)]);

        // For the tour, the field of view is always its own.
        var tour = ViewLimitCheck.ForTour(new TourDefaults { HFov = 40 });
        Assert.Contains("will open at 50° instead", tour[nameof(TourDefaults.HFov)]);

        // Inherited field of view against the scene's own limit: the limit is flagged.
        var inherited = ViewLimitCheck.ForScene(new Scene { Id = "lobby", MaxHFov = 90 }, new TourDefaults { HFov = 120 });
        Assert.False(inherited.ContainsKey(nameof(Scene.HFov)));
        Assert.Contains("(120°) is outside the zoom limits (50° to 90°)", inherited[nameof(Scene.MaxHFov)]);
    }

    [Fact]
    public void AnOpeningViewOutsideTheLookLimits_IsReported()
    {
        // The scene opens looking straight ahead on the horizon (yaw 0°, pitch 0°).
        var scene = new Scene { Id = "lobby", MinYaw = 30, MaxYaw = 150, MaxPitch = -10 };

        var problems = ViewLimitCheck.ForScene(scene, new TourDefaults());
        Assert.Equal("The opening view looks at yaw 0°, outside the yaw limits (30° to 150°).",
            problems[ViewLimitCheck.OpeningView]);
        Assert.Equal(problems[ViewLimitCheck.OpeningView], problems[nameof(Scene.MinYaw)]);
        Assert.Contains("looks at pitch 0°, outside the pitch limits (-90° to -10°)", problems[nameof(Scene.MaxPitch)]);

        // Turn the opening view to inside the limits (yaw 90°, 20° below the horizon).
        scene.Initial = new YawPitch(Math.PI / 2, Math.PI / 2 + 20 * Math.PI / 180);
        Assert.Empty(ViewLimitCheck.ForScene(scene, new TourDefaults()));
        Assert.Empty(ViewLimitCheck.Messages(scene, new TourDefaults()));
    }

    // ── Where it shows ────────────────────────────────────────────────────────

    private static TextBlock[] VisibleProblems(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Classes.Contains(DegreeCellFactory.ProblemClass) && t.IsVisible && t.IsEffectivelyVisible)
            .ToArray();

    [AvaloniaFact]
    public async Task Properties_CallOutImpossibleLimits_AsTheyAreSet_AndClearWhenFixed()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 1700 };
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var scene      = vm.Document.Scenes["pano_sunset"];
        var properties = window.GetVisualDescendants().OfType<PropertiesView>().Single();
        Assert.Empty(VisibleProblems(properties));

        // Leftmost above rightmost: both boxes say so, once each, and are outlined in red.
        scene.MinYaw = 90;
        scene.MaxYaw = 10;
        Dispatcher.UIThread.RunJobs();

        var problems = VisibleProblems(properties);
        Assert.Equal(2, problems.Length);
        Assert.All(problems, p => Assert.StartsWith("Leftmost yaw (90°) must be less than rightmost yaw (10°)", p.Text));
        var boxes = properties.GetVisualDescendants().OfType<NumericUpDown>()
            .Where(n => n.Classes.Contains(DegreeCellFactory.ProblemClass)).ToArray();
        Assert.Equal(2, boxes.Length);
        Assert.All(boxes, b => Assert.Same(DegreeCellFactory.ProblemBrush, b.BorderBrush));
        // The theme's own error display is not used as well: the reason appears once.
        Assert.DoesNotContain(properties.GetVisualDescendants().OfType<NumericUpDown>(), DataValidationErrors.GetHasErrors);
        Assert.Equal([10m, 90m], boxes.Select(b => b.Value!.Value).OrderBy(v => v).ToArray());
        SaveFrame(window, "view-limits-impossible.png");

        // Put right the pair; the opening view (yaw 0°) is now outside them, which the
        // point editor says as well.
        scene.MaxYaw = 150;
        Dispatcher.UIThread.RunJobs();
        problems = VisibleProblems(properties);
        Assert.Equal(3, problems.Length); // both limits and the point editor
        Assert.All(problems, p => Assert.StartsWith("The opening view looks at yaw 0°", p.Text));
        Assert.StartsWith("The opening view looks at yaw 0°",
            properties.GetVisualDescendants().OfType<YawPitchControl>().Single().Problem);

        // Widen the limits to include it: nothing is called out any more.
        scene.MinYaw = -90;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(VisibleProblems(properties));
        Assert.DoesNotContain(properties.GetVisualDescendants().OfType<NumericUpDown>(),
            n => n.Classes.Contains(DegreeCellFactory.ProblemClass));
        Assert.Null(properties.GetVisualDescendants().OfType<YawPitchControl>().Single().Problem);
        window.Close();
    }

    [AvaloniaFact]
    public void ProjectSettings_CallOutTourDefaultsThatContradictEachOther()
    {
        var doc = new TourDocument();
        var dialog = new ProjectSettingsDialog(doc, []);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        dialog.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1; // Scene defaults
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(VisibleProblems(dialog));

        dialog.WorkingDefaults.MinPitch = 50; // as typing in the boxes does
        dialog.WorkingDefaults.MaxPitch = 10;
        Dispatcher.UIThread.RunJobs();

        var problems = VisibleProblems(dialog);
        Assert.Equal(2, problems.Length);
        Assert.All(problems, p => Assert.StartsWith("Lowest pitch (50°) must be less than highest pitch (10°)", p.Text));

        dialog.WorkingDefaults.MaxPitch = null; // reset to the default (90°)
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(VisibleProblems(dialog));
        dialog.Close();
    }

    [Fact]
    public void Export_WarnsAboutLimitsThatCannotWork()
    {
        var doc = new TourDocument();
        doc.Default.MinHFov = 100;
        doc.Default.MaxHFov = 60;
        doc.Scenes["lobby"] = new Scene { Id = "lobby", Title = "Lobby", MinYaw = 90, MaxYaw = 10 };
        doc.Scenes["plain"] = new Scene { Id = "plain", Title = "Plain" };
        var log = new List<string>();

        PannellumExporter.Export(doc, Path.Combine(TestData.NewTempDirectory(), "export"), log: log.Add);

        Assert.Contains("Warning: tour defaults: Narrowest view (100°) is wider than widest view (60°).", log);
        Assert.Contains(log, l => l.StartsWith("Warning: scene 'lobby': Leftmost yaw (90°) must be less than rightmost yaw (10°)"));
        Assert.DoesNotContain(log, l => l.StartsWith("Warning: scene 'plain'"));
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
