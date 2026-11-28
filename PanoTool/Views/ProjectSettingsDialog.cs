using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Zenkei.Controls;
using Zenkei.Icons;
using Zenkei.Models;

namespace Zenkei.Views;

/// <summary>
/// Modal dialog for the tour-wide settings, on three tabs:
///   • General — title, author, first scene, marker icon style;
///   • Scene defaults — the viewer settings every scene inherits and can override
///     (field of view, zoom and look limits, auto-rotate, compass, horizon, coverage);
///   • Viewer — how the viewer as a whole behaves (which controls it shows, mouse,
///     keyboard and touch, transitions, background).
/// The last two use the same property grid as the Properties panel; a setting left
/// empty shows the viewer's built-in value as its placeholder.
///
/// Everything is edited on a working copy; the document is only written when the
/// user clicks OK, so Cancel has nothing to put back.
/// </summary>
public sealed class ProjectSettingsDialog : DialogWindow
{
    private readonly TourDefaults      _working;
    private readonly TourViewerOptions _workingViewer;
    private bool                       _applied;

    private readonly TextBox  _title;
    private readonly TextBox  _author;
    private readonly ComboBox _firstScene;
    private readonly ComboBox _theme;

    /// <summary>The working copy the Scene defaults tab edits (exposed for tests).</summary>
    internal TourDefaults WorkingDefaults => _working;

    /// <summary>The working copy the Viewer tab edits (exposed for tests).</summary>
    internal TourViewerOptions WorkingViewer => _workingViewer;

    public ProjectSettingsDialog(TourDocument doc, IEnumerable<string> sceneIds)
    {
        ArgumentNullException.ThrowIfNull(doc);
        _working       = doc.Default.Clone();
        _workingViewer = doc.Viewer.Clone();

        Title                 = T(S.ProjectSettings);
        Width                 = 440;
        Height                = 560;
        MinWidth              = 380;
        MinHeight             = 360;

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
            // Each theme by its label from the resources, not its name in the code.
            ItemTemplate        = new Avalonia.Controls.Templates.FuncDataTemplate<MarkerIconTheme>(
                (theme, _) => new TextBlock { Text = T(theme) }),
            SelectedItem        = _working.MarkerTheme,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin              = new Thickness(0, 0, 0, 10),
        };

        var general = new StackPanel
        {
            Margin = new Thickness(12, 14, 12, 4),
            Children =
            {
                Caption(T(S.Title)),                 _title,
                Caption(T(S.Author)),                _author,
                Caption(T(S.DefaultFirstScene)), _firstScene,
                Caption(T(S.MarkerIconStyle)),     _theme,
            },
        };

        // ── Scene defaults / Viewer ──────────────────────────────────────────
        var sceneDefaults = GridTab(_working, T(S.TheseApplyToEverySceneAScene));
        var viewer = GridTab(_workingViewer, T(S.TheseApplyToTheTourAsA));

        var tabs = new TabControl
        {
            Items =
            {
                new TabItem { Header = T(S.General),        Content = general },
                new TabItem { Header = T(S.SceneDefaults), Content = sceneDefaults },
                new TabItem { Header = T(S.Viewer),         Content = viewer },
            },
        };

        // ── Buttons ──────────────────────────────────────────────────────────
        var ok = new Button { Content = T(S.Ok), IsDefault = true, MinWidth = 80 };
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
            doc.Viewer.CopyFrom(_workingViewer);
            _applied = true;
            Close();
        };

        var cancel = new Button { Content = T(S.Cancel), IsCancel = true, MinWidth = 80 };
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

    /// <summary>A tab of settings: a short note above a property grid editing <paramref name="subject"/>.</summary>
    private static DockPanel GridTab(object subject, string noteText)
    {
        var note = new TextBlock
        {
            Text         = noteText,
            FontSize     = 11,
            Opacity      = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin       = new Thickness(12, 10, 12, 6),
        };
        var grid = new ZenkeiPropertyGrid
        {
            // At tour level, what an unset setting falls back to is the viewer itself.
            InheritedValueProvider = (_, property) => ViewerBuiltIns.Get(property),
            // Tour-wide limits that contradict each other are called out as they are typed.
            ProblemProvider        = (target, property) => target is TourDefaults defaults
                ? ViewLimitCheck.ForTour(defaults).GetValueOrDefault(property)
                : null,
            DataContext            = subject,
        };
        var tab = new DockPanel();
        DockPanel.SetDock(note, Avalonia.Controls.Dock.Top);
        tab.Children.Add(note);
        tab.Children.Add(grid);
        return tab;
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
        await ShowModalAsync(owner);
        return _applied;
    }
}
