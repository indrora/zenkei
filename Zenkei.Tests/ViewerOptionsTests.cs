using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Controls;
using Zenkei.Editing;
using Zenkei.Models;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Whole-viewer options (Project Settings ▸ Viewer): the settings, the project file,
/// the export, and the dialog tab that edits them.
/// </summary>
public class ViewerOptionsTests
{
    private const string ResetClass = "resetToDefault";

    private static TourViewerOptions SomeOptions() => new()
    {
        ShowZoomCtrl     = false,
        KeyboardControl  = false,          // the viewer's "disableKeyboardCtrl: true"
        Draggable        = true,           // an explicit "yes" is kept, not dropped
        MouseZoom        = MouseZoomMode.FullScreenOnly,
        Friction         = 0.3,
        SceneFadeDuration = 500,
        BackgroundColor  = "#abc",
    };

    // ── The settings ──────────────────────────────────────────────────────────

    [Fact]
    public void BackgroundColour_IsStoredNormalised_AndUnreadableTextIsNoColour()
    {
        Assert.Equal("#AABBCC", TourViewerOptions.NormalizeColor("#abc"));
        Assert.Equal("#336699", TourViewerOptions.NormalizeColor(" 336699 "));
        Assert.Equal("#00FF7F", TourViewerOptions.NormalizeColor("#00ff7f"));
        Assert.Null(TourViewerOptions.NormalizeColor(""));
        Assert.Null(TourViewerOptions.NormalizeColor(null));
        Assert.Null(TourViewerOptions.NormalizeColor("#12345"));
        Assert.Null(TourViewerOptions.NormalizeColor("purple"));

        var options = new TourViewerOptions { BackgroundColor = "#fff" };
        Assert.Equal("#FFFFFF", options.BackgroundColor);
        Assert.Equal((1.0, 1.0, 1.0), options.BackgroundRgb);
        options.BackgroundColor = "nonsense";
        Assert.Null(options.BackgroundColor);
        Assert.Null(options.BackgroundRgb);
    }

    [Fact]
    public void ViewerOptions_AreUndoable()
    {
        var stack = new UndoStack();
        var doc   = new TourDocument();
        new DocumentChangeTracker(stack, () => { }).Attach(doc);

        doc.Viewer.ShowControls = false;
        Assert.Equal("Change Viewer Controls", stack.UndoDescription);
        doc.Viewer.MouseZoom = MouseZoomMode.Off;
        Assert.Equal("Change Viewer Interaction", stack.UndoDescription);

        stack.Undo();
        stack.Undo();
        Assert.Null(doc.Viewer.ShowControls);
        Assert.Equal(MouseZoomMode.Default, doc.Viewer.MouseZoom);
    }

    [Fact]
    public void CopyFrom_TakesEveryValue_ButAssignsOnlyWhatDiffers()
    {
        var original = SomeOptions();
        var copy = original.Clone();
        Assert.False(copy.ShowZoomCtrl);
        Assert.Equal(MouseZoomMode.FullScreenOnly, copy.MouseZoom);
        Assert.Equal("#AABBCC", copy.BackgroundColor);
        Assert.Equal(0.3, copy.Friction);

        copy.ShowZoomCtrl = null;   // back to the default
        copy.Friction     = 0.5;    // changed
        var changed = new List<string?>();
        original.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        original.CopyFrom(copy);

        Assert.Null(original.ShowZoomCtrl);
        Assert.Equal(0.5, original.Friction);
        changed.Sort(StringComparer.Ordinal);
        Assert.Equal([nameof(TourViewerOptions.Friction), nameof(TourViewerOptions.ShowZoomCtrl)], changed);
        Assert.True(new TourViewerOptions().IsEmpty);
        Assert.False(original.IsEmpty);
    }

    // ── File and export ───────────────────────────────────────────────────────

    [Fact]
    public void ViewerOptions_RoundTripThroughTheProjectFile_UnderTheViewersOwnNames()
    {
        var doc = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        doc.Scenes["lobby"] = new Scene { Id = "lobby" };

        // Nothing set: no section at all, so existing files stay as they are.
        Assert.DoesNotContain("viewer:", TourYamlSerializer.Serialize(doc));

        doc.Viewer.CopyFrom(SomeOptions());
        var yaml = TourYamlSerializer.Serialize(doc);
        Assert.Contains("disableKeyboardCtrl: true", yaml);
        Assert.Contains("mouseZoom: fullscreenonly", yaml);
        Assert.DoesNotContain("showControls", yaml); // unset ones are not written

        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(yaml);
        var loaded = TourYamlSerializer.LoadFromStore(store).Viewer;

        Assert.False(loaded.ShowZoomCtrl);
        Assert.False(loaded.KeyboardControl);
        Assert.True(loaded.Draggable);
        Assert.Null(loaded.ShowControls);
        Assert.Equal(MouseZoomMode.FullScreenOnly, loaded.MouseZoom);
        Assert.Equal(0.3, loaded.Friction);
        Assert.Equal(500, loaded.SceneFadeDuration);
        Assert.Null(loaded.AutoRotateStopDelay);
        Assert.Equal("#AABBCC", loaded.BackgroundColor);
    }

    [Fact]
    public void ViewerOptions_AreExportedInTheDefaultSection_OnlyWhenSet()
    {
        var doc = new TourDocument();
        doc.Scenes["lobby"] = new Scene { Id = "lobby", Title = "Lobby" };
        var plainDir = Path.Combine(TestData.NewTempDirectory(), "plain");
        PannellumExporter.Export(doc, plainDir);

        var plain = JsonDocument.Parse(File.ReadAllText(Path.Combine(plainDir, "tour.json"))).RootElement.GetProperty("default");
        Assert.Equal(1000, plain.GetProperty("sceneFadeDuration").GetDouble()); // the editor's own default
        foreach (var key in new[] { "showZoomCtrl", "disableKeyboardCtrl", "draggable", "mouseZoom", "friction", "backgroundColor" })
            Assert.False(plain.TryGetProperty(key, out _), $"unset '{key}' must not be exported");

        doc.Viewer.CopyFrom(SomeOptions());
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        PannellumExporter.Export(doc, outDir);

        var set = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement.GetProperty("default");
        Assert.False(set.GetProperty("showZoomCtrl").GetBoolean());
        Assert.True(set.GetProperty("disableKeyboardCtrl").GetBoolean()); // "keyboard control: off", turned round
        Assert.True(set.GetProperty("draggable").GetBoolean());
        Assert.Equal("fullscreenonly", set.GetProperty("mouseZoom").GetString());
        Assert.Equal(0.3, set.GetProperty("friction").GetDouble());
        Assert.Equal(500, set.GetProperty("sceneFadeDuration").GetDouble());
        var colour = set.GetProperty("backgroundColor").EnumerateArray().Select(c => c.GetDouble()).ToArray();
        Assert.Equal(3, colour.Length);
        Assert.Equal(0xAA / 255.0, colour[0], 3);
        Assert.Equal(0xBB / 255.0, colour[1], 3);
        Assert.Equal(0xCC / 255.0, colour[2], 3);

        doc.Viewer.MouseZoom = MouseZoomMode.Off;
        PannellumExporter.Export(doc, outDir);
        Assert.False(JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("default").GetProperty("mouseZoom").GetBoolean());
    }

    // ── Project Settings ▸ Viewer ─────────────────────────────────────────────

    [AvaloniaFact]
    public void ProjectSettings_ViewerTab_ShowsTheBuiltInBehaviour_AndEditsACopyUntilOk()
    {
        var doc = new TourDocument();
        doc.Viewer.ShowZoomCtrl = false;
        var dialog = new ProjectSettingsDialog(doc, ["lobby"]);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var tabs = dialog.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        var grid = dialog.GetVisualDescendants().OfType<ZenkeiPropertyGrid>().Single();

        Button[] Resets() => grid.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Classes.Contains(ResetClass) && b.IsVisible).ToArray();

        // Ten yes/no options.  Untouched ones show what the viewer does by itself and
        // are marked "default"; the one that is set shows its own value and a reset.
        var boxes = grid.GetVisualDescendants().OfType<CheckBox>().ToArray();
        Assert.Equal(10, boxes.Length);
        Assert.Equal(9, boxes.Count(b => Equals(b.Content, "default")));
        // Seven are on unless turned off; one of those (the zoom buttons) is set here.
        Assert.Equal(6, boxes.Count(b => Equals(b.Content, "default") && b.IsChecked == true));
        var zoomButtons = boxes.Single(b => b.Content == null);
        Assert.False(zoomButtons.IsChecked);
        Assert.Single(Resets());

        // Numbers show the built-in value as their placeholder.
        var numbers = grid.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
        Assert.Equal(4, numbers.Length);
        Assert.Contains(numbers, n => n.PlaceholderText == "0.15"); // drag friction
        Assert.Contains(numbers, n => n.PlaceholderText == "1000"); // scene fade

        // Untick "Show Controls" (the first box): an explicit choice on the working copy only.
        var showControls = boxes.First(b => Equals(b.Content, "default") && b.IsChecked == true);
        showControls.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, Resets().Length);
        Assert.Null(doc.Viewer.ShowControls);

        // The colour box takes "#RGB" or "#RRGGBB"; half-typed text changes nothing.
        var colour = grid.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "#000000");
        colour.Text = "#36";
        Dispatcher.UIThread.RunJobs();
        Assert.Null(dialog.WorkingViewer.BackgroundColor);
        colour.Text = "#369";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("#336699", dialog.WorkingViewer.BackgroundColor);
        Assert.Equal("#369", colour.Text); // not rewritten under the cursor
        Assert.Equal(3, Resets().Length);
        SaveFrame(dialog, "project-settings-viewer.png");

        var ok = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"));
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.False(doc.Viewer.ShowZoomCtrl);
        Assert.Equal("#336699", doc.Viewer.BackgroundColor);
        Assert.Single(TourViewerOptions.Flags, f => f.Get(doc.Viewer) == false && f.Key != "showZoomCtrl");
    }

    [AvaloniaFact]
    public void ProjectSettings_Cancelled_LeavesTheViewerOptionsAlone()
    {
        var doc = new TourDocument();
        var changed = 0;
        doc.Viewer.PropertyChanged += (_, _) => changed++;
        var dialog = new ProjectSettingsDialog(doc, ["lobby"]);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        dialog.WorkingViewer.Draggable = false;
        dialog.WorkingViewer.MouseZoom = MouseZoomMode.Off;
        var cancel = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel"));
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(doc.Viewer.IsEmpty);
        Assert.Equal(0, changed);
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
