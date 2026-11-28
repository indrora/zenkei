using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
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
using Zenkei.Storage;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Tour-wide viewer defaults: the settings themselves, and how scenes inherit and
/// override them.
/// </summary>
public class ViewerDefaultsTests
{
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
