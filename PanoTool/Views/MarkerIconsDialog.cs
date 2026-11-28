using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Zenkei.Controls;
using Zenkei.ViewModels;

namespace Zenkei.Views;

/// <summary>
/// Project ▸ Marker Icons: the custom icons imported into the project, with import,
/// rename and remove.  Each action takes effect immediately and is one undo step in
/// the main window, so the dialog only has a Close button.
/// </summary>
public sealed class MarkerIconsDialog : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly ListBox   _list;
    private readonly TextBlock _empty;
    private readonly Button    _rename;
    private readonly Button    _remove;

    public MarkerIconsDialog(MainWindowViewModel vm)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));

        Title                 = "Marker Icons";
        Width                 = 460;
        Height                = 400;
        MinWidth              = 340;
        MinHeight             = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar         = false;

        _list = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<CustomIconInfo>((icon, _) =>
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                if (icon == null) return row;
                row.Children.Add(new MarkerIconView
                {
                    IconName = icon.Name, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = icon.Name },
                        new TextBlock { Text = icon.UsageText, FontSize = 11, Opacity = 0.6 },
                    },
                });
                return row;
            }),
        };
        _list.SelectionChanged += (_, _) => RefreshButtons();

        _empty = new TextBlock
        {
            Text                = "This project has no custom icons yet.\nAdd one from an icon set, or import an image of your own.",
            TextAlignment       = TextAlignment.Center,
            TextWrapping        = TextWrapping.Wrap,
            Opacity             = 0.6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment   = VerticalAlignment.Center,
            Margin              = new Thickness(24),
        };

        var import = new Button { Content = "Import…", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Stretch };
        import.Click += async (_, _) =>
        {
            var name = await _vm.ImportCustomIconAsync();
            Reload(select: name);
        };

        var fromSet = new Button { Content = "From Icon Set…", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(fromSet, "Add any icon from the Fluent, Material, Tabler or Iconoir sets");
        fromSet.Click += async (_, _) =>
        {
            var name = await _vm.AddIconFromSetAsync();
            Reload(select: name);
        };

        _rename = new Button { Content = "Rename…", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Stretch };
        _rename.Click += async (_, _) => await RenameSelectedAsync();

        _remove = new Button { Content = "Remove", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Stretch };
        _remove.Click += (_, _) =>
        {
            if (_list.SelectedItem is not CustomIconInfo icon) return;
            _vm.RemoveCustomIcon(icon.Name);
            Reload();
        };

        var close = new Button
        {
            Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 90,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        close.Click += (_, _) => Close();

        var buttons = new DockPanel { Margin = new Thickness(10, 0, 0, 0), LastChildFill = false };
        DockPanel.SetDock(close, Avalonia.Controls.Dock.Bottom);
        buttons.Children.Add(close);
        var actions = new StackPanel { Spacing = 6, Children = { fromSet, import, _rename, _remove } };
        DockPanel.SetDock(actions, Avalonia.Controls.Dock.Top);
        buttons.Children.Add(actions);

        var note = new TextBlock
        {
            Text         = "Removing an icon puts the markers that use it back on their default icon. Rename and Remove can be undone from the main window.",
            FontSize     = 11,
            Opacity      = 0.6,
            TextWrapping = TextWrapping.Wrap,
            Margin       = new Thickness(0, 8, 0, 0),
        };

        var body = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(note, Avalonia.Controls.Dock.Bottom);
        body.Children.Add(note);
        DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Right);
        body.Children.Add(buttons);
        body.Children.Add(new Grid { Children = { _list, _empty } });
        Content = body;

        Reload();
    }

    public Task ShowAsync(Window owner) => ShowDialog(owner);

    private async Task RenameSelectedAsync()
    {
        if (_list.SelectedItem is not CustomIconInfo icon) return;

        var entered = await new InputDialog("Rename Icon", "New icon name:", icon.Name).ShowAsync(this);
        if (entered == null) return;

        var error = _vm.TryRenameCustomIcon(icon.Name, entered, out var newName);
        if (error != null)
        {
            await _vm.ShowErrorAsync("Rename failed", error);
            return;
        }
        Reload(select: newName);
    }

    /// <summary>Re-reads the icon list from the project, optionally selecting one by name.</summary>
    private void Reload(string? select = null)
    {
        var icons = _vm.CustomIcons;
        _list.ItemsSource  = icons;
        _list.SelectedItem = select != null ? icons.FirstOrDefault(i => i.Name == select) : null;
        _list.IsVisible    = icons.Count > 0;
        _empty.IsVisible   = icons.Count == 0;
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        var hasSelection = _list.SelectedItem is CustomIconInfo;
        _rename.IsEnabled = hasSelection;
        _remove.IsEnabled = hasSelection;
    }
}
