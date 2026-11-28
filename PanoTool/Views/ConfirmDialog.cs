using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Zenkei.Views;

/// <summary>
/// Minimal yes/no confirmation dialog.  The captions default to the commonest use,
/// confirming that unsaved changes may be thrown away.
/// Usage: var discard = await new ConfirmDialog(title, message).ShowAsync(ownerWindow);
/// </summary>
public sealed class ConfirmDialog : DialogWindow
{
    private bool _confirmed;

    public ConfirmDialog(string title, string message,
        string confirmText = "Discard changes", string cancelText = "Cancel")
    {
        Title       = title;
        Width       = 380;
        CanResize   = false;
        SizeToContent = SizeToContent.Height;

        var discard = new Button
        {
            Content   = confirmText,
            IsDefault = true,
            MinWidth  = 130,
            Margin    = new Thickness(0, 0, 8, 0)
        };
        discard.Click += (_, _) => { _confirmed = true; Close(); };

        var cancel = new Button
        {
            Content  = cancelText,
            IsCancel = true,
            MinWidth = 80
        };
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(0, 16, 0, 12),
            Children =
            {
                new TextBlock
                {
                    Text         = message,
                    Margin       = new Thickness(16, 0, 16, 16),
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                new StackPanel
                {
                    Orientation         = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin              = new Thickness(12, 0, 12, 0),
                    Spacing             = 8,
                    Children            = { discard, cancel }
                }
            }
        };
    }

    public async Task<bool> ShowAsync(Window owner)
    {
        await ShowModalAsync(owner);
        return _confirmed;
    }
}
