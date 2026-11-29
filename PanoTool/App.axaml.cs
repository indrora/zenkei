using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Zenkei.Services;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // The property grid asks this for the names, categories and descriptions it
        // shows, so they come from the application's translations.
        Localization.GridLocalization.Install();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Load and apply user preferences before creating any windows.  The language
        // first: text is translated when a window is built, and stays as it was built.
        SettingsService.Load();
        Localization.Loc.Apply(SettingsService.Current.Language);
        SettingsService.Apply();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel();

            var args = desktop.Args ?? [];
            string? projectPath = null;
            string? screenshotPath = null;
            string? exportDir = null;
            var exportTiles = false;

            // Parse args: [projectFile] [--screenshot outPath] [--export outDir [--tiles]]
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--screenshot" && i + 1 < args.Length)
                    screenshotPath = args[++i];
                else if (args[i] == "--export" && i + 1 < args.Length)
                    exportDir = args[++i];
                else if (args[i] == "--tiles")
                    exportTiles = true;
                else if (File.Exists(args[i]))
                    projectPath = args[i];
            }

            if (exportDir != null)
            {
                // Batch mode: no window at all — open, export, exit with a status code
                // (0 = exported, 1 = failed) so scripts and `just export` can rely on it.
                var dir = exportDir;
                var options = new Serialization.ExportOptions { Tiles = exportTiles };
                Dispatcher.UIThread.Post(async () =>
                    desktop.Shutdown(await RunExportAsync(vm, projectPath, dir, options)));

                base.OnFrameworkInitializationCompleted();
                return;
            }

            // Before any window: see NativeMenuMirror.InstallApplicationMenu.
            NativeMenuMirror.InstallApplicationMenu(vm);
            desktop.MainWindow = new MainWindow { DataContext = vm };

            if (projectPath != null)
            {
                Dispatcher.UIThread.Post(() => vm.OpenDocumentFromPath(projectPath));
            }

            if (screenshotPath != null)
            {
                // After layout settles, render the window to a PNG and exit
                var win = desktop.MainWindow!;
                var snapPath = screenshotPath;
                Dispatcher.UIThread.Post(async () =>
                {
                    // Give layout and image decode time to finish
                    await Task.Delay(2000);
                    var px = new PixelSize((int)win.Bounds.Width, (int)win.Bounds.Height);
                    using var rtb = new RenderTargetBitmap(px, new Vector(96, 96));
                    rtb.Render(win);
                    rtb.Save(snapPath, PngBitmapEncoderOptions.Default);
                    desktop.Shutdown();
                }, DispatcherPriority.Background);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Implements <c>zenkei &lt;project&gt; --export &lt;dir&gt; [--tiles]</c>.  Never throws and never shows
    /// a dialog; problems go to stderr and the returned process exit code.
    /// </summary>
    private static async Task<int> RunExportAsync(MainWindowViewModel vm, string? projectPath, string exportDir,
        Serialization.ExportOptions options)
    {
        try
        {
            if (projectPath == null)
            {
                Console.Error.WriteLine("--export needs a project file: zenkei <project.zkp> --export <folder>");
                return 1;
            }

            // No canvas will ever show these images, so skip warming the bitmap cache.
            if (!vm.OpenDocumentFromPath(projectPath, preCache: false))
            {
                Console.Error.WriteLine($"Could not open project: {projectPath}");
                return 1;
            }

            var error = await vm.ExportToAsync(exportDir, options);
            if (error != null)
            {
                Console.Error.WriteLine($"Export failed: {error}");
                return 1;
            }

            Console.WriteLine($"Exported to {Path.GetFullPath(exportDir)}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Export failed: {ex.Message}");
            return 1;
        }
    }
}
