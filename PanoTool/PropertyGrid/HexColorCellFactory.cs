using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using Zenkei.Models;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Marks a string property as an optional colour written "#RRGGBB".
/// <see cref="HexColorCellFactory"/> renders it as a swatch, a text box and a reset button.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class HexColorAttribute : Attribute { }

/// <summary>
/// Cell for a <see cref="HexColorAttribute"/> property: a swatch showing the colour in
/// effect, a box to type "#RRGGBB" (or "#RGB") into, and — while a colour is set — the
/// reset button that goes back to the default.
///
/// The model is updated as soon as the text reads as a colour; text that does not is
/// left in the box for the user to finish and changes nothing.  Emptying the box unsets
/// the colour.  Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/>.
/// </summary>
public class HexColorCellFactory : AbstractCellEditFactory
{
    public override int ImportPriority => 1000;

    // (edited object, property name) → the colour used when the property is unset.
    private readonly Func<object, string, object?>? _inherited;

    public HexColorCellFactory(Func<object, string, object?>? inherited = null) => _inherited = inherited;

    private sealed class ColorCell : Grid
    {
        public required Border Swatch { get; init; }
        public required TextBox Box { get; init; }
        public required Button Reset { get; init; }
        public bool IsRefreshing { get; set; }
    }

    private static bool Handles(PropertyCellContext context) =>
        context.Property.PropertyType == typeof(string)
        && context.Property.Attributes.OfType<HexColorAttribute>().Any();

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (!Handles(context)) return null;

        var swatch = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
            Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        var box   = new TextBox { MaxLength = 7, VerticalAlignment = VerticalAlignment.Center };
        var reset = ResetToDefault.CreateButton();
        var cell  = new ColorCell
        {
            Swatch = swatch, Box = box, Reset = reset,
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
        };
        Grid.SetColumn(box, 1);
        Grid.SetColumn(reset, 2);
        cell.Children.Add(swatch);
        cell.Children.Add(box);
        cell.Children.Add(reset);

        // Synchronous, like the multi-line text cell: TextChanged is raised later, by
        // which time the cell may be showing another object.
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || cell.IsRefreshing) return;

            var text = box.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                SetAndRaise(context, cell, null, context.GetValue());
            }
            else if (TourViewerOptions.NormalizeColor(text) is { } color)
            {
                // "#abc" is complete as far as the model goes, but leave the text alone
                // while it is being typed: only the swatch and the model follow.
                SetAndRaise(context, cell, color, context.GetValue());
            }
            else
            {
                return; // not a colour (yet): nothing changes
            }
            UpdateChrome(cell, context);
        };
        reset.Click += (_, _) =>
        {
            SetAndRaise(context, cell, null, context.GetValue());
            Refresh(cell, context);
        };

        return cell;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not ColorCell cell || !Handles(context)) return false;

        ValidateProperty(cell, context.Property, context.Target);
        Refresh(cell, context);
        return true;
    }

    /// <summary>Shows the model's value in the box, unless the box already reads as that colour.</summary>
    private void Refresh(ColorCell cell, PropertyCellContext context)
    {
        var value = context.Property.GetValue(context.Target) as string;

        // Do not rewrite "#abc" to "#AABBCC" under the user's cursor.
        if (TourViewerOptions.NormalizeColor(cell.Box.Text) != value || string.IsNullOrWhiteSpace(cell.Box.Text) != (value == null))
        {
            cell.IsRefreshing = true;
            try { cell.Box.Text = value ?? ""; }
            finally { cell.IsRefreshing = false; }
        }
        UpdateChrome(cell, context);
    }

    /// <summary>Swatch, placeholder and reset button for the current state.</summary>
    private void UpdateChrome(ColorCell cell, PropertyCellContext context)
    {
        var value = context.Property.GetValue(context.Target) as string;

        object? inherited = null;
        try { inherited = context.Target == null ? null : _inherited?.Invoke(context.Target, context.Property.Name); }
        catch { /* a provider problem must not break the cell */ }
        var fallback = TourViewerOptions.NormalizeColor(inherited as string);

        cell.Box.PlaceholderText = fallback ?? ResetToDefault.Placeholder;
        cell.Swatch.Background   = Color.TryParse(value ?? fallback, out var color)
            ? new SolidColorBrush(color)
            : Brushes.Transparent;
        cell.Swatch.Opacity  = value == null ? 0.6 : 1.0;
        cell.Reset.IsVisible = value != null;
        ToolTip.SetTip(cell.Reset, ResetToDefault.ToolTipFor(fallback));
    }
}
