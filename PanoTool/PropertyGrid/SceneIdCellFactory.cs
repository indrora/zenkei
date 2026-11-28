using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Renders any string property decorated with <see cref="SceneIdAttribute"/>
/// as a ComboBox whose items are the scene IDs from the open document, with a
/// thumbnail of the chosen scene underneath so a link's destination can be recognised
/// at a glance.
/// The scene list and thumbnails are fetched lazily from the injected delegates so
/// they are always current.
/// Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/>.
/// </summary>
public class SceneIdCellFactory : AbstractCellEditFactory
{
    private readonly Func<IEnumerable<string>?> _getSceneNames;
    private readonly Func<string, IImage?>      _getThumbnail;

    /// <param name="getSceneNames">IDs of the scenes in the open document.</param>
    /// <param name="getThumbnail">Picture of the scene with the given ID, or null if there is none.</param>
    public SceneIdCellFactory(Func<IEnumerable<string>?> getSceneNames, Func<string, IImage?> getThumbnail)
    {
        _getSceneNames = getSceneNames ?? throw new ArgumentNullException(nameof(getSceneNames));
        _getThumbnail  = getThumbnail  ?? throw new ArgumentNullException(nameof(getThumbnail));
    }

    public override int ImportPriority => 1500;

    private static bool Handles(PropertyCellContext context) =>
        context.Property.PropertyType == typeof(string)
        && context.Property.Attributes.OfType<SceneIdAttribute>().Any();

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (!Handles(context)) return null;

        var combo = new ComboBox
        {
            PlaceholderText = "— select scene —",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        // Refresh the item list every time the drop-down opens so new scenes appear.
        combo.DropDownOpened += (_, _) =>
        {
            var current = combo.SelectedItem;
            combo.ItemsSource  = _getSceneNames()?.ToList() ?? [];
            combo.SelectedItem = current; // replacing the list must not drop the selection
        };

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string selected
                && !string.Equals(selected, context.GetValue() as string, StringComparison.Ordinal))
                SetAndRaise(context, combo, selected, context.GetValue());
        };

        // Panoramas are 2:1; the picture hides itself when there is nothing to show.
        var preview = new Image
        {
            Stretch = Stretch.UniformToFill,
        };
        var frame = new Border
        {
            Height       = 72,
            Margin       = new Avalonia.Thickness(0, 4, 0, 0),
            CornerRadius = new Avalonia.CornerRadius(3),
            ClipToBounds = true,
            IsVisible    = false,
            Child        = preview,
        };

        var panel = new StackPanel();
        panel.Children.Add(combo);
        panel.Children.Add(frame);
        return panel;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not StackPanel panel) return false;
        if (!Handles(context)) return false;
        if (panel.Children.OfType<ComboBox>().FirstOrDefault() is not { } combo) return false;

        ValidateProperty(combo, context.Property, context.Target);

        combo.ItemsSource = _getSceneNames()?.ToList() ?? [];
        var current = context.Property.GetValue(context.Target) as string;
        combo.SelectedItem = current;

        if (panel.Children.OfType<Border>().FirstOrDefault() is { Child: Image preview } frame)
        {
            IImage? picture = null;
            try
            {
                if (!string.IsNullOrEmpty(current)) picture = _getThumbnail(current);
            }
            catch
            {
                // A missing or broken image only costs the preview.
            }
            preview.Source  = picture;
            frame.IsVisible = picture != null;
            ToolTip.SetTip(frame, picture != null ? $"Scene '{current}'" : null);
        }
        return true;
    }
}
