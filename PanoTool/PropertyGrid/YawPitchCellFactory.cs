using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using Avalonia.PropertyGrid.Controls;
using Zenkei.Controls;
using Zenkei.Models;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Renders a <see cref="YawPitch"/> property as a <see cref="YawPitchControl"/>
/// (equirectangular mini-map + paired degree NUDs).
///
/// When the grid can say what visitors are able to see around that point (view limits,
/// and the field of view for a scene's opening view), the map draws it, and keeps it
/// current while the edited object changes.
/// Registered by <see cref="ZenkeiPropertyGrid"/>.
/// </summary>
public class YawPitchCellFactory : AbstractCellEditFactory
{
    public override int ImportPriority => 2000;

    // (edited object, property name) → what to draw on that property's map, or null.
    private readonly Func<object, string, ViewFrame?>? _frames;

    // (edited object, property name) → what is wrong with that position, or null.
    private readonly Func<object, string, string?>? _problems;

    public YawPitchCellFactory(Func<object, string, ViewFrame?>? frames = null,
        Func<object, string, string?>? problems = null)
    {
        _frames   = frames;
        _problems = problems;
    }

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (context.Property.PropertyType != typeof(YawPitch)) return null;

        var ctrl = new YawPitchControl();
        ctrl.LayoutUpdated += (_, _) =>
        {
            // Ensure the control is sized to fill the cell.        
            ctrl.SetValue(Grid.ColumnProperty, 0);
            ctrl.SetValue(Grid.ColumnSpanProperty, 2);
        };

        // PositionChanged fires only on user input, never during SetYawPitch.
        ctrl.PositionChanged += (_, yp) =>
            SetAndRaise(context, ctrl, yp, context.GetValue());

        // Follow the edited object while the cell is on screen, so the frame redraws as
        // the field of view or a limit is typed.  Subscribed only while attached: the
        // object outlives this cell, and must not keep a discarded one alive.
        PropertyChangedEventHandler onTargetChanged = (_, e) =>
        {
            if (ViewFrame.DependsOn(e.PropertyName)) UpdateFrame(ctrl, context);
            UpdateProblem(ctrl, context); // the position itself, or a limit, may have moved
        };
        ctrl.AttachedToVisualTree += (_, _) =>
        {
            if (context.Target is INotifyPropertyChanged target)
            {
                target.PropertyChanged -= onTargetChanged;
                target.PropertyChanged += onTargetChanged;
            }
            UpdateFrame(ctrl, context);
        };
        ctrl.DetachedFromVisualTree += (_, _) =>
        {
            if (context.Target is INotifyPropertyChanged target)
                target.PropertyChanged -= onTargetChanged;
        };

        return ctrl;

    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not YawPitchControl ctrl) return false;

        if (context.Property.PropertyType != typeof(YawPitch)) return false;

        ValidateProperty(ctrl, context.Property, context.Target);

        var yp = (YawPitch)context.Property.GetValue(context.Target)!;
        ctrl.SetYawPitch(yp.Yaw, yp.Pitch);
        UpdateFrame(ctrl, context);
        return true;
    }

    private void UpdateFrame(YawPitchControl ctrl, PropertyCellContext context)
    {
        ViewFrame? frame = null;
        try { frame = context.Target == null ? null : _frames?.Invoke(context.Target, context.Property.Name); }
        catch { /* a provider problem must not break the cell */ }
        ctrl.Frame = frame;
        UpdateProblem(ctrl, context);
    }

    private void UpdateProblem(YawPitchControl ctrl, PropertyCellContext context)
    {
        string? problem = null;
        try { problem = context.Target == null ? null : _problems?.Invoke(context.Target, context.Property.Name); }
        catch { /* a provider problem must not break the cell */ }
        ctrl.Problem = problem;
    }
}
