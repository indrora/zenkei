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
/// Nullable properties (<c>double?</c>) are supported: an empty box means "not set",
/// and clearing the box writes null.
/// Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/>.
/// </summary>
public class DegreeCellFactory : AbstractCellEditFactory
{
    // Higher = earlier. NumericCellEditFactory is −9 999 900.
    public override int ImportPriority => 1000;

    /// <summary>NumericUpDown that can tell the factory's refreshes from user edits.</summary>
    private sealed class CellNumericUpDown : NumericUpDown
    {
        public bool IsRefreshing { get; set; }
        protected override Type StyleKeyOverride => typeof(NumericUpDown);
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

        var nud = new CellNumericUpDown
        {
            Minimum         = min,
            Maximum         = max,
            Increment       = 1,
            FormatString    = "0.##",
            AllowSpin       = true,
            // Shown while a nullable value is unset.
            PlaceholderText = isNullable ? "default" : null,
        };

        nud.SetValue(TextBox.InnerRightContentProperty, new TextBlock
        {
            Text              = suffix,
            Padding           = new Thickness(0, 0, 5, 0),
            Foreground        = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center,
        });

        nud.ValueChanged += (_, _) =>
        {
            if (nud.IsRefreshing) return; // our own update from the model, not an edit

            if (nud.Value is not { } v)
            {
                // Box cleared: "not set" for a nullable property; otherwise ignore and
                // keep the current value (a plain number cannot be empty).
                if (isNullable) SetAndRaise(context, nud, null, context.GetValue());
                return;
            }

            // Convert to the property's own numeric type (Convert.ChangeType cannot
            // target Nullable<T>, hence valueType rather than PropertyType).
            object newValue;
            try { newValue = Convert.ChangeType((double)v, valueType); }
            catch { return; }
            SetAndRaise(context, nud, newValue, context.GetValue());
        };

        return nud;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not CellNumericUpDown nud) return false;
        if (SuffixFor(context) == null) return false;

        ValidateProperty(nud, context.Property, context.Target);

        var raw = context.Property.GetValue(context.Target);
        decimal? value;
        try { value = raw == null ? null : Convert.ToDecimal(raw); }
        catch { value = null; }

        nud.IsRefreshing = true;
        try { nud.Value = value; }
        finally { nud.IsRefreshing = false; }
        return true;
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
