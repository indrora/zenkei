using System.IO.Compression;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>Marker icon themes (Fluent / Material) and custom icons imported into a project.</summary>
public class MarkerThemeTests : IDisposable
{
    // The theme is process-wide drawing state; never leak a test's choice into the next.
    public void Dispose() => MarkerIconRenderer.Theme = MarkerIconTheme.Fluent;

    private static string IconFile() => Path.Combine(TestData.RepoRoot, "art", "fullIcon", "fullIcon32.png");

    private static async Task<(MainWindowViewModel Vm, Scene Scene)> EditorAsync()
    {
        var first = true;
        var vm = new MainWindowViewModel();
        vm.FilePickerDelegate = (_, _) =>
        {
            if (!first) return Task.FromResult<IEnumerable<string>>([]);
            first = false;
            return Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        };
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        return (vm, vm.Document.Scenes["pano_sunset"]);
    }

    // ── Themes ────────────────────────────────────────────────────────────────

    [Fact]
    public void Theme_IsSavedOnlyWhenNotTheDefault_AndUnknownNamesFallBack()
    {
        var doc = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        Assert.DoesNotContain("markerTheme", TourYamlSerializer.Serialize(doc));

        doc.Default.MarkerTheme = MarkerIconTheme.Material;
        var yaml = TourYamlSerializer.Serialize(doc);
        Assert.Contains("markerTheme: material", yaml);

        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(yaml);
        Assert.Equal(MarkerIconTheme.Material, TourYamlSerializer.LoadFromStore(store).Default.MarkerTheme);

        Assert.Equal(MarkerIconTheme.Fluent, MarkerIconLibrary.ParseTheme(null));
        Assert.Equal(MarkerIconTheme.Fluent, MarkerIconLibrary.ParseTheme("neon"));
        Assert.Equal(MarkerIconTheme.Fluent, MarkerIconLibrary.ParseTheme("7"));
        Assert.Equal(MarkerIconTheme.Material, MarkerIconLibrary.ParseTheme(" MATERIAL "));
    }

    [AvaloniaFact]
    public void EveryIcon_RendersInEveryTheme_AndTheThemesLookDifferent()
    {
        var others = IconSets.Themes.Where(t => t != MarkerIconTheme.Fluent).ToArray();
        Assert.Equal([MarkerIconTheme.Material, MarkerIconTheme.Tabler, MarkerIconTheme.Iconoir], others);

        foreach (var theme in others)
        {
            var differing = 0;
            foreach (var icon in MarkerIconLibrary.All)
            {
                // The icon must exist in the theme's own set: the renderer's fallback to
                // Fluent is for accidents, not something to rely on.
                Assert.True(IconSets.For(theme).Contains(icon.NameIn(theme)),
                    $"{theme} has no icon called '{icon.NameIn(theme)}' (for '{icon.Name}')");

                var fluent = MarkerIconRenderer.RenderGlyphPng(icon, 64, MarkerIconTheme.Fluent);
                var themed = MarkerIconRenderer.RenderGlyphPng(icon, 64, theme);

                using var bitmap = SKBitmap.Decode(themed);
                var inked = 0;
                for (var y = 0; y < bitmap.Height; y++)
                    for (var x = 0; x < bitmap.Width; x++)
                        if (bitmap.GetPixel(x, y).Alpha > 128) inked++;
                Assert.True(inked > 40, $"{theme} icon '{icon.Name}' rendered only {inked} opaque pixels");

                if (!fluent.AsSpan().SequenceEqual(themed)) differing++;
            }
            Assert.Equal(MarkerIconLibrary.All.Count, differing);
        }

        // Catalogue of each set, kept when ZENKEI_TEST_ARTIFACTS is set.
        if (Environment.GetEnvironmentVariable("ZENKEI_TEST_ARTIFACTS") is { Length: > 0 } dir)
        {
            const int cell = 56, columns = 12, radius = 18;
            var icons = MarkerIconLibrary.All;
            var rows  = (icons.Count + columns - 1) / columns;
            Directory.CreateDirectory(dir);
            foreach (var theme in others)
            {
                using var sheet = new Avalonia.Media.Imaging.RenderTargetBitmap(
                    new Avalonia.PixelSize(columns * cell, rows * cell), new Avalonia.Vector(96, 96));
                using (var context = sheet.CreateDrawingContext())
                {
                    context.FillRectangle(Avalonia.Media.Brushes.Black, new Avalonia.Rect(0, 0, columns * cell, rows * cell));
                    for (var i = 0; i < icons.Count; i++)
                        MarkerIconRenderer.Draw(context,
                            new Avalonia.Point(i % columns * cell + cell / 2.0, i / columns * cell + cell / 2.0),
                            radius, MarkerIconLibrary.MarkerTypes[i % 4], icons[i], theme: theme);
                }
                sheet.Save(Path.Combine(dir, $"marker-badges-{theme.ToString().ToLowerInvariant()}.png"),
                    Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
    }

    [AvaloniaFact]
    public async Task ChangingTheToursTheme_SwitchesEveryBadge_IsUndoable_AndDoesNotOutliveTheDocument()
    {
        var (vm, _) = await EditorAsync();
        var redraws = 0;
        void Count() => redraws++;
        MarkerIconRenderer.AppearanceChanged += Count;
        try
        {
            Assert.Equal(MarkerIconTheme.Fluent, MarkerIconRenderer.Theme);

            vm.Document.Default.MarkerTheme = MarkerIconTheme.Material; // as Project Settings does
            Assert.Equal(MarkerIconTheme.Material, MarkerIconRenderer.Theme);
            Assert.True(redraws > 0);
            Assert.Equal("_Undo Change Marker Theme", vm.UndoMenuHeader);

            vm.UndoCommand.Execute(null);
            Assert.Equal(MarkerIconTheme.Fluent, MarkerIconRenderer.Theme);

            vm.RedoCommand.Execute(null);
            Assert.Equal(MarkerIconTheme.Material, MarkerIconRenderer.Theme);

            // A new document starts from its own setting, not the last document's.
            await vm.NewDocumentCommand.ExecuteAsync(null);
            Assert.Equal(MarkerIconTheme.Fluent, MarkerIconRenderer.Theme);
        }
        finally
        {
            MarkerIconRenderer.AppearanceChanged -= Count;
        }
    }

    [AvaloniaFact]
    public async Task Export_UsesTheToursTheme_ForTheIconImages()
    {
        var (vm, scene) = await EditorAsync();
        scene.Markers.Add(new InfoMarker { Text = "hi", Marker = "star", Coords = new YawPitch(0, 1.5) });
        var fluentDir = Path.Combine(TestData.NewTempDirectory(), "fluent");
        Assert.Null(await vm.ExportToAsync(fluentDir));

        vm.Document.Default.MarkerTheme = MarkerIconTheme.Material;
        var materialDir = Path.Combine(TestData.NewTempDirectory(), "material");
        Assert.Null(await vm.ExportToAsync(materialDir));

        Assert.NotEqual(
            File.ReadAllBytes(Path.Combine(fluentDir, "icons", "zk-star.png")),
            File.ReadAllBytes(Path.Combine(materialDir, "icons", "zk-star.png")));
    }

    [AvaloniaFact]
    public void ProjectSettings_OfferTheMarkerIconStyle()
    {
        var doc = new TourDocument();
        var dialog = new ProjectSettingsDialog(doc, ["lobby"]);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var theme = dialog.GetVisualDescendants().OfType<ComboBox>()
            .Single(c => c.SelectedItem is MarkerIconTheme);
        Assert.Equal(MarkerIconTheme.Fluent, theme.SelectedItem);

        theme.SelectedItem = MarkerIconTheme.Material;
        var ok = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"));
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal(MarkerIconTheme.Material, doc.Default.MarkerTheme);
    }

    // ── Custom icons ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData("My Icon (final)", "my-icon-final")]
    [InlineData("Star",            "star-2")]       // "star" is a built-in icon
    [InlineData("logo",            "logo-2")]       // already imported
    [InlineData("???",             "icon")]
    [InlineData(null,              "icon")]
    public void ImportedIconNames_AreTidy_AndNeverShadowAnExistingIcon(string? fileStem, string expected)
    {
        Assert.Equal(expected, MainWindowViewModel.UniqueIconName(fileStem, ["logo"]));
    }

    [AvaloniaFact]
    public async Task ImportingAnIcon_AddsItToTheProject_AssignsIt_AsOneUndoStep()
    {
        var (vm, scene) = await EditorAsync();
        var marker = new InfoMarker { Text = "hi", Coords = new YawPitch(0, 1.5) };
        scene.Markers.Add(marker);
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([IconFile()]);
        var steps = vm.UndoStack.UndoCount;

        await vm.Properties.ImportMarkerIconAsync(marker);

        Assert.Equal(steps + 1, vm.UndoStack.UndoCount);
        Assert.Equal("_Undo Import Marker Icon", vm.UndoMenuHeader);
        Assert.Equal("fullicon32", marker.Marker);
        Assert.Equal("icons/fullicon32.png", vm.Document.Icons["fullicon32"]);
        Assert.Equal(File.ReadAllBytes(IconFile()), vm.Document.Store!.GetImageBytes("icons/fullicon32.png"));
        Assert.Equal(["fullicon32"], vm.Properties.CustomIconNames.ToArray());

        // The renderer can now draw it.
        var image = MarkerIconRenderer.CustomIconProvider!("fullicon32");
        Assert.NotNull(image);
        Assert.Equal(32, image.Size.Width);
        Assert.Null(MarkerIconRenderer.CustomIconProvider("star")); // built-ins are not "custom"

        vm.UndoCommand.Execute(null);
        Assert.Null(marker.Marker);
        Assert.Empty(vm.Document.Icons);
        Assert.Null(MarkerIconRenderer.CustomIconProvider("fullicon32"));

        vm.RedoCommand.Execute(null);
        Assert.Equal("fullicon32", marker.Marker);
        Assert.NotNull(MarkerIconRenderer.CustomIconProvider("fullicon32"));
    }

    [AvaloniaFact]
    public async Task ImportingSomethingThatIsNotAnImage_IsRefused()
    {
        var (vm, scene) = await EditorAsync();
        var marker = new InfoMarker();
        scene.Markers.Add(marker);
        var bogus = Path.Combine(TestData.NewTempDirectory(), "notes.png");
        File.WriteAllText(bogus, "this is not a PNG");
        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([bogus]);
        string? error = null;
        vm.ShowErrorDelegate = (title, _) => { error = title; return Task.CompletedTask; };

        await vm.Properties.ImportMarkerIconAsync(marker);

        Assert.Equal("Could not import icon", error);
        Assert.Null(marker.Marker);
        Assert.Empty(vm.Document.Icons);
    }

    [AvaloniaFact]
    public async Task CustomIcons_AreSavedWithTheProject_ExportedWithTheTour_AndDroppedIfTheImportWasUndone()
    {
        var (vm, scene) = await EditorAsync();
        var kept    = new InfoMarker { Text = "kept",    Coords = new YawPitch(0.0, 1.5) };
        var undone  = new InfoMarker { Text = "undone",  Coords = new YawPitch(0.5, 1.5) };
        scene.Markers.Add(kept);
        scene.Markers.Add(undone);

        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([IconFile()]);
        await vm.Properties.ImportMarkerIconAsync(kept);        // → "fullicon32"
        await vm.Properties.ImportMarkerIconAsync(undone);      // → "fullicon32-2"
        Assert.Equal("fullicon32-2", undone.Marker);
        vm.UndoCommand.Execute(null);

        var path = Path.Combine(TestData.NewTempDirectory(), "tour.zkp");
        vm.SaveFilePickerDelegate = (_, _) => Task.FromResult<string?>(path);
        await vm.SaveDocumentCommand.ExecuteAsync(null);

        using (var zip = ZipFile.OpenRead(path))
        {
            var entries = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("icons/fullicon32.png", entries);
            Assert.DoesNotContain("icons/fullicon32-2.png", entries);
        }

        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        Assert.Null(await vm.ExportToAsync(outDir));
        Assert.Equal(File.ReadAllBytes(IconFile()), File.ReadAllBytes(Path.Combine(outDir, "icons", "fullicon32.png")));
        var spots = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("scenes").GetProperty("pano_sunset").GetProperty("hotSpots").EnumerateArray().ToArray();
        Assert.Equal("zk-hotspot zk-type-info zk-custom-fullicon32", spots[0].GetProperty("cssClass").GetString());
        Assert.Equal("zk-hotspot zk-type-info zk-icon-info",         spots[1].GetProperty("cssClass").GetString());

        // Reopening brings the icon back with the project.
        Assert.True(vm.OpenDocumentFromPath(path, preCache: false));
        Assert.Equal("icons/fullicon32.png", vm.Document.Icons["fullicon32"]);
        Assert.NotNull(MarkerIconRenderer.CustomIconProvider!("fullicon32"));
    }

    [AvaloniaFact]
    public async Task IconPicker_ListsCustomIcons_AndHasAnImportButton()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        vm.FilePickerDelegate    = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
        vm.ConfirmDialogDelegate = (_, _) => Task.FromResult(true);
        window.Show();
        await vm.SceneList.AddImageCommand.ExecuteAsync(null);
        vm.AddInfoMarkerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var marker = vm.Document.Scenes["pano_sunset"].Markers.Single();

        var properties = window.GetVisualDescendants().OfType<PropertiesView>().Single();
        var import = properties.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Import…"));

        vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([IconFile()]);
        import.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        // The button starts the import without awaiting it (it reads the file off the
        // UI thread), so give it a moment to finish.
        for (var i = 0; i < 300 && marker.Marker == null; i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal("fullicon32", marker.Marker);
        // Default + the custom icon + the library; the custom one is selected.
        var picker = properties.GetVisualDescendants().OfType<ComboBox>()
            .Single(c => c.ItemCount == MarkerIconLibrary.All.Count + 2);
        Assert.Equal(1, picker.SelectedIndex);
        window.Close();
    }
}
