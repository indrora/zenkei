using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Zenkei.Serialization;

namespace Zenkei.Views;

/// <summary>
/// Project ▸ Export to HTML: where the tour goes and how it is built — image size,
/// whether it loads by itself, whether visitors get a scene list.
/// Returns an <see cref="ExportRequest"/>, or null if cancelled.
/// </summary>
public sealed class ExportDialog : Window
{
    /// <summary>Image-size choices: label and the width limit it stands for (null = untouched).</summary>
    private static readonly (string Label, int? MaxWidth)[] SizeChoices =
    [
        ("Original size (no re-encoding)", null),
        ("Up to 8192 px wide",             8192),
        ("Up to 4096 px wide",             4096),
        ("Up to 2048 px wide",             2048),
    ];

    private readonly TextBox       _folder;
    private readonly TextBlock     _folderNote;
    private readonly ComboBox      _size;
    private readonly NumericUpDown _quality;
    private readonly CheckBox      _autoLoad;
    private readonly CheckBox      _sceneList;
    private readonly CheckBox      _tiles;
    private readonly CheckBox      _scenePreviews;
    private readonly CheckBox      _openFolder;
    private readonly Button        _export;

    /// <summary>The confirmed choices; null until Export is clicked (and after Cancel).</summary>
    public ExportRequest? Result { get; private set; }

    /// <param name="initial">Values to start from (last used options, suggested folder).</param>
    /// <param name="sceneCount">Number of scenes in the tour, for the summary line.</param>
    public ExportDialog(ExportRequest initial, int sceneCount)
    {
        ArgumentNullException.ThrowIfNull(initial);
        var options = initial.Options.Normalized();

        Title                 = "Export to HTML";
        Width                 = 460;
        CanResize             = false;
        SizeToContent         = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _folder = new TextBox
        {
            Text      = initial.OutputDirectory ?? "",
            PlaceholderText = "Choose a folder for the exported tour",
        };
        _folder.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) RefreshFolderState();
        };

        var browse = new Button { Content = "Browse…", Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += async (_, _) => await BrowseAsync();

        var folderRow = new DockPanel();
        DockPanel.SetDock(browse, Avalonia.Controls.Dock.Right);
        folderRow.Children.Add(browse);
        folderRow.Children.Add(_folder);

        _folderNote = new TextBlock
        {
            FontSize     = 11,
            Opacity      = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin       = new Thickness(0, 4, 0, 0),
        };

        _size = new ComboBox
        {
            ItemsSource         = SizeChoices.Select(c => c.Label).ToList(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        // An unlisted limit from settings maps to the closest choice that is not larger.
        var sizeIndex = Array.FindIndex(SizeChoices, c => c.MaxWidth == options.MaxImageWidth);
        if (sizeIndex < 0)
            sizeIndex = Array.FindLastIndex(SizeChoices, c => c.MaxWidth >= options.MaxImageWidth);
        _size.SelectedIndex = Math.Max(0, sizeIndex);
        _size.SelectionChanged += (_, _) => RefreshQualityState();

        _quality = new NumericUpDown
        {
            Value        = options.JpegQuality,
            Minimum      = 1,
            Maximum      = 100,
            Increment    = 5,
            FormatString = "0",
            Width        = 130,
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        _autoLoad = new CheckBox
        {
            Content   = "Load the first scene automatically",
            IsChecked = options.AutoLoad,
        };
        ToolTip.SetTip(_autoLoad, "Otherwise visitors see a \"Click to Load Panorama\" button first.");

        _sceneList = new CheckBox
        {
            Content   = "Include a scene list",
            IsChecked = options.SceneList,
        };
        ToolTip.SetTip(_sceneList, "A panel with a thumbnail of every scene, so visitors can jump straight to one.");

        _tiles = new CheckBox
        {
            Content   = "Split panoramas into tiles",
            IsChecked = options.Tiles,
        };
        ToolTip.SetTip(_tiles,
            "Visitors download only the part they look at, at the detail they need. " +
            "Much faster for large panoramas; the export takes longer and writes many small files.");
        _tiles.IsCheckedChanged += (_, _) => RefreshQualityState();

        _scenePreviews = new CheckBox
        {
            Content   = "Preview the destination when hovering a scene link",
            IsChecked = options.ScenePreviews,
        };

        _openFolder = new CheckBox
        {
            Content   = "Open the folder when finished",
            IsChecked = initial.OpenFolderWhenDone,
        };

        _export = new Button { Content = "Export", IsDefault = true, MinWidth = 90 };
        _export.Click += (_, _) => Confirm();

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin  = new Thickness(16, 14, 16, 12),
            Spacing = 4,
            Children =
            {
                Label("Export to"),
                folderRow,
                _folderNote,

                Label("Panorama images", top: 12),
                _size,
                _tiles,
                Label("JPEG quality for resized or tiled images", top: 8),
                _quality,

                Label("In the exported page", top: 12),
                _autoLoad,
                _sceneList,
                _scenePreviews,

                new Separator { Margin = new Thickness(0, 10, 0, 6) },
                _openFolder,

                new DockPanel
                {
                    Margin = new Thickness(0, 10, 0, 0),
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing     = 8,
                            [DockPanel.DockProperty] = Avalonia.Controls.Dock.Right,
                            Children    = { _export, cancel },
                        },
                        new TextBlock
                        {
                            Text              = sceneCount == 1 ? "1 scene" : $"{sceneCount} scenes",
                            Opacity           = 0.6,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                    },
                },
            },
        };

        RefreshFolderState();
        RefreshQualityState();
    }

    /// <summary>Shows the dialog and returns the confirmed request, or null on cancel.</summary>
    public async Task<ExportRequest?> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        return Result;
    }

    private static TextBlock Label(string text, double top = 0) => new()
    {
        Text     = text,
        FontSize = 11,
        Opacity  = 0.7,
        Margin   = new Thickness(0, top, 0, 2),
    };

    private void Confirm()
    {
        var folder = (_folder.Text ?? "").Trim();
        if (folder.Length == 0) return; // the button is disabled then; belt and braces

        var choice = SizeChoices[Math.Clamp(_size.SelectedIndex, 0, SizeChoices.Length - 1)];
        Result = new ExportRequest(
            folder,
            new ExportOptions
            {
                MaxImageWidth = choice.MaxWidth,
                JpegQuality   = (int)(_quality.Value ?? 90),
                AutoLoad      = _autoLoad.IsChecked == true,
                SceneList     = _sceneList.IsChecked == true,
                Tiles         = _tiles.IsChecked == true,
                ScenePreviews = _scenePreviews.IsChecked == true,
            }.Normalized(),
            _openFolder.IsChecked == true);
        Close();
    }

    private async Task BrowseAsync()
    {
        var options = new FolderPickerOpenOptions { Title = "Choose export folder", AllowMultiple = false };

        // Start where the box already points, when that exists.
        var current = (_folder.Text ?? "").Trim();
        try
        {
            if (current.Length > 0 && Directory.Exists(current))
                options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(current);
        }
        catch { /* a bad path just means "no suggestion" */ }

        var folders = await StorageProvider.OpenFolderPickerAsync(options);
        var picked  = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (!string.IsNullOrEmpty(picked))
            _folder.Text = picked;
    }

    // Export needs a folder; and say up front when files are about to be replaced.
    private void RefreshFolderState()
    {
        var folder = (_folder.Text ?? "").Trim();
        _export.IsEnabled = folder.Length > 0;

        bool hasFiles;
        try { hasFiles = folder.Length > 0 && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any(); }
        catch { hasFiles = false; } // unreadable folder: the export itself will report it

        _folderNote.Text = folder.Length == 0
            ? "The tour is written as index.html plus images; upload the whole folder to a web host."
            : hasFiles
                ? "This folder is not empty. Files from an earlier export will be replaced."
                : "The folder will be created if it does not exist.";
    }

    // Quality only matters when something is re-encoded: resized images, or tiles.
    private void RefreshQualityState() =>
        _quality.IsEnabled = _tiles.IsChecked == true
            || SizeChoices[Math.Clamp(_size.SelectedIndex, 0, SizeChoices.Length - 1)].MaxWidth != null;
}
