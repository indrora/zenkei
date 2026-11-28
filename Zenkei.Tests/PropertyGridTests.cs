using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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
/// The Properties panel's custom cells, exercised through the real window so the
/// PropertyGrid, its cell factories and the model are all wired as in the app.
/// </summary>
public class PropertyGridTests
{
    private static async Task<(MainWindow Window, MainWindowViewModel Vm, Scene Scene)> ShowEditorAsync()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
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

    [AvaloniaFact]
    public async Task TextSetWhileAnotherObjectIsShown_IsNotOverwrittenByTheOldCell()
    {
        // Regression: the multi-line cell wrote back from the (deferred) TextChanged
        // event, so a cell left over from a previously shown marker could wipe that
        // marker's text after it had been changed elsewhere — e.g. by undo/redo.
        var (window, vm, scene) = await ShowEditorAsync();
        var editor = vm.GetOrCreateEditor(scene);
        editor.AddInfoMarkerCommand.Execute(null);  // Properties shows the info marker…
        editor.AddLinkMarkerCommand.Execute(null);  // …then immediately something else
        var info = (InfoMarker)scene.Markers[0];

        info.Text = "The old lighthouse";
        Dispatcher.UIThread.RunJobs();              // let every queued UI event run

        Assert.Equal("The old lighthouse", info.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TypingInTheMultilineCell_UpdatesTheMarker_AndUndoRevertsIt()
    {
        var (window, vm, scene) = await ShowEditorAsync();
        vm.GetOrCreateEditor(scene).AddInfoMarkerCommand.Execute(null);
        var info = (InfoMarker)scene.Markers[0];
        Dispatcher.UIThread.RunJobs();

        var box = InProperties<TextBox>(window).Single(t => t.AcceptsReturn);
        box.Focus();
        window.KeyTextInput("Mind the step");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Mind the step", info.Text);
        Assert.Equal("_Undo Edit Marker Text", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);               // the whole burst of typing is one step
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("", info.Text);
        Assert.Equal("", box.Text ?? "");           // and the cell follows the model
        window.Close();
    }

    [AvaloniaFact]
    public async Task IconPicker_OffersDefaultPlusTheLibrary_AndWritesTheChosenName()
    {
        var (window, vm, scene) = await ShowEditorAsync();
        vm.GetOrCreateEditor(scene).AddSceneMarkerCommand.Execute(null);
        var marker = (SceneMarker)scene.Markers[0];
        Dispatcher.UIThread.RunJobs();

        // The icon cell is the drop-down holding "Default" + every library icon.
        var picker = InProperties<ComboBox>(window)
            .Single(c => c.ItemCount == MarkerIconLibrary.All.Count + 1);
        Assert.Equal(0, picker.SelectedIndex);      // Default

        var door = MarkerIconLibrary.All.ToList().FindIndex(i => i.Name == "door");
        picker.SelectedIndex = door + 1;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("door", marker.Marker);
        Assert.Equal("_Undo Change Marker Icon", vm.UndoMenuHeader);

        vm.UndoCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(marker.Marker);
        Assert.Equal(0, picker.SelectedIndex);      // picker follows undo

        picker.SelectedIndex = door + 1;
        picker.SelectedIndex = 0;                   // back to Default stores "no override"
        Assert.Null(marker.Marker);
        window.Close();
    }

    [AvaloniaFact]
    public async Task IconPicker_KeepsAnUnknownIconName_InsteadOfDroppingIt()
    {
        var (window, vm, scene) = await ShowEditorAsync();
        var marker = new InfoMarker { Marker = "my-custom-icon", Coords = new YawPitch(0, 1.5) };
        scene.Markers.Add(marker);
        vm.GetOrCreateEditor(scene).SelectedMarker = marker;
        Dispatcher.UIThread.RunJobs();

        var picker = InProperties<ComboBox>(window)
            .Single(c => c.ItemCount == MarkerIconLibrary.All.Count + 2);

        Assert.Equal(picker.ItemCount - 1, picker.SelectedIndex); // listed last, selected
        Assert.Equal("my-custom-icon", marker.Marker);            // merely showing it changes nothing
        window.Close();
    }
}
