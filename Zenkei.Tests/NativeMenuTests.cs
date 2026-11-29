using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Xunit;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// The macOS menu bar is built from the window's own menu (<see cref="NativeMenuMirror"/>).
/// The structure is checked here on any platform; that the system actually shows it is
/// something only a Mac can tell.
/// </summary>
public class NativeMenuTests
{
    private static (MainWindow Window, MainWindowViewModel Vm, NativeMenu Bar, NativeMenu App) Open()
    {
        Services.SettingsService.ClearRecentFiles(); // static: earlier tests may have left some
        var vm     = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var (bar, app) = NativeMenuMirror.Build(window.FindControl<Menu>("MainMenu")!, vm);
        return (window, vm, bar, app);
    }

    /// <summary>The entries of a native menu, without its separators (which are items too).</summary>
    private static NativeMenuItem[] Items(NativeMenu menu) =>
        menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).ToArray();

    private static NativeMenuItem Top(NativeMenu bar, string header) =>
        bar.Items.OfType<NativeMenuItem>().Single(i => i.Header == header);

    private static NativeMenuItem Entry(NativeMenuItem menu, string header) =>
        Items(menu.Menu!).Single(i => i.Header == header);

    [AvaloniaFact]
    public void MenuBar_HasTheWindowsMenus_WithoutAccessKeys_AndWithoutAnEmptyHelp()
    {
        var (window, _, bar, _) = Open();

        Assert.Equal(["File", "Edit", "View", "Scene", "Marker", "Project"],
            bar.Items.OfType<NativeMenuItem>().Select(i => i.Header).ToArray());

        // No access-key underscore survives anywhere in the tree.
        void NoUnderscores(NativeMenu menu)
        {
            foreach (var item in menu.Items.OfType<NativeMenuItem>())
            {
                Assert.DoesNotContain('_', item.Header ?? "");
                if (item.Menu != null) NoUnderscores(item.Menu);
            }
        }
        NoUnderscores(bar);
        window.Close();
    }

    [AvaloniaFact]
    public void AboutAndPreferences_MoveToTheApplicationMenu_AndQuitIsLeftToTheSystem()
    {
        var (window, _, bar, app) = Open();

        var names = Items(app).Select(i => i.Header).ToArray();
        Assert.Equal(["About Zenkei", "Preferences…"], names);
        Assert.Equal(new KeyGesture(Key.OemComma, KeyModifiers.Meta),
            Items(app).Last().Gesture);

        var window_entries = bar.Items.OfType<NativeMenuItem>()
            .SelectMany(m => Items(m.Menu!)).Select(i => i.Header).ToArray();
        Assert.DoesNotContain("Exit", window_entries);
        Assert.DoesNotContain("Preferences…", window_entries);
        window.Close();
    }

    [AvaloniaFact]
    public void Shortcuts_UseCmd_RedoIsCmdShiftZ_AndBareKeysAreNotGivenToTheMenu()
    {
        var (window, _, bar, _) = Open();
        var file  = Top(bar, "File");
        var edit  = Top(bar, "Edit");
        var scene = Top(bar, "Scene");

        // Avalonia greys out a native item that has no command, so every entry needs one.
        Assert.NotNull(Entry(file, "Save").Command);
        Assert.All(Items(file.Menu!).Where(i => i.Menu == null), i => Assert.NotNull(i.Command));
        Assert.Equal("Zenkei", Avalonia.Application.Current!.Name);

        Assert.Equal(new KeyGesture(Key.S, KeyModifiers.Meta), Entry(file, "Save").Gesture);
        Assert.Equal(new KeyGesture(Key.S, KeyModifiers.Meta | KeyModifiers.Shift), Entry(file, "Save As…").Gesture);
        Assert.Equal(new KeyGesture(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift),
            Items(edit.Menu!).Last().Gesture);   // Redo

        // F2 and Alt+Up have no Ctrl: they stay window key bindings, off the system menu.
        Assert.Null(Entry(scene, "Rename ID…").Gesture);
        Assert.Null(Entry(scene, "Move Up").Gesture);
        window.Close();
    }

    [AvaloniaFact]
    public void UndoWording_AndOpenRecent_FollowTheApplication()
    {
        var (window, vm, bar, _) = Open();
        var undo = Items(Top(bar, "Edit").Menu!).First();
        Assert.Equal("Undo", undo.Header);

        // Open Recent is refilled as files are used; the native submenu is rebuilt with it.
        var recent = Entry(Top(bar, "File"), "Open Recent");
        Assert.Empty(recent.Menu!.Items);
        Assert.False(recent.IsEnabled);

        Services.SettingsService.ClearRecentFiles();
        // The real route: it refreshes the list and the menu's enabled state together.
        Services.SettingsService.AddRecentFile("/tmp/some_tour.zkp");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["1 some_tour.zkp", "Clear Recent Files"],
            Items(recent.Menu).Select(i => i.Header).ToArray());
        Assert.True(recent.IsEnabled);
        window.Close();
    }

    [Theory]
    [InlineData("_Open…", "Open…")]
    [InlineData("_1 a__tour.zkp", "1 a_tour.zkp")]
    [InlineData("Plain", "Plain")]
    [InlineData(null, "")]
    public void CleanHeader_DropsAccessKeys_ButKeepsADoubledUnderscore(string? header, string expected) =>
        Assert.Equal(expected, NativeMenuMirror.CleanHeader(header));
}
