using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Zenkei.ViewModels;

namespace Zenkei.Views;

/// <summary>
/// Modal dialog that collects initial tour metadata and a starting set of scene
/// images when creating a new project.  Returns <see cref="NewProjectOptions"/>
/// on OK (Create requires at least one scene), or null on cancel.
/// </summary>
public sealed class NewProjectDialog : Window
{
    private readonly TextBox       _title;
    private readonly TextBox       _author;
    private readonly NumericUpDown _hfov;
    private readonly StackPanel    _sceneList;
    private readonly TextBlock     _hint;
    private readonly Button        _createBtn;

    // Parallel to the visual rows: each entry tracks the editable ID box and
    // the resolved local file path for that scene.
    private readonly List<(TextBox IdBox, string FilePath)> _rows = [];
    private NewProjectOptions? _result;

    public NewProjectDialog()
    {
        Title                 = "New Project";
        Width                 = 500;
        CanResize             = false;
        SizeToContent         = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _title  = new TextBox { PlaceholderText = "e.g. Museum Walkthrough", Margin = new Thickness(0, 0, 0, 10) };
        _author = new TextBox { PlaceholderText = "e.g. Jane Smith",         Margin = new Thickness(0, 0, 0, 10) };
        _hfov   = new NumericUpDown
        {
            Value        = 120, Minimum = 10, Maximum = 360, Increment = 10,
            FormatString = "0", Margin  = new Thickness(0, 0, 0, 14),
        };

        _sceneList = new StackPanel { Spacing = 4 };

        _hint = new TextBlock
        {
            Text     = "Add at least one panorama image to create the project.",
            FontSize = 11,
            Opacity  = 0.55,
            Margin   = new Thickness(0, 4, 0, 0),
        };

        var addBtn = new Button { Content = "+ Add Images…", Margin = new Thickness(0, 8, 0, 0) };
        addBtn.Click += OnAddImagesAsync;

        _createBtn = new Button
        {
            Content  = "Create", IsDefault = true,
            MinWidth = 80,       IsEnabled = false,
            Margin   = new Thickness(0, 0, 8, 0),
        };
        _createBtn.Click += OnCreateClick;

        var cancelBtn = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancelBtn.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin  = new Thickness(20, 18, 20, 16),
            Spacing = 0,
            Children =
            {
                FieldLabel("Title"),  _title,
                FieldLabel("Author"), _author,
                FieldLabel("Default field of view (°)"), _hfov,
                new TextBlock
                {
                    Text       = "Scenes",
                    FontSize   = 12,
                    FontWeight = Avalonia.Media.FontWeight.SemiBold,
                    Margin     = new Thickness(0, 0, 0, 6),
                },
                // Scrollable list of scene rows; capped so the dialog stays usable
                // even with many scenes added.
                new ScrollViewer { MaxHeight = 200, Content = _sceneList },
                _hint,
                addBtn,
                new StackPanel
                {
                    Orientation         = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin              = new Thickness(0, 16, 0, 0),
                    Spacing             = 8,
                    Children            = { _createBtn, cancelBtn },
                },
            },
        };
    }

    private static TextBlock FieldLabel(string text) => new()
    {
        Text   = text, FontSize = 11, Opacity = 0.7,
        Margin = new Thickness(0, 0, 0, 3),
    };

    private async void OnAddImagesAsync(object? sender, RoutedEventArgs e)
    {
        var opts = new FilePickerOpenOptions
        {
            Title         = "Select panorama image(s)",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Images")
                {
                    Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp"],
                },
            ],
        };

        var files = await StorageProvider.OpenFilePickerAsync(opts);
        foreach (var file in files)
        {
            var path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) continue;

            var raw = Path.GetFileNameWithoutExtension(path);
            var id  = new string(raw.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
            if (string.IsNullOrEmpty(id)) id = "Scene";

            // Deduplicate against IDs already listed in the dialog.
            id = SceneListViewModel.UniqueId(id, _rows.Select(r => r.IdBox.Text ?? "").ToList());
            AddRow(id, path);
        }
    }

    private void AddRow(string id, string filePath)
    {
        var idBox = new TextBox
        {
            Text              = id,
            Width             = 130,
            Margin            = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var fileLabel = new TextBlock
        {
            Text              = Path.GetFileName(filePath),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming      = Avalonia.Media.TextTrimming.CharacterEllipsis,
        };

        var removeBtn = new Button
        {
            Content           = "✕",
            Padding           = new Thickness(6, 2),
            Margin            = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        // DockPanel: ID box docked left, remove button docked right, filename fills centre.
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        DockPanel.SetDock(idBox,     Avalonia.Controls.Dock.Left);
        DockPanel.SetDock(removeBtn, Avalonia.Controls.Dock.Right);
        row.Children.Add(idBox);
        row.Children.Add(removeBtn);
        row.Children.Add(fileLabel);

        var entry = (idBox, filePath);
        _rows.Add(entry);
        _sceneList.Children.Add(row);

        removeBtn.Click += (_, _) =>
        {
            _rows.Remove(entry);
            _sceneList.Children.Remove(row);
            UpdateState();
        };

        UpdateState();
    }

    private void UpdateState()
    {
        _createBtn.IsEnabled = _rows.Count > 0;
        _hint.IsVisible      = _rows.Count == 0;
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        // Sanitize IDs and deduplicate in case the user typed duplicates manually.
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scenes  = new List<SceneImageSpec>(_rows.Count);
        foreach (var (idBox, filePath) in _rows)
        {
            var id = SanitizeId(idBox.Text?.Trim());
            id = SceneListViewModel.UniqueId(id, usedIds);
            usedIds.Add(id);
            scenes.Add(new SceneImageSpec(id, filePath));
        }

        _result = new NewProjectOptions(
            _title.Text?.Trim()  ?? "",
            _author.Text?.Trim() ?? "",
            (double)(_hfov.Value ?? 120),
            scenes);
        Close();
    }

    private static string SanitizeId(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "Scene";
        var id = new string(raw.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return string.IsNullOrEmpty(id) ? "Scene" : id;
    }

    public async Task<NewProjectOptions?> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        return _result;
    }
}
