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
/// drop-down of marker icons, each shown as the badge it will produce, plus two
/// buttons for adding to that list: one opens the browser for the bundled icon sets,
/// "Import…" brings an image of the user's own into the project.
///
/// The list is: "Default" (stores null, so the marker follows its type's icon), the
/// project's custom icons, then the built-in library.
/// Registered by <see cref="ZenkeiPropertyGrid"/>.
/// </summary>
public class MarkerIconCellFactory : AbstractCellEditFactory
{
    /// <summary>One row of the picker.  <see cref="Name"/> is the value stored on the marker.</summary>
    private sealed record Choice(string? Name, string Label, string MarkerType);

    private readonly Func<IEnumerable<string>?> _customIconNames;
    private readonly Func<MarkerBase, Task?>    _importIcon;
    private readonly Func<MarkerBase, Task?>?   _pickFromSet;

    /// <param name="customIconNames">Names of the custom icons in the open project.</param>
    /// <param name="importIcon">Lets the user pick an image, adds it to the project and assigns it to the marker.</param>
    /// <param name="pickFromSet">Lets the user pick an icon from the bundled icon sets for the marker; null hides the button.</param>
    public MarkerIconCellFactory(Func<IEnumerable<string>?> customIconNames, Func<MarkerBase, Task?> importIcon,
        Func<MarkerBase, Task?>? pickFromSet = null)
    {
        _customIconNames = customIconNames ?? throw new ArgumentNullException(nameof(customIconNames));
        _importIcon      = importIcon      ?? throw new ArgumentNullException(nameof(importIcon));
        _pickFromSet     = pickFromSet;
    }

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

        var import = new Button
        {
            Content           = "Import…",
            Padding           = new Avalonia.Thickness(8, 2),
            Margin            = new Avalonia.Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(import, "Use an image of your own as this marker's icon");
        import.Click += (_, _) =>
        {
            if (context.Target is MarkerBase marker)
                _ = _importIcon(marker);
        };

        var panel = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(import, Avalonia.Controls.Dock.Right);
        panel.Children.Add(import);

        if (_pickFromSet != null)
        {
            // Icon only: the cell is narrow, and "Import…" already takes the words.
            var browse = new Button
            {
                Content = new FluentIcons.Avalonia.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Apps, FontSize = 16 },
                Padding           = new Avalonia.Thickness(6, 2),
                Margin            = new Avalonia.Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Name              = "BrowseIconSets",
            };
            ToolTip.SetTip(browse, "Use any icon from the Fluent, Material, Tabler or Iconoir sets");
            browse.Click += (_, _) =>
            {
                if (context.Target is MarkerBase marker)
                    _ = _pickFromSet(marker);
            };
            DockPanel.SetDock(browse, Avalonia.Controls.Dock.Right);
            panel.Children.Add(browse);
        }

        panel.Children.Add(combo);
        return panel;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not DockPanel panel) return false;
        if (!Handles(context)) return false;
        if (panel.Children.OfType<ComboBox>().FirstOrDefault() is not { } combo) return false;

        ValidateProperty(combo, context.Property, context.Target);

        var markerType = (context.Target as MarkerBase)?.Type ?? "info";
        var current    = context.Property.GetValue(context.Target) as string;

        var custom = (_customIconNames() ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();

        var choices = new List<Choice>(MarkerIconLibrary.All.Count + custom.Count + 2)
        {
            new(null, $"Default ({MarkerIconLibrary.DefaultFor(markerType).DisplayName})", markerType),
        };
        choices.AddRange(custom.Select(name => new Choice(name, $"{name} (custom)", markerType)));
        choices.AddRange(MarkerIconLibrary.All.Select(i => new Choice(i.Name, i.DisplayName, markerType)));

        // A name nothing knows (a typo in hand-edited YAML, or an icon that was removed):
        // list it so opening the grid never silently discards it.
        if (!string.IsNullOrWhiteSpace(current) && !choices.Any(c => SameName(c.Name, current)))
            choices.Add(new Choice(current, $"{current} (missing)", markerType));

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
