using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Zenkei.Icons;
using Zenkei.Models;

namespace Zenkei.Views;

/// <summary>
/// Modal dialog for editing tour-wide settings: title, author, default HFov,
/// and the initial/default scene.
///
/// Edits a live snapshot; values are only committed to <paramref name="doc"/> when
/// the user clicks OK.  Cancel restores the originals.
/// </summary>
public sealed class ProjectSettingsDialog : Window
{
    private readonly TourDocument   _doc;
    private readonly string         _origTitle, _origAuthor;
    private readonly double         _origHFov;
    private readonly string?        _origFirstScene;
    private readonly MarkerIconTheme _origTheme;
    private bool                    _applied;

    private readonly TextBox        _title;
    private readonly TextBox        _author;
    private readonly NumericUpDown  _hfov;
    private readonly ComboBox       _firstScene;
    private readonly ComboBox       _theme;

    public ProjectSettingsDialog(TourDocument doc, IEnumerable<string> sceneIds)
    {
        _doc            = doc;
        _origTitle      = doc.Information.Title  ?? "";
        _origAuthor     = doc.Information.Author ?? "";
        _origHFov       = doc.Default.HFov;
        _origFirstScene = doc.Default.FirstScene;
        _origTheme      = doc.Default.MarkerTheme;

        Title                 = "Project Settings";
        Width                 = 380;
        CanResize             = false;
        SizeToContent         = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _title  = new TextBox { Text = _origTitle,  Margin = new Thickness(12, 0, 12, 10) };
        _author = new TextBox { Text = _origAuthor, Margin = new Thickness(12, 0, 12, 10) };
        _hfov   = new NumericUpDown
        {
            Value        = (decimal)_origHFov,
            Minimum      = 10,
            Maximum      = 360,
            Increment    = 10,
            FormatString = "0",
            Margin       = new Thickness(12, 0, 12, 10)
        };

        // "" = no default scene; list prepends it so the user can clear the selection.
        var ids = new[] { "" }.Concat(sceneIds).ToList();
        _firstScene = new ComboBox
        {
            ItemsSource         = ids,
            SelectedItem        = _origFirstScene ?? "",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin              = new Thickness(12, 0, 12, 10)
        };

        _theme = new ComboBox
        {
            ItemsSource         = Enum.GetValues<MarkerIconTheme>(),
            SelectedItem        = _origTheme,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin              = new Thickness(12, 0, 12, 10)
        };

        var ok = new Button
        {
            Content   = "OK",
            IsDefault = true,
            MinWidth  = 80,
            Margin    = new Thickness(0, 0, 8, 0)
        };
        ok.Click += (_, _) =>
        {
            doc.Information.Title  = _title.Text?.Trim()  ?? "";
            doc.Information.Author = _author.Text?.Trim() ?? "";
            doc.Default.HFov       = (double)(_hfov.Value ?? 120);
            var sel = _firstScene.SelectedItem as string;
            doc.Default.FirstScene = string.IsNullOrEmpty(sel) ? null : sel;
            if (_theme.SelectedItem is MarkerIconTheme theme)
                doc.Default.MarkerTheme = theme;
            _applied = true;
            Close();
        };

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(0, 16, 0, 12),
            Children =
            {
                new TextBlock { Text = "Title",                      Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _title,
                new TextBlock { Text = "Author",                     Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _author,
                new TextBlock { Text = "Default field of view (°)", Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _hfov,
                new TextBlock { Text = "Default / first scene",     Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _firstScene,
                new TextBlock { Text = "Marker icon style",          Margin = new Thickness(12, 0, 12, 3), FontSize = 11, Opacity = 0.7 },
                _theme,
                new StackPanel
                {
                    Orientation         = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin              = new Thickness(12, 4, 12, 0),
                    Spacing             = 8,
                    Children            = { ok, cancel }
                }
            }
        };
    }

    /// <summary>
    /// Shows the dialog and returns true if the user clicked OK (changes were applied).
    /// On cancel the original values are restored.
    /// </summary>
    public async Task<bool> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        if (!_applied)
        {
            _doc.Information.Title  = _origTitle;
            _doc.Information.Author = _origAuthor;
            _doc.Default.HFov       = _origHFov;
            _doc.Default.FirstScene = _origFirstScene;
            _doc.Default.MarkerTheme = _origTheme;
        }
        return _applied;
    }
}
