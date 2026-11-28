using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Tests that need the real <see cref="MainWindow"/> (XAML bindings, key bindings,
/// rendering), shown on the headless platform.
/// </summary>
public class MainWindowTests
{
    /// <summary>
    /// Set this environment variable to a directory to keep the frames these tests
    /// render (handy for eyeballing the UI without launching the app).
    /// </summary>
    private const string ArtifactsVariable = "ZENKEI_TEST_ARTIFACTS";

    private static async Task<(MainWindow Window, MainWindowViewModel Vm)> ShowEditorAsync(params string[] panos)
    {
        var picks = new Queue<string[]>(panos.Select(p => new[] { TestData.File(p) }));
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };

        // The window installs real dialogs on DataContext change; replace the ones a
        // test could trigger so nothing ever waits on a modal that nobody can click.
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

    /// <summary>Renders the window and, when <see cref="ArtifactsVariable"/> is set, saves the frame.</summary>
    private static void Capture(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.True(frame.PixelSize.Width > 0 && frame.PixelSize.Height > 0);

        var dir = Environment.GetEnvironmentVariable(ArtifactsVariable);
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    [AvaloniaFact]
    public async Task MainWindow_RendersWithAProjectOpen()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg", "pano_arctic.jpg");
        var scene  = vm.Document.Scenes["pano_sunset"];
        var editor = vm.GetOrCreateEditor(scene);
        vm.SceneList.SelectedScene = scene;
        editor.AddInfoMarkerCommand.Execute(null);
        editor.AddSceneMarkerCommand.Execute(null);
        editor.AddLinkMarkerCommand.Execute(null);

        // Give the frame something representative to show.
        vm.Document.Information.Title = "Harbour Walk";
        scene.Title = "Golden Hour";
        vm.Document.Default.FirstScene = scene.Id;
        ((InfoMarker)scene.Markers[0]).Text         = "The old lighthouse";
        ((SceneMarker)scene.Markers[1]).TargetScene = "pano_arctic";
        ((SceneMarker)scene.Markers[1]).Marker      = "door";
        ((LinkMarker)scene.Markers[2]).Url          = "https://www.example.org/visit";
        Dispatcher.UIThread.RunJobs();
        foreach (var item in window.GetVisualDescendants().OfType<TreeViewItem>().ToList())
            item.IsExpanded = true;

        Capture(window, "main-window");

        // Menus open as overlays on the headless platform, so they show up in the frame.
        foreach (var top in window.GetVisualDescendants().OfType<Menu>().First()
                     .GetLogicalChildren().OfType<MenuItem>())
        {
            top.IsSubMenuOpen = true;
            Capture(window, "menu-" + (top.Header?.ToString() ?? "").Replace("_", "").ToLowerInvariant());
            top.IsSubMenuOpen = false;
            Dispatcher.UIThread.RunJobs();
        }

        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlZ_CtrlY_AndCtrlShiftZ_DriveUndoAndRedo()
    {
        var (window, vm) = await ShowEditorAsync("pano_sunset.jpg");
        var scene = vm.Document.Scenes["pano_sunset"];
        scene.Markers.Add(new InfoMarker { Text = "hello" });
        Assert.Single(scene.Markers);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Empty(scene.Markers);

        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Single(scene.Markers);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Single(scene.Markers);

        window.Close();
    }
}
