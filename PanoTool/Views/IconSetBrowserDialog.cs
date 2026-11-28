using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Zenkei.Icons;
using Zenkei.Services;
using Zenkei.ViewModels;

namespace Zenkei.Views;

/// <summary>
/// Lets the user pick any icon from any of the bundled icon sets (Fluent, Material,
/// Tabler, Iconoir) — thousands each, so there is a search box.  The dialog only
/// chooses; the caller adds the icon to the project as a custom marker icon.
/// </summary>
public sealed class IconSetBrowserDialog : Window
{
    /// <summary>Icons per row of the grid.  The dialog's width is fixed to fit them.</summary>
    internal const int Columns = 9;
    private const int CellSize = 46;

    private readonly ComboBox     _sets;
    private readonly TextBox      _search;
    private readonly ItemsControl _grid;
    private readonly TextBlock    _count;
    private readonly TextBlock    _selectedName;
    private readonly IconTile     _preview;
    private readonly Button       _add;

    private IconSetChoice? _result;

    /// <summary>The icon currently picked in the grid, or null.</summary>
    internal IconSetChoice? Selection { get; private set; }

    /// <param name="startWith">The set shown first (normally the tour's marker theme).</param>
    public IconSetBrowserDialog(MarkerIconTheme startWith = MarkerIconTheme.Fluent)
    {
        Title                 = "Add an Icon from an Icon Set";
        Width                 = Columns * CellSize + 60;
        Height                = 560;
        MinHeight             = 360;
        CanResize             = true;
        MinWidth              = Width;
        MaxWidth              = Width;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar         = false;

        _sets = new ComboBox
        {
            ItemsSource  = IconSets.Themes,
            SelectedItem = IconSets.Themes.Contains(startWith) ? startWith : MarkerIconTheme.Fluent,
            MinWidth     = 130,
            ItemTemplate = new FuncDataTemplate<MarkerIconTheme>((theme, _) =>
                new TextBlock { Text = EnumDescriptionConverter.Describe(theme) }),
        };
        _search = new TextBox { PlaceholderText = "Search, e.g. \"anchor\" or \"arrow up\"" };

        var top = new DockPanel { Margin = new Thickness(12, 12, 12, 8) };
        DockPanel.SetDock(_sets, Avalonia.Controls.Dock.Left);
        top.Children.Add(_sets);
        _search.Margin = new Thickness(8, 0, 0, 0);
        top.Children.Add(_search);

        // Rows of icons rather than one item per icon: the rows are virtualised, so a
        // set of seven thousand costs no more than what is on screen.
        _grid = new ItemsControl
        {
            ItemsPanel   = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<IconRow>((row, _) =>
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                if (row == null) return panel;
                foreach (var name in row.Names)
                {
                    var tile = new Button
                    {
                        Width = CellSize, Height = CellSize, Padding = new Thickness(0),
                        Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                        Content = new IconTile { IconTheme = row.Theme, IconName = name, Width = 34, Height = 34 },
                        Tag = name,
                    };
                    ToolTip.SetTip(tile, name);
                    tile.Click += (_, _) => Select(row.Theme, name);
                    tile.DoubleTapped += (_, _) => { Select(row.Theme, name); Accept(); };
                    panel.Children.Add(tile);
                }
                return panel;
            }),
        };
        var scroller = new ScrollViewer
        {
            Content = _grid,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Margin = new Thickness(12, 0),
        };

        _count = new TextBlock { FontSize = 11, Opacity = 0.6, Margin = new Thickness(12, 6, 12, 0) };

        _preview      = new IconTile { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
        _selectedName = new TextBlock
        {
            Text = "Pick an icon above.", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _add = new Button { Content = "Add to Project", IsDefault = true, IsEnabled = false, MinWidth = 110 };
        _add.Click += (_, _) => Accept();
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close();

        var bottom = new DockPanel { Margin = new Thickness(12, 10, 12, 12) };
        DockPanel.SetDock(cancel, Avalonia.Controls.Dock.Right);
        DockPanel.SetDock(_add, Avalonia.Controls.Dock.Right);
        DockPanel.SetDock(_preview, Avalonia.Controls.Dock.Left);
        bottom.Children.Add(cancel);
        bottom.Children.Add(_add);
        bottom.Children.Add(_preview);
        bottom.Children.Add(_selectedName);

        var root = new DockPanel();
        DockPanel.SetDock(top, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(bottom, Avalonia.Controls.Dock.Bottom);
        DockPanel.SetDock(_count, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_count);
        root.Children.Add(scroller);
        Content = root;

        _sets.SelectionChanged += (_, _) => { ClearSelection(); Refresh(); };
        _search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Refresh(); };
        Refresh();
    }

    /// <summary>The set currently shown.</summary>
    internal MarkerIconTheme CurrentTheme => _sets.SelectedItem is MarkerIconTheme theme ? theme : MarkerIconTheme.Fluent;

    /// <summary>Names matching the search box, in the order shown (for tests).</summary>
    internal IReadOnlyList<string> ShownNames { get; private set; } = [];

    /// <summary>Re-runs the search and rebuilds the rows.</summary>
    private void Refresh()
    {
        var theme = CurrentTheme;
        IconSet set;
        try
        {
            set = IconSets.For(theme);
        }
        catch (Exception ex)
        {
            // The data is part of the program; if it cannot be read, say so rather than crash.
            ShownNames        = [];
            _grid.ItemsSource = null;
            _count.Text       = $"The {EnumDescriptionConverter.Describe(theme)} icons could not be loaded: {ex.Message}";
            return;
        }

        var names = set.Search(_search.Text);
        ShownNames = names;

        var rows = new List<IconRow>((names.Count + Columns - 1) / Columns);
        for (var i = 0; i < names.Count; i += Columns)
            rows.Add(new IconRow(theme, names.Skip(i).Take(Columns).ToArray()));
        _grid.ItemsSource = rows;

        _count.Text = names.Count == set.Names.Count
            ? $"{set.Name} {set.Version} · {set.Names.Count:N0} icons · {set.License} licence"
            : $"{names.Count:N0} of {set.Names.Count:N0} icons in {set.Name}";
    }

    /// <summary>Picks an icon (as clicking its tile does).</summary>
    internal void Select(MarkerIconTheme theme, string name)
    {
        Selection          = new IconSetChoice(theme, name);
        _preview.IconTheme = theme;
        _preview.IconName  = name;
        _selectedName.Text = name;
        _add.IsEnabled     = true;
    }

    private void ClearSelection()
    {
        Selection          = null;
        _preview.IconName  = null;
        _selectedName.Text = "Pick an icon above.";
        _add.IsEnabled     = false;
    }

    private void Accept()
    {
        if (Selection == null) return;
        _result = Selection;
        Close();
    }

    /// <summary>Shows the dialog; returns the chosen icon, or null if it was cancelled.</summary>
    public async Task<IconSetChoice?> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        return _result;
    }

    private sealed record IconRow(MarkerIconTheme Theme, string[] Names);

    /// <summary>
    /// One icon as it will look on a marker: white on a grey disc.  (The disc takes the
    /// marker type's colour once the icon is in use.)
    /// </summary>
    internal sealed class IconTile : Control
    {
        // "IconTheme", not "Theme": every control already has a Theme (its control theme).
        public static readonly StyledProperty<MarkerIconTheme> IconThemeProperty =
            AvaloniaProperty.Register<IconTile, MarkerIconTheme>(nameof(IconTheme));
        public static readonly StyledProperty<string?> IconNameProperty =
            AvaloniaProperty.Register<IconTile, string?>(nameof(IconName));

        public MarkerIconTheme IconTheme { get => GetValue(IconThemeProperty); set => SetValue(IconThemeProperty, value); }
        public string? IconName { get => GetValue(IconNameProperty); set => SetValue(IconNameProperty, value); }

        static IconTile() => AffectsRender<IconTile>(IconThemeProperty, IconNameProperty);

        public override void Render(DrawingContext context)
        {
            var size = Math.Min(Bounds.Width, Bounds.Height);
            if (size <= 0) return;
            var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
            var radius = size / 2 - 1;

            var (fill, border) = MarkerIconLibrary.ColorsFor("info");
            context.DrawEllipse(new SolidColorBrush(fill), new Pen(new SolidColorBrush(border), 1), center, radius, radius);

            if (IconSets.WhiteImage(IconTheme, IconName) is not { } image) return;
            var glyph = radius * 2 * 0.64;
            context.DrawImage(image, new Rect(center.X - glyph / 2, center.Y - glyph / 2, glyph, glyph));
        }
    }
}
