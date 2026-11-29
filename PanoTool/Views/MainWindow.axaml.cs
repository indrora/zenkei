using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Zenkei.ViewModels;

namespace Zenkei.Views;

public partial class MainWindow : Window
{
    // True after the user confirmed they want to close, so the second Closing event
    // (fired when we call Close() ourselves) doesn't open another dialog.
    private bool _closeConfirmed;

    // True once the macOS system menu bar has been built from the window's menu.
    private bool _nativeMenuInstalled;

    // View-model whose recent-files list the File > Open Recent menu mirrors.
    private MainWindowViewModel? _recentSource;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        // handledEventsToo: whatever else looks at the press, the bar still gets its say.
        this.FindControl<Menu>("MainMenu")?.AddHandler(
            PointerPressedEvent, OnMenuBarPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// Closes an open menu when the empty part of the menu bar is clicked.  Avalonia
    /// leaves it open there (the bar is excluded from the click-away handling and only
    /// reacts to presses on items), unlike every other place outside the menu.
    /// </summary>
    private void OnMenuBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Menu menu || !menu.IsOpen) return;

        // A press on an item (open, switch or close that menu) is the menu's own business.
        if (e.Source is Visual source && source.FindAncestorOfType<MenuItem>(includeSelf: true) != null)
            return;

        menu.Close();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        HookRecentFiles(DataContext as MainWindowViewModel);
        if (DataContext is not MainWindowViewModel vm) return;

        // On a Mac the menu bar belongs at the top of the screen, not in the window.
        // Done once: the window's menu is the source the native one follows.
        // Posted: the menu items copy their commands from the view-model through
        // bindings, which are not live yet while the DataContext is still being set.
        // Mirrored too early, the native items would have no command and be greyed out.
        if (!_nativeMenuInstalled && this.FindControl<Menu>("MainMenu") is { } menu)
        {
            _nativeMenuInstalled = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => NativeMenuMirror.Install(this, menu, vm), Avalonia.Threading.DispatcherPriority.Loaded);
        }

        vm.CloseWindowDelegate = Close;

        vm.AboutDialogDelegate = async () =>
            await new AboutDialog().ShowAsync(this);

        vm.ExportDialogDelegate = async (suggested, sceneCount) =>
            await new ExportDialog(suggested, sceneCount).ShowAsync(this);

        vm.RevealFolderDelegate = RevealFolder;

        vm.MarkerIconsDialogDelegate = async () =>
            await new MarkerIconsDialog(vm).ShowAsync(this);

        // Every dialog is shown through DialogWindow.ShowModalAsync, which puts it over
        // whichever dialog is already in front (the icon browser over Marker Icons, an
        // error over either).  The system file pickers get the same treatment below.
        vm.IconSetPickerDelegate = async () =>
            await new IconSetBrowserDialog(vm.Document.Default.MarkerTheme).ShowAsync(this);

        vm.FilePickerDelegate = async (title, filters) =>
        {
            var opts = new FilePickerOpenOptions
            {
                Title         = title,
                AllowMultiple = true,
                FileTypeFilter = FiltersFrom(filters)
            };
            var files = await DialogWindow.FrontOf(this).StorageProvider.OpenFilePickerAsync(opts);
            return files.Select(f => f.TryGetLocalPath() ?? "").Where(p => !string.IsNullOrEmpty(p));
        };

        vm.OpenFilePickerDelegate = async (title, _) =>
        {
            var opts = new FilePickerOpenOptions
            {
                Title         = title,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType(T(S.AllTourFiles))            { Patterns = ["*.zkp", "*.yml", "*.yaml"] },
                    new FilePickerFileType(T(S.ZenkeiProjectZkp))     { Patterns = ["*.zkp"] },
                    new FilePickerFileType(T(S.YAMLTourFileLegacy))   { Patterns = ["*.yml", "*.yaml"] }
                ]
            };
            var files = await DialogWindow.FrontOf(this).StorageProvider.OpenFilePickerAsync(opts);
            return files.Select(f => f.TryGetLocalPath() ?? "").FirstOrDefault(p => !string.IsNullOrEmpty(p));
        };

        vm.SaveFilePickerDelegate = async (title, filters) =>
        {
            var isZkp = filters.Any(f => f.Contains("zkp", StringComparison.OrdinalIgnoreCase));
            var opts = new FilePickerSaveOptions
            {
                Title            = title,
                DefaultExtension = isZkp ? "zkp" : "yml",
                FileTypeChoices  = isZkp
                    ? [new FilePickerFileType(T(S.ZenkeiProject))   { Patterns = ["*.zkp"] }]
                    : [new FilePickerFileType(T(S.YAMLTourFile))   { Patterns = ["*.yml", "*.yaml"] }]
            };
            var file = await DialogWindow.FrontOf(this).StorageProvider.SaveFilePickerAsync(opts);
            return file?.TryGetLocalPath();
        };

        vm.ShowErrorDelegate = async (title, message) =>
            await new MessageDialog(title, message).ShowAsync(this);

        vm.InputDialogDelegate = async (title, prompt, defaultValue) =>
            await new InputDialog(title, prompt, defaultValue).ShowAsync(this);

        vm.FolderPickerDelegate = async (title) =>
        {
            var opts = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
            var folders = await DialogWindow.FrontOf(this).StorageProvider.OpenFolderPickerAsync(opts);
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        };

        vm.OpenSettingsDelegate = async () =>
            await new SettingsWindow().ShowModalAsync(this);

        vm.ConfirmDialogDelegate = async (title, message) =>
            await new ConfirmDialog(title, message).ShowAsync(this);

        vm.NewProjectDialogDelegate = async () =>
            await new NewProjectDialog().ShowAsync(this);

        vm.ProjectSettingsDialogDelegate = async (doc, sceneIds) =>
            await new ProjectSettingsDialog(doc, sceneIds).ShowAsync(this);
    }

    /// <summary>Opens <paramref name="folder"/> in the system file manager; failure is only logged.</summary>
    private static void RevealFolder(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            // UseShellExecute on a directory opens it with the platform's file manager.
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName        = Path.GetFullPath(folder),
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Zenkei.Services.AppLog.Warn($"Could not open folder '{folder}': {ex.Message}");
        }
    }

    // ── File > Open Recent ────────────────────────────────────────────────────
    // Built in code: each entry needs its own command parameter, and file names must
    // be shown verbatim rather than parsed for access keys.

    private void HookRecentFiles(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(vm, _recentSource)) return;
        if (_recentSource != null)
            _recentSource.RecentFiles.CollectionChanged -= OnRecentFilesChanged;
        _recentSource = vm;
        if (vm != null)
            vm.RecentFiles.CollectionChanged += OnRecentFilesChanged;
        RebuildRecentFilesMenu();
    }

    private void OnRecentFilesChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        RebuildRecentFilesMenu();

    private void RebuildRecentFilesMenu()
    {
        var menu = this.FindControl<MenuItem>("RecentFilesMenu");
        if (menu == null) return;

        menu.Items.Clear();
        var vm = _recentSource;
        if (vm == null || vm.RecentFiles.Count == 0) return;

        var index = 1;
        foreach (var path in vm.RecentFiles)
        {
            // "_1 name" gives the first nine entries a number key.  An underscore in a
            // file name would otherwise be read as an access-key marker: double it.
            var name   = Path.GetFileName(path).Replace("_", "__");
            var prefix = index <= 9 ? $"_{index} " : "";
            var item = new MenuItem
            {
                Header           = prefix + name,
                Command          = vm.OpenRecentCommand,
                CommandParameter = path,
            };
            ToolTip.SetTip(item, path);
            menu.Items.Add(item);
            index++;
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header  = T(S.ClearRecentFiles),
            Command = vm.ClearRecentFilesCommand,
        });
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_closeConfirmed) { base.OnClosing(e); return; }

        if (DataContext is MainWindowViewModel vm && vm.IsDirty)
        {
            // Cancel the close, ask the user, then re-close if they confirm.
            e.Cancel = true;
            if (await vm.ConfirmDiscardAsync())
            {
                vm.Document.Store?.Dispose();
                _closeConfirmed = true;
                Close();
            }
        }
        else
        {
            (DataContext as MainWindowViewModel)?.Document.Store?.Dispose();
            base.OnClosing(e);
        }
    }

    private static FilePickerFileType[] FiltersFrom(string[] patterns)
    {
        if (patterns.Length == 0) return [];
        return [new FilePickerFileType(T(S.Files)) { Patterns = patterns }];
    }
}
