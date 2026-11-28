using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using Zenkei.Models.Markers;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Marks the property holding an attachment's archive key.
/// ZenkeiPropertyGrid renders it as file info plus a "Choose File…" button.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AttachmentFileAttribute : Attribute { }

/// <summary>
/// Renders <see cref="AttachmentMarker.File"/>: the attached file's name and size, and
/// a button that lets the user pick (or replace) the file.  Both the description and
/// the picking are supplied by the host, which knows the project archive.
/// Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/>.
/// </summary>
public class AttachmentFileCellFactory : AbstractCellEditFactory
{
    private readonly Func<AttachmentMarker, string?> _describe;
    private readonly Func<AttachmentMarker, Task?>   _pick;

    /// <param name="describe">One-line description of the marker's file, e.g. "brochure.pdf · 1.2 MB".</param>
    /// <param name="pick">Lets the user choose a file and attaches it to the marker.</param>
    public AttachmentFileCellFactory(Func<AttachmentMarker, string?> describe, Func<AttachmentMarker, Task?> pick)
    {
        _describe = describe ?? throw new ArgumentNullException(nameof(describe));
        _pick     = pick     ?? throw new ArgumentNullException(nameof(pick));
    }

    public override int ImportPriority => 3000;

    private static bool Handles(PropertyCellContext context) =>
        context.Property.PropertyType == typeof(string)
        && context.Property.Attributes.OfType<AttachmentFileAttribute>().Any();

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (!Handles(context)) return null;

        var info = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize          = 11,
            TextWrapping      = TextWrapping.Wrap,
            Opacity           = 0.85,
        };

        var choose = new Button
        {
            Content           = T(S.ChooseFile),
            Padding           = new Avalonia.Thickness(8, 2),
            Margin            = new Avalonia.Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        choose.Click += (_, _) =>
        {
            if (context.Target is AttachmentMarker marker)
                _ = _pick(marker);
        };

        var panel = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(choose, Avalonia.Controls.Dock.Right);
        panel.Children.Add(choose);
        panel.Children.Add(info);

        Refresh(info, context);
        return panel;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not DockPanel panel) return false;
        if (!Handles(context)) return false;

        if (panel.Children.OfType<TextBlock>().FirstOrDefault() is { } info)
            Refresh(info, context);
        return true;
    }

    private void Refresh(TextBlock info, PropertyCellContext context)
    {
        string? text = null;
        try
        {
            if (context.Target is AttachmentMarker marker)
                text = _describe(marker);
        }
        catch
        {
            // Never let a description problem stop the grid from rendering.
        }
        info.Text = string.IsNullOrEmpty(text) ? T(S.NoFileAttachedPlaceholder) : text;
    }
}
