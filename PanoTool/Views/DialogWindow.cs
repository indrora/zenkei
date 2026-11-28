using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Zenkei.Views;

/// <summary>
/// Base class of every dialog in the application, so they all behave as dialogs:
/// no taskbar entry of their own, no minimise or maximise button, centred on the window
/// they belong to, and — through <see cref="ShowModalAsync"/> — modal to whichever
/// window is actually in front, not just to the main window.
/// </summary>
public class DialogWindow : Window
{
    // Dialogs are plain windows as far as styling goes.
    protected override Type StyleKeyOverride => typeof(Window);

    public DialogWindow()
    {
        ShowInTaskbar         = false;
        CanMinimize           = false;
        CanMaximize           = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }

    /// <summary>
    /// The window a new dialog should belong to: the deepest visible dialog owned by
    /// <paramref name="window"/>, or the window itself when it has none open.
    ///
    /// A dialog shown modal to the main window while another dialog is already open
    /// would come up behind that one, or leave it clickable; asking here first puts
    /// the new one on top of what the user is looking at.
    /// </summary>
    public static Window FrontOf(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var front = window;
        // Bounded: a chain of dialogs is never deep, and must not loop if ownership is ever odd.
        for (var depth = 0; depth < 16; depth++)
        {
            var next = front.OwnedWindows.LastOrDefault(w => w.IsVisible);
            if (next == null || ReferenceEquals(next, front)) break;
            front = next;
        }
        return front;
    }

    /// <summary>
    /// Shows this dialog modally over <paramref name="owner"/> — or over the dialog
    /// that is in front of it, see <see cref="FrontOf"/> — and returns when it closes.
    /// </summary>
    public Task ShowModalAsync(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return ShowDialog(FrontOf(owner));
    }
}

/// <summary>
/// A message with an OK button: errors, and warnings about something that worked but
/// needs attention.  The text wraps, scrolls when it is long, and can be selected and
/// copied.
/// </summary>
public sealed class MessageDialog : DialogWindow
{
    public MessageDialog(string title, string message)
    {
        Title         = string.IsNullOrWhiteSpace(title) ? "Zenkei" : title;
        Width         = 460;
        MaxHeight     = 560;
        CanResize     = false;
        SizeToContent = SizeToContent.Height;

        var ok = new Button
        {
            Content = T(S.Ok), IsDefault = true, IsCancel = true, MinWidth = 80,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 12, 16, 14),
        };
        ok.Click += (_, _) => Close();

        var text = new SelectableTextBlock
        {
            Text         = message ?? "",
            TextWrapping = TextWrapping.Wrap,
            Margin       = new Thickness(18, 18, 18, 4),
        };

        var root = new DockPanel();
        DockPanel.SetDock(ok, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(ok);
        root.Children.Add(new ScrollViewer
        {
            Content = text,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        });
        Content = root;
    }

    /// <summary>Shows the message over <paramref name="owner"/> (or the dialog in front of it).</summary>
    public Task ShowAsync(Window owner) => ShowModalAsync(owner);
}
