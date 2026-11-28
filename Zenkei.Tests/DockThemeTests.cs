using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Services;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// The colour preset of the docked panels (Preferences ▸ Dock panels), which follows
/// the application's light / dark theme.
/// </summary>
public class DockThemeTests : IDisposable
{
    // The test application is shared: put back whatever these tests change.
    private readonly DockThemeSetting _setting = SettingsService.Current.DockTheme;
    private readonly ThemeVariant?    _variant = Application.Current?.RequestedThemeVariant;

    public void Dispose()
    {
        SettingsService.Current.DockTheme = DockThemeSetting.Default;
        SettingsService.ApplyDockTheme(); // takes any preset out again
        if (Application.Current is { } app) app.RequestedThemeVariant = _variant;
        SettingsService.Current.DockTheme = _setting;
    }

    private static int MergedPresets() =>
        Application.Current!.Resources.MergedDictionaries.OfType<ResourceInclude>()
            .Count(r => r.Source?.ToString().Contains("/Presets/Ide/") == true);

    [Fact]
    public void EachPreset_HasALightAndADarkVersion_AndDefaultHasNone()
    {
        Assert.Null(SettingsService.DockPresetUri(DockThemeSetting.Default, dark: true));
        Assert.Null(SettingsService.DockPresetUri(DockThemeSetting.Default, dark: false));
        Assert.EndsWith("/Presets/Ide/RiderDark.axaml",   SettingsService.DockPresetUri(DockThemeSetting.Rider, dark: true)!.ToString());
        Assert.EndsWith("/Presets/Ide/RiderLight.axaml",  SettingsService.DockPresetUri(DockThemeSetting.Rider, dark: false)!.ToString());
        Assert.EndsWith("/Presets/Ide/VsCodeDark.axaml",  SettingsService.DockPresetUri(DockThemeSetting.VsCode, dark: true)!.ToString());
        Assert.EndsWith("/Presets/Ide/VsCodeLight.axaml", SettingsService.DockPresetUri(DockThemeSetting.VsCode, dark: false)!.ToString());

        // New installations start on Rider, which is what the dark theme looked like before.
        Assert.Equal(DockThemeSetting.Rider, new AppSettings().DockTheme);
    }

    [AvaloniaFact]
    public void ApplyDockTheme_MergesOnePreset_ThatFollowsLightAndDark()
    {
        var app = Application.Current!;
        app.RequestedThemeVariant = ThemeVariant.Light;
        Dispatcher.UIThread.RunJobs();

        SettingsService.Current.DockTheme = DockThemeSetting.Rider;
        SettingsService.ApplyDockTheme();
        Assert.EndsWith("RiderLight.axaml", SettingsService.AppliedDockPreset!.ToString());
        Assert.Equal(1, MergedPresets());

        // Switching the application theme swaps the preset by itself.
        app.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        Assert.EndsWith("RiderDark.axaml", SettingsService.AppliedDockPreset!.ToString());
        Assert.Equal(1, MergedPresets());

        // Another preset replaces it rather than piling up.
        SettingsService.Current.DockTheme = DockThemeSetting.VsCode;
        SettingsService.ApplyDockTheme();
        Assert.EndsWith("VsCodeDark.axaml", SettingsService.AppliedDockPreset!.ToString());
        Assert.Equal(1, MergedPresets());

        // Default: nothing merged, and a theme switch does not bring one back.
        SettingsService.Current.DockTheme = DockThemeSetting.Default;
        SettingsService.ApplyDockTheme();
        Assert.Null(SettingsService.AppliedDockPreset);
        Assert.Equal(0, MergedPresets());
        app.RequestedThemeVariant = ThemeVariant.Light;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, MergedPresets());
    }

    [AvaloniaTheory]
    [InlineData(DockThemeSetting.Rider)]
    [InlineData(DockThemeSetting.VsCode)]
    [InlineData(DockThemeSetting.Default)]
    public async Task DockPanels_AreLightInTheLightTheme_AndDarkInTheDarkTheme(DockThemeSetting preset)
    {
        // The bug this guards against: a dark preset under the light theme, leaving
        // dark text on dark panels.
        var app = Application.Current!;
        SettingsService.Current.DockTheme = preset;

        foreach (var (variant, expectLight) in new[] { (ThemeVariant.Light, true), (ThemeVariant.Dark, false) })
        {
            app.RequestedThemeVariant = variant;
            SettingsService.ApplyDockTheme();

            var vm = new MainWindowViewModel();
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
            window.Show();
            await vm.SceneList.AddImageCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();

            using var stream = new MemoryStream();
            var frame = window.CaptureRenderedFrame()!;
            frame.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            if (Environment.GetEnvironmentVariable("ZENKEI_TEST_ARTIFACTS") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, $"dock-{preset}-{variant}.png".ToLowerInvariant()), stream.ToArray());
            }
            using var bitmap = SKBitmap.Decode(stream.ToArray());

            // Empty space low in the Explorer panel and in the Output panel.
            var explorer = window.GetVisualDescendants().OfType<SceneListView>().Single();
            var output   = window.GetVisualDescendants().OfType<OutputView>().Single();
            foreach (var (panel, at) in new (Control, Point)[]
            {
                (explorer, new Point(explorer.Bounds.Width / 2, explorer.Bounds.Height - 30)),
                (output,   new Point(output.Bounds.Width / 2, output.Bounds.Height - 20)),
            })
            {
                var p  = panel.TranslatePoint(at, window)!.Value;
                var px = bitmap.GetPixel((int)p.X, (int)p.Y);
                var brightness = (px.Red + px.Green + px.Blue) / 3;
                Assert.True(expectLight ? brightness > 170 : brightness < 90,
                    $"{preset} / {variant}: {panel.GetType().Name} background is {brightness} (0 = black, 255 = white)");
            }
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Preferences_OfferTheDockPanelPresets()
    {
        SettingsService.Current.DockTheme = DockThemeSetting.VsCode;
        var window = new SettingsWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var box = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "DockThemeBox");
        Assert.Equal(
            [DockThemeSetting.Default, DockThemeSetting.Rider, DockThemeSetting.VsCode],
            box.Items.Cast<DockThemeSetting>().ToArray());
        Assert.Equal(DockThemeSetting.VsCode, box.SelectedItem);

        // The choice goes into the working copy; it is written on OK (not exercised
        // here: that saves the real settings file).
        box.SelectedItem = DockThemeSetting.Rider;
        Assert.Equal(DockThemeSetting.Rider, ((SettingsViewModel)window.DataContext!).DockTheme);
        Assert.Equal(DockThemeSetting.VsCode, SettingsService.Current.DockTheme);
        window.Close();
    }
}
