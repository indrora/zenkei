using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Renders a <c>bool?</c> property — a yes/no setting that can be left on a default —
/// as a check box plus a reset button.
///
/// While the value is not set (null) the box shows the default in effect, dimmed and
/// captioned "default"; ticking or clearing it makes the choice explicit, and the
/// reset button (shown only then) goes back to following the default.
/// Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/>.
/// </summary>
public class InheritableBoolCellFactory : AbstractCellEditFactory
{
    // Ahead of the stock check-box factory, which does not know about "not set".
    public override int ImportPriority => 1000;

    // (edited object, property name) → the value the property has when left unset.
    private readonly Func<object, string, object?>? _inherited;

    public InheritableBoolCellFactory(Func<object, string, object?>? inherited = null) => _inherited = inherited;

    private sealed class BoolCell : Grid
    {
        public required CheckBox Box { get; init; }
        public required Button Reset { get; init; }
        public bool IsRefreshing { get; set; }
    }

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (context.Property.PropertyType != typeof(bool?)) return null;

        var box   = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
        var reset = ResetToDefault.CreateButton();
        var cell  = new BoolCell
        {
            Box               = box,
            Reset             = reset,
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        cell.Children.Add(box);
        Grid.SetColumn(reset, 1);
        cell.Children.Add(reset);

        box.IsCheckedChanged += (_, _) =>
        {
            if (cell.IsRefreshing) return; // our own update from the model, not a click
            SetAndRaise(context, cell, box.IsChecked == true, context.GetValue());
            Refresh(cell, context);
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
        if (context.CellEdit is not BoolCell cell) return false;
        if (context.Property.PropertyType != typeof(bool?)) return false;

        ValidateProperty(cell, context.Property, context.Target);
        Refresh(cell, context);
        return true;
    }

    private void Refresh(BoolCell cell, PropertyCellContext context)
    {
        var value = context.Property.GetValue(context.Target) as bool?;

        object? inherited = null;
        try { inherited = context.Target == null ? null : _inherited?.Invoke(context.Target, context.Property.Name); }
        catch { /* a provider problem must not break the cell */ }

        cell.IsRefreshing = true;
        try
        {
            // Unset: show what is in effect, so the box never lies about the outcome.
            cell.Box.IsChecked = value ?? (inherited as bool? ?? false);
            cell.Box.Content   = value == null ? ResetToDefault.Placeholder : null;
            cell.Box.Opacity   = value == null ? 0.6 : 1.0;
        }
        finally { cell.IsRefreshing = false; }

        cell.Reset.IsVisible = value != null;
        ToolTip.SetTip(cell.Reset, ResetToDefault.ToolTipFor(inherited));
    }
}
