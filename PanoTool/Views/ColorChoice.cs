using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Zenkei.Models;

namespace Zenkei.Views;

/// <summary>
/// A small colour chooser for dialogs: a swatch, a box for "#RRGGBB" (or "#RGB"), and a
/// few ready-made colours to click.  Clicking the swatch opens Avalonia's full picker
/// (spectrum, hex) for any other colour.  The colour is always a valid
/// "#RRGGBB"; text that does not read as a colour is left in the box and changes nothing.
/// </summary>
internal sealed class ColorChoice : StackPanel
{
    /// <summary>The ready-made colours, in the order shown.</summary>
    public static readonly IReadOnlyList<string> Palette =
        ["#FFFFFF", "#000000", "#FFC800", "#1E88E5"];

    private readonly Button  _swatch;
    private readonly List<Button> _paletteButtons = [];
    private readonly TextBox _box;
    private string _color;
    private bool   _refreshing;
    private ColorView? _picker;   // created when first opened
    private bool   _syncingPicker;

    /// <summary>Raised when the colour changed (typed, or picked from the palette).</summary>
    public event Action? Changed;

    public ColorChoice(string initial)
    {
        Orientation = Orientation.Horizontal;
        Spacing     = 6;
        _color      = TourViewerOptions.NormalizeColor(initial) ?? "#FFFFFF";

        // The swatch is a button: clicking it opens the full picker.
        _swatch = new Button
        {
            Width = 26, Height = 26, Padding = new Thickness(0), CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(_swatch, T(S.MoreColours));
        _box = new TextBox
        {
            Text = _color, MaxLength = 7, Width = 92, VerticalAlignment = VerticalAlignment.Center,
        };
        // Synchronous: by the time TextChanged is raised the dialog may have moved on.
        _box.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || _refreshing) return;
            if (TourViewerOptions.NormalizeColor(_box.Text) is { } typed && typed != _color)
                Apply(typed, rewriteText: false); // leave "#abc" as the user typed it
        };

        Children.Add(_swatch);
        Children.Add(_box);

        foreach (var color in Palette)
        {
            var pick = new Button
            {
                Width = 20, Height = 20, Padding = new Thickness(0), CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Avalonia.Media.Color.Parse(color)),
                BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center, Tag = color,
            };
            ToolTip.SetTip(pick, color);
            pick.Click += (_, _) => Color = color;
            _paletteButtons.Add(pick);
            Children.Add(pick);
        }
        _swatch.Flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content   = BuildPicker(),   // the full picker; opened by clicking the swatch
        };
        UpdateSwatch();
    }

    /// <summary>
    /// Avalonia's ColorView without transparency: markers take a plain "#RRGGBB", and an
    /// alpha slider would only offer a value that is then dropped.
    /// </summary>
    private ColorView BuildPicker()
    {
        _picker = new ColorView
        {
            IsAlphaEnabled = false, IsAlphaVisible = false,
            IsColorPaletteVisible = false, IsColorModelVisible = false,
            Color = Avalonia.Media.Color.Parse(_color),
        };
        _picker.ColorChanged += (_, e) =>
        {
            // Our own write-back (below) must not come round again as a pick.
            if (_syncingPicker) return;
            Color = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
        };
        return _picker;
    }

    /// <summary>The chosen colour as "#RRGGBB".  Setting something unreadable is ignored.</summary>
    public string Color
    {
        get => _color;
        set
        {
            if (TourViewerOptions.NormalizeColor(value) is { } color && color != _color)
                Apply(color, rewriteText: true);
        }
    }

    /// <summary>The ready-made colour buttons (for tests).</summary>
    internal IReadOnlyList<Button> PaletteButtons => _paletteButtons;

    /// <summary>The text box (for tests and focus).</summary>
    internal TextBox Box => _box;

    private void Apply(string color, bool rewriteText)
    {
        _color = color;
        if (rewriteText)
        {
            _refreshing = true;
            try { _box.Text = color; }
            finally { _refreshing = false; }
        }
        UpdateSwatch();
        if (_picker != null)
        {
            _syncingPicker = true;
            try { _picker.Color = Avalonia.Media.Color.Parse(color); }
            finally { _syncingPicker = false; }
        }
        Changed?.Invoke();
    }

    private void UpdateSwatch() =>
        _swatch.Background = new SolidColorBrush(Avalonia.Media.Color.Parse(_color));
}
