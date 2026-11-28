using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Zenkei.Models;

namespace Zenkei.Views;

/// <summary>
/// A small colour chooser for dialogs: a swatch, a box for "#RRGGBB" (or "#RGB"), and a
/// row of ready-made colours to click.  The colour is always a valid "#RRGGBB"; text
/// that does not read as a colour is left in the box and changes nothing.
/// </summary>
internal sealed class ColorChoice : StackPanel
{
    /// <summary>The ready-made colours, in the order shown.</summary>
    public static readonly IReadOnlyList<string> Palette =
        ["#FFFFFF", "#000000", "#FFC800", "#E53935", "#FB8C00", "#43A047", "#1E88E5", "#8E24AA"];

    private readonly Border  _swatch;
    private readonly TextBox _box;
    private string _color;
    private bool   _refreshing;

    /// <summary>Raised when the colour changed (typed, or picked from the palette).</summary>
    public event Action? Changed;

    public ColorChoice(string initial)
    {
        Orientation = Orientation.Horizontal;
        Spacing     = 6;
        _color      = TourViewerOptions.NormalizeColor(initial) ?? "#FFFFFF";

        _swatch = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center,
        };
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
            Children.Add(pick);
        }
        UpdateSwatch();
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
        Changed?.Invoke();
    }

    private void UpdateSwatch() =>
        _swatch.Background = new SolidColorBrush(Avalonia.Media.Color.Parse(_color));
}
