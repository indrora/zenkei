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
/// Tabler, Iconoir) — thousands each, so there is a search box — and say how to colour
/// it: the icon's own colour, and optionally a badge colour of its own instead of the
/// marker type's.  The dialog only chooses; the caller adds the icon to the project as
/// a custom marker icon.
/// </summary>
public sealed class IconSetBrowserDialog : DialogWindow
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
    private readonly ColorChoice  _iconColor;
    private readonly CheckBox     _ownBadge;
    private readonly ColorChoice  _badgeColor;

    // What was clicked in the grid; the colours are added when it is read.
    private (MarkerIconTheme Theme, string Name)? _picked;

    private IconSetChoice? _result;

    /// <summary>The icon currently picked in the grid with the colours chosen for it, or null.</summary>
    internal IconSetChoice? Selection => _picked is { } picked
        ? new IconSetChoice(picked.Theme, picked.Name, _iconColor.Color,
            _ownBadge.IsChecked == true ? _badgeColor.Color : null)
        : null;

    /// <param name="startWith">The set shown first (normally the tour's marker theme).</param>
    public IconSetBrowserDialog(MarkerIconTheme startWith = MarkerIconTheme.Fluent)
    {
        Title                 = "Add an Icon from an Icon Set";
        Width                 = Columns * CellSize + 60;
        Height                = 640;
        MinHeight             = 440;
        CanResize             = true;
        MinWidth              = Width;
        MaxWidth              = Width;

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

        // ── Colours ──────────────────────────────────────────────────────────
        // White on the marker type's colour is how the built-in icons look, so that is
        // where this starts; either can be changed.
        _iconColor  = new ColorChoice("#FFFFFF");
        _badgeColor = new ColorChoice("#1E88E5") { IsEnabled = false };
        _ownBadge   = new CheckBox { Content = "Badge colour", VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_ownBadge,
            "Give the icon a badge colour of its own. Otherwise it takes the colour of the marker it is used on "
            + "(grey for information, green for scene links, blue for web links, purple for attachments).");

        var colours = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("120,*"),
            RowDefinitions    = new RowDefinitions("Auto,6,Auto"),
            Margin            = new Thickness(12, 10, 12, 0),
        };
        var iconLabel = new TextBlock { Text = "Icon colour", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_iconColor, 1);
        Grid.SetRow(_ownBadge, 2);
        Grid.SetRow(_badgeColor, 2);
        Grid.SetColumn(_badgeColor, 1);
        colours.Children.Add(iconLabel);
        colours.Children.Add(_iconColor);
        colours.Children.Add(_ownBadge);
        colours.Children.Add(_badgeColor);

        _iconColor.Changed  += UpdatePreview;
        _badgeColor.Changed += UpdatePreview;
        _ownBadge.IsCheckedChanged += (_, _) =>
        {
            _badgeColor.IsEnabled = _ownBadge.IsChecked == true;
            UpdatePreview();
        };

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
        DockPanel.SetDock(colours, Avalonia.Controls.Dock.Bottom);
        DockPanel.SetDock(_count, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(colours);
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
        _picked            = (theme, name);
        _preview.IconTheme = theme;
        _preview.IconName  = name;
        _selectedName.Text = name;
        _add.IsEnabled     = true;
        UpdatePreview();
    }

    private void ClearSelection()
    {
        _picked            = null;
        _preview.IconName  = null;
        _selectedName.Text = "Pick an icon above.";
        _add.IsEnabled     = false;
    }

    /// <summary>Shows the picked icon in the chosen colours, as it will look on a marker.</summary>
    private void UpdatePreview()
    {
        _preview.IconColor  = Color.Parse(_iconColor.Color);
        _preview.BadgeColor = _ownBadge.IsChecked == true ? Color.Parse(_badgeColor.Color) : null;
    }

    /// <summary>Sets the colours as the controls would (for tests).</summary>
    internal void ChooseColors(string iconColor, string? badgeColor)
    {
        _iconColor.Color = iconColor;
        _ownBadge.IsChecked = badgeColor != null;
        if (badgeColor != null) _badgeColor.Color = badgeColor;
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
        await ShowModalAsync(owner);
        return _result;
    }

    private sealed record IconRow(MarkerIconTheme Theme, string[] Names);

    /// <summary>
    /// One icon as it will look on a marker: by default white on a grey disc (the disc
    /// takes the marker type's colour once the icon is in use), or in the colours set
    /// through <see cref="IconColor"/> and <see cref="BadgeColor"/>.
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

        public static readonly StyledProperty<Color> IconColorProperty =
            AvaloniaProperty.Register<IconTile, Color>(nameof(IconColor), Colors.White);
        public static readonly StyledProperty<Color?> BadgeColorProperty =
            AvaloniaProperty.Register<IconTile, Color?>(nameof(BadgeColor));

        /// <summary>Colour of the glyph.</summary>
        public Color IconColor { get => GetValue(IconColorProperty); set => SetValue(IconColorProperty, value); }
        /// <summary>Colour of the disc; null for the neutral grey that stands for "the marker type's colour".</summary>
        public Color? BadgeColor { get => GetValue(BadgeColorProperty); set => SetValue(BadgeColorProperty, value); }

        static IconTile() => AffectsRender<IconTile>(
            IconThemeProperty, IconNameProperty, IconColorProperty, BadgeColorProperty);

        public override void Render(DrawingContext context)
        {
            var size = Math.Min(Bounds.Width, Bounds.Height);
            if (size <= 0) return;
            var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
            var radius = size / 2 - 1;

            var (fill, border) = MarkerIconLibrary.ColorsFor("info");
            if (BadgeColor is { } badge)
            {
                fill   = badge;
                border = Color.Parse(IconSet.Lighten(badge.ToString()));
            }
            context.DrawEllipse(new SolidColorBrush(fill), new Pen(new SolidColorBrush(border), 1), center, radius, radius);

            // White is what every tile in the grid uses, so those come from the cache;
            // another colour is only ever the one preview tile.
            IImage? image = null;
            if (IconColor == Colors.White)
            {
                image = IconSets.WhiteImage(IconTheme, IconName);
            }
            else if (!string.IsNullOrWhiteSpace(IconName))
            {
                try
                {
                    var set = IconSets.For(IconTheme);
                    image = IconDrawing.FromBody(set.Body(IconName), set.Size, IconColor);
                }
                catch { image = null; }
            }
            if (image == null) return;
            var glyph = radius * 2 * 0.64;
            context.DrawImage(image, new Rect(center.X - glyph / 2, center.Y - glyph / 2, glyph, glyph));
        }
    }
}
