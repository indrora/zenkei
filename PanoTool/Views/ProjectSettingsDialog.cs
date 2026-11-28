using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Zenkei.Controls;
using Zenkei.Icons;
using Zenkei.Models;

namespace Zenkei.Views;

/// <summary>
/// Modal dialog for the tour-wide settings, on two tabs:
///   • General — title, author, first scene, marker icon style;
///   • Viewer defaults — the viewer settings every scene inherits (field of view,
///     zoom and look limits, auto-rotate, compass, horizon), in the same property
///     grid the Properties panel uses.
///
/// Everything is edited on a working copy; the document is only written when the
/// user clicks OK, so Cancel has nothing to put back.
/// </summary>
public sealed class ProjectSettingsDialog : Window
{
    private readonly TourDefaults _working;
    private bool                  _applied;

    private readonly TextBox  _title;
    private readonly TextBox  _author;
    private readonly ComboBox _firstScene;
    private readonly ComboBox _theme;

    /// <summary>The working copy the Viewer defaults tab edits (exposed for tests).</summary>
    internal TourDefaults WorkingDefaults => _working;

    public ProjectSettingsDialog(TourDocument doc, IEnumerable<string> sceneIds)
    {
        ArgumentNullException.ThrowIfNull(doc);
        _working = doc.Default.Clone();

        Title                 = "Project Settings";
        Width                 = 440;
        Height                = 560;
        MinWidth              = 380;
        MinHeight             = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar         = false;

        // ── General ──────────────────────────────────────────────────────────
        _title  = new TextBox { Text = doc.Information.Title  ?? "", Margin = new Thickness(0, 0, 0, 10) };
        _author = new TextBox { Text = doc.Information.Author ?? "", Margin = new Thickness(0, 0, 0, 10) };

        // "" = no default scene; list prepends it so the user can clear the selection.
        var ids = new[] { "" }.Concat(sceneIds ?? []).ToList();
        _firstScene = new ComboBox
        {
            ItemsSource         = ids,
            SelectedItem        = _working.FirstScene ?? "",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin              = new Thickness(0, 0, 0, 10),
        };

        _theme = new ComboBox
        {
            ItemsSource         = Enum.GetValues<MarkerIconTheme>(),
            SelectedItem        = _working.MarkerTheme,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin              = new Thickness(0, 0, 0, 10),
        };

        var general = new StackPanel
        {
            Margin = new Thickness(12, 14, 12, 4),
            Children =
            {
                Caption("Title"),                 _title,
                Caption("Author"),                _author,
                Caption("Default / first scene"), _firstScene,
                Caption("Marker icon style"),     _theme,
            },
        };

        // ── Viewer defaults ──────────────────────────────────────────────────
        var note = new TextBlock
        {
            Text         = "These apply to every scene. A scene can override any of them in its own properties; an empty box leaves the viewer's built-in behaviour.",
            FontSize     = 11,
            Opacity      = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin       = new Thickness(12, 10, 12, 6),
        };
        var grid = new ZenkeiPropertyGrid { DataContext = _working };
        var viewer = new DockPanel();
        DockPanel.SetDock(note, Avalonia.Controls.Dock.Top);
        viewer.Children.Add(note);
        viewer.Children.Add(grid);

        var tabs = new TabControl
        {
            Items =
            {
                new TabItem { Header = "General",         Content = general },
                new TabItem { Header = "Viewer defaults", Content = viewer },
            },
        };

        // ── Buttons ──────────────────────────────────────────────────────────
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
        ok.Click += (_, _) =>
        {
            doc.Information.Title  = _title.Text?.Trim()  ?? "";
            doc.Information.Author = _author.Text?.Trim() ?? "";

            var sel = _firstScene.SelectedItem as string;
            _working.FirstScene = string.IsNullOrEmpty(sel) ? null : sel;
            if (_theme.SelectedItem is MarkerIconTheme theme)
                _working.MarkerTheme = theme;

            // Assigns only what differs, so an untouched dialog changes nothing.
            doc.Default.CopyFrom(_working);
            _applied = true;
            Close();
        };

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();

        var buttons = new StackPanel
        {
            Orientation         = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin              = new Thickness(12, 8, 12, 12),
            Spacing             = 8,
            Children            = { ok, cancel },
        };

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(tabs);
        Content = root;
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text, Margin = new Thickness(0, 0, 0, 3), FontSize = 11, Opacity = 0.7,
    };

    /// <summary>
    /// Shows the dialog and returns true if the user clicked OK (changes were applied).
    /// Nothing is written to the document otherwise.
    /// </summary>
    public async Task<bool> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        return _applied;
    }
}
