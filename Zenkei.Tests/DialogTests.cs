using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// Dialogs behave as dialogs: modal, without a taskbar entry or minimise / maximise
/// buttons, and on top of whichever window is in front.
/// </summary>
public class DialogTests
{
    [Fact]
    public void EveryWindowExceptTheMainOne_IsADialogWindow()
    {
        var windows = typeof(MainWindow).Assembly.GetTypes()
            .Where(t => typeof(Window).IsAssignableFrom(t) && !t.IsAbstract && t != typeof(MainWindow))
            .ToList();

        Assert.True(windows.Count >= 10, $"expected the application's dialogs, found {windows.Count}");
        Assert.All(windows, t => Assert.True(typeof(DialogWindow).IsAssignableFrom(t),
            $"{t.Name} is a plain Window; derive it from DialogWindow so it behaves like the other dialogs"));
    }

    [AvaloniaFact]
    public void Dialogs_HaveNoTaskbarEntry_NoMinimiseOrMaximise_AndOpenOverTheirOwner()
    {
        var doc = new TourDocument();
        DialogWindow[] dialogs =
        [
            new AboutDialog(),
            new ConfirmDialog("Unsaved changes", "Discard them?"),
            new InputDialog("Rename", "New name:", "lobby"),
            new MessageDialog("Could not open", "The file is damaged."),
            new ProjectSettingsDialog(doc, []),
            new MarkerIconsDialog(new MainWindowViewModel()),
            new IconSetBrowserDialog(MarkerIconTheme.Fluent),
            new SettingsWindow(),
        ];

        Assert.All(dialogs, d =>
        {
            Assert.False(d.ShowInTaskbar, $"{d.GetType().Name} shows in the taskbar");
            Assert.False(d.CanMinimize, $"{d.GetType().Name} can be minimised");
            Assert.False(d.CanMaximize, $"{d.GetType().Name} can be maximised");
            Assert.Equal(WindowStartupLocation.CenterOwner, d.WindowStartupLocation);
        });
    }

    [AvaloniaFact]
    public void FrontOf_IsTheDeepestOpenDialog()
    {
        var main = new MainWindow { DataContext = new MainWindowViewModel(), Width = 900, Height = 600 };
        main.Show();
        Assert.Same(main, DialogWindow.FrontOf(main));

        var first = new MarkerIconsDialog((MainWindowViewModel)main.DataContext!);
        first.Show(main);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(first, DialogWindow.FrontOf(main));

        var second = new InputDialog("Rename Icon", "New icon name:", "logo");
        second.Show(first);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(second, DialogWindow.FrontOf(main));
        Assert.Same(second, DialogWindow.FrontOf(first));

        second.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Same(first, DialogWindow.FrontOf(main));

        first.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Same(main, DialogWindow.FrontOf(main));
        main.Close();
    }

    [AvaloniaFact]
    public async Task AnErrorRaisedWhileADialogIsOpen_ComesUpOverThatDialog()
    {
        // It used to be modal to the main window, so it appeared behind (or beside) the
        // dialog the user was actually working in.
        var vm   = new MainWindowViewModel();
        var main = new MainWindow { DataContext = vm, Width = 900, Height = 600 };
        main.Show();
        var icons = new MarkerIconsDialog(vm);
        icons.Show(main);
        Dispatcher.UIThread.RunJobs();

        var shown = vm.ShowErrorAsync("Rename failed", "A custom icon called 'logo' already exists.");
        Dispatcher.UIThread.RunJobs();

        var message = Assert.IsType<MessageDialog>(Assert.Single(icons.OwnedWindows));
        Assert.Same(icons, message.Owner);
        Assert.Equal("Rename failed", message.Title);
        Assert.Contains(message.GetVisualDescendants().OfType<SelectableTextBlock>(),
            t => t.Text == "A custom icon called 'logo' already exists.");
        Assert.False(shown.IsCompleted); // modal: the caller waits for OK

        var ok = message.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"));
        ok.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await shown;

        Assert.Empty(icons.OwnedWindows);
        icons.Close();
        main.Close();
    }

    [AvaloniaFact]
    public void MessageDialog_WrapsALongMessage_AndGrowsToFitIt()
    {
        var text = string.Join(Environment.NewLine + Environment.NewLine,
            Enumerable.Repeat("This image is not 2:1, so it is not a full 360° × 180° panorama. " +
                              "It was added, but it will look stretched until its coverage is set.", 3));
        var dialog = new MessageDialog("Not a full panorama", text);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var block = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Single();
        Assert.Equal(Avalonia.Media.TextWrapping.Wrap, block.TextWrapping);
        // Wrapped inside the dialog's width, several lines tall, and all of it on screen.
        Assert.True(block.Bounds.Width <= dialog.Width);
        Assert.True(block.Bounds.Height > 80, $"text is only {block.Bounds.Height} high");
        Assert.True(dialog.Bounds.Height >= block.Bounds.Height + 40);
        dialog.Close();
    }

    [AvaloniaFact]
    public void ConfirmDialog_TakesItsButtonCaptions()
    {
        var plain = new ConfirmDialog("Unsaved changes", "Discard them?");
        plain.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(plain.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Discard changes"));
        plain.Close();

        var restart = new ConfirmDialog("Restart required", "Restart now?", confirmText: "Restart Now", cancelText: "Later");
        restart.Show();
        Dispatcher.UIThread.RunJobs();
        var captions = restart.GetVisualDescendants().OfType<Button>().Select(b => b.Content).ToArray();
        Assert.Contains("Restart Now", captions);
        Assert.Contains("Later", captions);
        restart.Close();
    }
}
