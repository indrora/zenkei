using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Renders any string property decorated with <see cref="MultilineAttribute"/>
/// as an auto-sizing multi-line TextBox (AcceptsReturn = true, min 80px tall).
/// Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/>.
/// </summary>
public class MultilineTextCellFactory : AbstractCellEditFactory
{
    public override int ImportPriority => 1200;

    /// <summary>
    /// TextBox that can tell its own programmatic refreshes from user edits.
    /// Styled as a plain TextBox.
    /// </summary>
    private sealed class CellTextBox : TextBox
    {
        /// True while the factory is copying the model value into the box.
        public bool IsRefreshing { get; set; }

        protected override Type StyleKeyOverride => typeof(TextBox);
    }

    private static bool Handles(PropertyCellContext context) =>
        context.Property.PropertyType == typeof(string)
        && context.Property.Attributes.OfType<MultilineAttribute>().Any();

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (!Handles(context)) return null;

        var box = new CellTextBox
        {
            AcceptsReturn = true,
            TextWrapping  = Avalonia.Media.TextWrapping.Wrap,
            MinHeight     = 80,
            MaxHeight     = 200,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        // Write back synchronously from the Text property, and only for user edits.
        // TextBox.TextChanged is raised later, from the dispatcher: by then the grid may
        // have moved on to another object, and the late event would write this box's
        // stale text over whatever the property holds now (seen as an info marker's
        // text being wiped after it was set while another marker was selected).
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || box.IsRefreshing) return;
            SetAndRaise(context, box, box.Text ?? "", context.GetValue());
        };

        return box;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not CellTextBox box) return false;
        if (!Handles(context)) return false;

        ValidateProperty(box, context.Property, context.Target);

        var current = context.Property.GetValue(context.Target) as string ?? "";
        if (box.Text != current)
        {
            box.IsRefreshing = true;
            try { box.Text = current; }
            finally { box.IsRefreshing = false; }
        }
        return true;
    }
}
