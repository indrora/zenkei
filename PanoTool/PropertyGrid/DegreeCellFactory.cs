using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Renders a numeric property decorated with <see cref="DegreesAttribute"/> (suffix "°")
/// or <see cref="UnitAttribute"/> (any suffix) as a NumericUpDown with the unit shown
/// inside the box.  Min/max come from a <see cref="RangeAttribute"/> on the property;
/// without one, degrees default to 0–360 and other units are unbounded.
///
/// Nullable properties (<c>double?</c>) are settings that can be left on a default: an
/// empty box means "not set" and shows the default as its placeholder (the inherited
/// value when the grid can supply one, else the word "default"); while a value is set,
/// a reset button beside the box puts it back to the default.
/// Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/>.
/// </summary>
public class DegreeCellFactory : AbstractCellEditFactory
{
    // Higher = earlier. NumericCellEditFactory is −9 999 900.
    public override int ImportPriority => 1000;

    // (edited object, property name) → the value the property has when left unset.
    private readonly Func<object, string, object?>? _inherited;

    public DegreeCellFactory(Func<object, string, object?>? inherited = null) => _inherited = inherited;

    /// <summary>NumericUpDown that can tell the factory's refreshes from user edits.</summary>
    private sealed class CellNumericUpDown : NumericUpDown
    {
        public bool IsRefreshing { get; set; }
        protected override Type StyleKeyOverride => typeof(NumericUpDown);
    }

    /// <summary>The whole cell: the box, and for nullable properties the reset button.</summary>
    private sealed class DegreeCell : Grid
    {
        public required CellNumericUpDown Box { get; init; }
        public Button? Reset { get; init; }
        public required string Suffix { get; init; }
    }

    private static string? SuffixFor(PropertyCellContext context)
    {
        if (context.Property.Attributes.OfType<DegreesAttribute>().Any()) return "°";
        return context.Property.Attributes.OfType<UnitAttribute>().FirstOrDefault()?.Suffix;
    }

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        var suffix = SuffixFor(context);
        if (suffix == null) return null;

        var isDegrees  = context.Property.Attributes.OfType<DegreesAttribute>().Any();
        var valueType  = Nullable.GetUnderlyingType(context.Property.PropertyType) ?? context.Property.PropertyType;
        var isNullable = Nullable.GetUnderlyingType(context.Property.PropertyType) != null;

        decimal min = isDegrees ? 0m : -1_000_000_000m;
        decimal max = isDegrees ? 360m : 1_000_000_000m;
        var rangeAttr = context.Property.Attributes.OfType<RangeAttribute>().FirstOrDefault();
        if (rangeAttr != null)
        {
            try
            {
                min = Convert.ToDecimal(rangeAttr.Minimum);
                max = Convert.ToDecimal(rangeAttr.Maximum);
            }
            catch { /* keep defaults */ }
        }

        // One step of the spinner: whole units, or finer for a setting whose whole
        // range is small (friction 0–1, touch speed 0.1–10).
        var span = max - min;
        var step = span <= 1m ? 0.05m : span <= 10m ? 0.1m : 1m;

        var nud = new CellNumericUpDown
        {
            Minimum         = min,
            Maximum         = max,
            Increment       = step,
            FormatString    = "0.##",
            AllowSpin       = true,
            // Shown while a nullable value is unset; refined in Refresh.
            PlaceholderText = isNullable ? ResetToDefault.Placeholder : null,
        };

        nud.SetValue(TextBox.InnerRightContentProperty, new TextBlock
        {
            Text              = suffix,
            Padding           = new Thickness(0, 0, 5, 0),
            Foreground        = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var reset = isNullable ? ResetToDefault.CreateButton() : null;
        var cell  = new DegreeCell
        {
            Box               = nud,
            Reset             = reset,
            Suffix            = suffix,
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        cell.Children.Add(nud);
        if (reset != null)
        {
            Grid.SetColumn(reset, 1);
            cell.Children.Add(reset);
            reset.Click += (_, _) =>
            {
                SetAndRaise(context, cell, null, context.GetValue());
                // The model normally notifies and the grid refreshes the cell; do it
                // here as well for objects that do not raise change notifications.
                Refresh(cell, context);
            };
        }

        nud.ValueChanged += (_, _) =>
        {
            if (nud.IsRefreshing) return; // our own update from the model, not an edit

            if (nud.Value is not { } v)
            {
                // Box cleared: "not set" for a nullable property; otherwise ignore and
                // keep the current value (a plain number cannot be empty).
                if (isNullable)
                {
                    SetAndRaise(context, cell, null, context.GetValue());
                    UpdateResetButton(cell, context);
                }
                return;
            }

            // Convert to the property's own numeric type (Convert.ChangeType cannot
            // target Nullable<T>, hence valueType rather than PropertyType).
            object newValue;
            try { newValue = Convert.ChangeType((double)v, valueType); }
            catch { return; }
            SetAndRaise(context, cell, newValue, context.GetValue());
            UpdateResetButton(cell, context);
        };

        return cell;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not DegreeCell cell) return false;
        if (SuffixFor(context) == null) return false;

        ValidateProperty(cell, context.Property, context.Target);
        Refresh(cell, context);
        return true;
    }

    /// <summary>Shows the model's current value, the default it falls back to, and the reset button.</summary>
    private void Refresh(DegreeCell cell, PropertyCellContext context)
    {
        var raw = context.Property.GetValue(context.Target);
        decimal? value;
        try { value = raw == null ? null : Convert.ToDecimal(raw); }
        catch { value = null; }

        var nud = cell.Box;
        nud.IsRefreshing = true;
        try { nud.Value = value; }
        finally { nud.IsRefreshing = false; }

        UpdateResetButton(cell, context);
    }

    /// <summary>The reset button shows only while the value is set; the placeholder names the default.</summary>
    private void UpdateResetButton(DegreeCell cell, PropertyCellContext context)
    {
        if (cell.Reset == null) return; // not a setting with a default

        object? inherited = null;
        try { inherited = context.Target == null ? null : _inherited?.Invoke(context.Target, context.Property.Name); }
        catch { /* a provider problem must not break the cell */ }

        cell.Box.PlaceholderText = ResetToDefault.Describe(inherited) ?? ResetToDefault.Placeholder;
        cell.Reset.IsVisible     = context.Property.GetValue(context.Target) != null;
        ToolTip.SetTip(cell.Reset, ResetToDefault.ToolTipFor(inherited, cell.Suffix));
    }

    /// <summary>
    /// Treat changes smaller than 1e-9 as no-ops to avoid precision churn
    /// from radian ↔ degree roundtripping in the model.
    /// </summary>
    protected override bool CheckIsPropertyChanged(
        PropertyCellContext context, object? oldValue, object? newValue)
    {
        if (oldValue is double old && newValue is double nv)
            return Math.Abs(old - nv) > 1e-9;
        return base.CheckIsPropertyChanged(context, oldValue, newValue);
    }
}
