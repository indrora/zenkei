using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Zenkei.ViewModels;

namespace Zenkei.Views;

public partial class MainWindow : Window
{
    // True after the user confirmed they want to close, so the second Closing event
    // (fired when we call Close() ourselves) doesn't open another dialog.
    private bool _closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        vm.FilePickerDelegate = async (title, filters) =>
        {
            var opts = new FilePickerOpenOptions
            {
                Title         = title,
                AllowMultiple = true,
                FileTypeFilter = FiltersFrom(filters)
            };
            var files = await StorageProvider.OpenFilePickerAsync(opts);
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
                    new FilePickerFileType("All Tour Files")            { Patterns = ["*.zkp", "*.yml", "*.yaml"] },
                    new FilePickerFileType("Zenkei Project (.zkp)")     { Patterns = ["*.zkp"] },
                    new FilePickerFileType("YAML Tour File (legacy)")   { Patterns = ["*.yml", "*.yaml"] }
                ]
            };
            var files = await StorageProvider.OpenFilePickerAsync(opts);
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
                    ? [new FilePickerFileType("Zenkei Project")   { Patterns = ["*.zkp"] }]
                    : [new FilePickerFileType("YAML Tour File")   { Patterns = ["*.yml", "*.yaml"] }]
            };
            var file = await StorageProvider.SaveFilePickerAsync(opts);
            return file?.TryGetLocalPath();
        };

        vm.ShowErrorDelegate = async (title, message) =>
        {
            var dlg = new Window
            {
                Title   = title,
                Width   = 400,
                Height  = 150,
                Content = new TextBlock
                {
                    Text         = message,
                    Margin       = new Avalonia.Thickness(16),
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                }
            };
            await dlg.ShowDialog(this);
        };

        vm.InputDialogDelegate = async (title, prompt, defaultValue) =>
            await new InputDialog(title, prompt, defaultValue).ShowAsync(this);

        vm.FolderPickerDelegate = async (title) =>
        {
            var opts = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
            var folders = await StorageProvider.OpenFolderPickerAsync(opts);
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        };

        vm.OpenSettingsDelegate = async () =>
            await new SettingsWindow().ShowDialog(this);

        vm.ConfirmDialogDelegate = async (title, message) =>
            await new ConfirmDialog(title, message).ShowAsync(this);

        vm.NewProjectDialogDelegate = async () =>
            await new NewProjectDialog().ShowAsync(this);

        vm.ProjectSettingsDialogDelegate = async (doc, sceneIds) =>
            await new ProjectSettingsDialog(doc, sceneIds).ShowAsync(this);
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
        return [new FilePickerFileType("Files") { Patterns = patterns }];
    }
}
