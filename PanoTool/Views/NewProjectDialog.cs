using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Zenkei.ViewModels;

namespace Zenkei.Views;

/// <summary>
/// Modal dialog that collects initial tour metadata when creating a new project.
/// Returns <see cref="NewProjectOptions"/> on OK, or null when the user cancels.
/// </summary>
public sealed class NewProjectDialog : Window
{
    private readonly TextBox         _title;
    private readonly TextBox         _author;
    private readonly NumericUpDown   _hfov;
    private NewProjectOptions?       _result;

    public NewProjectDialog()
    {
        Title                 = "New Project";
        Width                 = 380;
        CanResize             = false;
        SizeToContent         = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _title  = new TextBox { PlaceholderText = "e.g. Museum Walkthrough",  Margin = new Thickness(12, 0, 12, 10) };
        _author = new TextBox { PlaceholderText = "e.g. Jane Smith",          Margin = new Thickness(12, 0, 12, 10) };
        _hfov   = new NumericUpDown
        {
            Value         = 120,
            Minimum       = 10,
            Maximum       = 360,
            Increment     = 10,
            FormatString  = "0",
            Margin        = new Thickness(12, 0, 12, 10)
        };

        var create = new Button
        {
            Content  = "Create",
            IsDefault = true,
            MinWidth = 80,
            Margin   = new Thickness(0, 0, 8, 0)
        };
        create.Click += (_, _) =>
        {
            _result = new NewProjectOptions(
                _title.Text?.Trim()  ?? "",
                _author.Text?.Trim() ?? "",
                (double)(_hfov.Value ?? 120));
            Close();
        };

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(0, 16, 0, 12),
            Children =
            {
                new TextBlock { Text = "Title",                         Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _title,
                new TextBlock { Text = "Author",                        Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _author,
                new TextBlock { Text = "Default field of view (°)",    Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _hfov,
                new StackPanel
                {
                    Orientation         = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin              = new Thickness(12, 4, 12, 0),
                    Spacing             = 8,
                    Children            = { create, cancel }
                }
            }
        };
    }

    public async Task<NewProjectOptions?> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        return _result;
    }
}
