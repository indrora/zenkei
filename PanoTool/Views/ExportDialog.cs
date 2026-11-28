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
public sealed class ExportDialog : DialogWindow
{
    /// <summary>
    /// Image-size choices: label (looked up when the list is built) and the width
    /// limit it stands for (null = untouched).
    /// </summary>
    private static readonly (RentADeveloper.ResXLocalization.ResourceKey Label, int? MaxWidth)[] SizeChoices =
    [
        (S.OriginalSizeNoReEncoding, null),
        (S.UpTo8192PxWide,             8192),
        (S.UpTo4096PxWide,             4096),
        (S.UpTo2048PxWide,             2048),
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

        Title                 = T(S.ExportToHTML);
        Width                 = 460;
        CanResize             = false;
        SizeToContent         = SizeToContent.Height;

        _folder = new TextBox
        {
            Text      = initial.OutputDirectory ?? "",
            PlaceholderText = T(S.ChooseAFolderForTheExportedTour),
        };
        _folder.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) RefreshFolderState();
        };

        var browse = new Button { Content = T(S.Browse), Margin = new Thickness(8, 0, 0, 0) };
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
            ItemsSource         = SizeChoices.Select(c => T(c.Label)).ToList(),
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
            Content   = T(S.LoadTheFirstSceneAutomatically),
            IsChecked = options.AutoLoad,
        };
        ToolTip.SetTip(_autoLoad, T(S.OtherwiseVisitorsSeeAClickToLoad));

        _sceneList = new CheckBox
        {
            Content   = T(S.IncludeASceneList),
            IsChecked = options.SceneList,
        };
        ToolTip.SetTip(_sceneList, T(S.APanelWithAThumbnailOfEvery));

        _tiles = new CheckBox
        {
            Content   = T(S.SplitPanoramasIntoTiles),
            IsChecked = options.Tiles,
        };
        ToolTip.SetTip(_tiles, T(S.VisitorsDownloadOnlyThePartTheyLook));
        _tiles.IsCheckedChanged += (_, _) => RefreshQualityState();

        _scenePreviews = new CheckBox
        {
            Content   = T(S.PreviewTheDestinationWhenHoveringAScene),
            IsChecked = options.ScenePreviews,
        };

        _openFolder = new CheckBox
        {
            Content   = T(S.OpenTheFolderWhenFinished),
            IsChecked = initial.OpenFolderWhenDone,
        };

        _export = new Button { Content = T(S.Export), IsDefault = true, MinWidth = 90 };
        _export.Click += (_, _) => Confirm();

        var cancel = new Button { Content = T(S.Cancel), IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin  = new Thickness(16, 14, 16, 12),
            Spacing = 4,
            Children =
            {
                Label(T(S.ExportTo)),
                folderRow,
                _folderNote,

                Label(T(S.PanoramaImages), top: 12),
                _size,
                _tiles,
                Label(T(S.JPEGQualityForResizedOrTiledImages), top: 8),
                _quality,

                Label(T(S.InTheExportedPage), top: 12),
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
                            Text              = T(S.SceneCount, sceneCount),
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
        await ShowModalAsync(owner);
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
        var options = new FolderPickerOpenOptions { Title = T(S.ChooseExportFolder), AllowMultiple = false };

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
            ? T(S.TheTourIsWrittenAsIndexHtml)
            : hasFiles
                ? T(S.ThisFolderIsNotEmptyFilesFrom)
                : T(S.TheFolderWillBeCreatedIfIt);
    }

    // Quality only matters when something is re-encoded: resized images, or tiles.
    private void RefreshQualityState() =>
        _quality.IsEnabled = _tiles.IsChecked == true
            || SizeChoices[Math.Clamp(_size.SelectedIndex, 0, SizeChoices.Length - 1)].MaxWidth != null;
}
