using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using Zenkei.Controls;
using Zenkei.Icons;
using Zenkei.Models.Markers;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Renders a string property decorated with <see cref="MarkerIconAttribute"/> as a
/// drop-down of the built-in marker icons, each shown as the badge it will produce.
/// The first entry, "Default", stores null so the marker follows its type's icon.
/// Registered by <see cref="ZenkeiPropertyGrid"/>.
/// </summary>
public class MarkerIconCellFactory : AbstractCellEditFactory
{
    /// <summary>One row of the picker.  <see cref="Name"/> is the value stored on the marker.</summary>
    private sealed record Choice(string? Name, string Label, string MarkerType);

    public override int ImportPriority => 1500;

    private static bool Handles(PropertyCellContext context) =>
        context.Property.PropertyType == typeof(string)
        && context.Property.Attributes.OfType<MarkerIconAttribute>().Any();

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (!Handles(context)) return null;

        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight   = 320,
            ItemTemplate = new FuncDataTemplate<Choice>((choice, _) =>
            {
                // Built when the row is realised; choice can be null for recycled containers.
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (choice == null) return row;
                row.Children.Add(new MarkerIconView
                {
                    MarkerType        = choice.MarkerType,
                    IconName          = choice.Name,
                    Width             = 20,
                    Height            = 20,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(new TextBlock
                {
                    Text              = choice.Label,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                return row;
            }),
        };

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not Choice choice) return;
            var current = context.GetValue() as string;
            // Selection is also set programmatically from HandlePropertyChanged; only
            // write back when the user actually picked something different.
            if (SameName(choice.Name, current)) return;
            SetAndRaise(context, combo, choice.Name, current);
        };

        return combo;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not ComboBox combo) return false;
        if (!Handles(context)) return false;

        ValidateProperty(combo, context.Property, context.Target);

        var markerType = (context.Target as MarkerBase)?.Type ?? "info";
        var current    = context.Property.GetValue(context.Target) as string;

        var choices = new List<Choice>(MarkerIconLibrary.All.Count + 2)
        {
            new(null, $"Default ({MarkerIconLibrary.DefaultFor(markerType).DisplayName})", markerType),
        };
        choices.AddRange(MarkerIconLibrary.All.Select(i => new Choice(i.Name, i.DisplayName, markerType)));

        // A name the library does not know (custom icon from a legacy project, or a
        // typo in hand-edited YAML): list it so opening the grid never discards it.
        if (!string.IsNullOrWhiteSpace(current) && !MarkerIconLibrary.TryGet(current, out _))
            choices.Add(new Choice(current, $"{current} (custom)", markerType));

        combo.ItemsSource  = choices;
        combo.SelectedItem = choices.FirstOrDefault(c => SameName(c.Name, current)) ?? choices[0];
        return true;
    }

    // null and "" both mean "no override"; names are case-insensitive like the library.
    private static bool SameName(string? a, string? b) =>
        string.Equals(
            string.IsNullOrWhiteSpace(a) ? null : a.Trim(),
            string.IsNullOrWhiteSpace(b) ? null : b.Trim(),
            StringComparison.OrdinalIgnoreCase);
}
