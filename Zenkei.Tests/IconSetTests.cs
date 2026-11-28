using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.ViewModels;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>
/// The bundled icon sets (Fluent, Material, Tabler, Iconoir): the data, the drawing of
/// their SVG.
/// </summary>
public class IconSetTests : IDisposable
{
    public void Dispose() => MarkerIconRenderer.Theme = MarkerIconTheme.Fluent;

    // ── Data ──────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void EverySet_Loads_WithItsCreditAndThousandsOfIcons()
    {
        foreach (var theme in IconSets.Themes)
        {
            var set = IconSets.For(theme);
            Assert.Equal(IconSets.IdOf(theme), set.Id);
            Assert.True(set.Names.Count > 1500, $"{set.Id} has only {set.Names.Count} icons");
            Assert.Equal(24, set.Size);
            Assert.False(string.IsNullOrWhiteSpace(set.Name));
            Assert.False(string.IsNullOrWhiteSpace(set.Author));
            Assert.False(string.IsNullOrWhiteSpace(set.License));
            Assert.StartsWith("https://", set.Url);
            Assert.Same(set, IconSets.For(theme)); // loaded once
        }

        Assert.Equal(MarkerIconTheme.Tabler, MarkerIconLibrary.ParseTheme("tabler"));
        Assert.Equal(MarkerIconTheme.Iconoir, MarkerIconLibrary.ParseTheme(" Iconoir "));
    }

    [AvaloniaFact]
    public void ASet_FindsIconsByNameAndByAlternativeName_AndWritesThemAsStandAloneSvg()
    {
        var tabler = IconSets.For(MarkerIconTheme.Tabler);

        Assert.Equal("anchor", tabler.Resolve(" anchor "));
        Assert.Null(tabler.Resolve("no-such-icon-anywhere"));
        Assert.Null(tabler.Resolve(null));
        Assert.True(tabler.Contains("anchor"));

        var svg = tabler.Svg("anchor")!;
        Assert.StartsWith("<svg xmlns=\"http://www.w3.org/2000/svg\"", svg);
        Assert.Contains("viewBox=\"0 0 24 24\"", svg);
        Assert.Contains("#FFFFFF", svg);
        Assert.DoesNotContain("currentColor", svg); // a file on its own has no "current colour"
        Assert.Null(tabler.Svg("no-such-icon-anywhere"));

        // Material carries thousands of second names; they lead to the real icon.
        var material = IconSets.For(MarkerIconTheme.Material);
        Assert.Equal("account", material.Resolve("account"));
        Assert.Contains("account", material.Search("person")); // "person" is another name for it
    }

    [AvaloniaFact]
    public void Search_MatchesEveryWord_BestFirst()
    {
        var tabler = IconSets.For(MarkerIconTheme.Tabler);

        Assert.Same(tabler.Names, tabler.Search(""));
        Assert.Same(tabler.Names, tabler.Search("   "));

        var anchors = tabler.Search("anchor");
        Assert.Equal("anchor", anchors[0]); // the exact name leads
        Assert.All(anchors, n => Assert.Contains("anchor", n));

        var arrows = tabler.Search("Arrow UP");
        Assert.Equal("arrow-up", arrows[0]);
        Assert.All(arrows, n => { Assert.Contains("arrow", n); Assert.Contains("up", n); });
        Assert.True(arrows.Count < tabler.Search("arrow").Count);

        Assert.Empty(tabler.Search("zzzqqq"));
    }

    // ── Drawing ───────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void EveryIconOfEverySet_CanBeDrawn()
    {
        // The browser offers all of them, so all of them must turn into a drawing.
        foreach (var theme in IconSets.Themes)
        {
            var set = IconSets.For(theme);
            var failed = set.Names.Where(n => IconDrawing.FromBody(set.Body(n), set.Size, Colors.White) == null).ToList();
            Assert.True(failed.Count == 0,
                $"{set.Id}: {failed.Count} icon(s) could not be drawn, e.g. {string.Join(", ", failed.Take(5))}");
        }
    }

    [AvaloniaFact]
    public void IconDrawing_DrawsStrokesAndFills_WhereItIsTold()
    {
        // A line drawing (Tabler) and a filled one (Material), each into the right half
        // of a 96 × 48 picture: ink there, none in the left half.
        foreach (var (theme, name) in new[] { (MarkerIconTheme.Tabler, "anchor"), (MarkerIconTheme.Material, "anchor") })
        {
            var image = IconSets.WhiteImage(theme, name);
            Assert.IsType<IconDrawing>(image);
            Assert.Equal(new Size(24, 24), image!.Size);

            using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(96, 48), new Vector(96, 96));
            using (var context = target.CreateDrawingContext())
                context.DrawImage(image, new Rect(48, 0, 48, 48));
            using var stream = new MemoryStream();
            target.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            using var bitmap = SKBitmap.Decode(stream.ToArray());

            int left = 0, right = 0;
            for (var y = 0; y < 48; y++)
                for (var x = 0; x < 96; x++)
                    if (bitmap.GetPixel(x, y).Alpha > 128) { if (x < 48) left++; else right++; }
            Assert.Equal(0, left);
            Assert.True(right > 80, $"{theme} '{name}' drew only {right} pixels");
        }

        Assert.Null(IconSets.WhiteImage(MarkerIconTheme.Tabler, "no-such-icon-anywhere"));
        Assert.Null(IconSets.WhiteImage(MarkerIconTheme.Tabler, null));
    }

    [AvaloniaFact] // building geometry needs the UI platform
    public void IconDrawing_ReadsTransforms_AndRefusesWhatIsNotAnIcon()
    {
        // Right to left, as SVG applies them: scale first, then move.
        var matrix = IconDrawing.ParseTransform("translate(2 3) scale(2)");
        Assert.Equal(new Point(4, 5), new Point(1, 1).Transform(matrix));
        Assert.Equal(new Point(1.2, 2.4), new Point(1, 2).Transform(IconDrawing.ParseTransform("scale(1.2)")));
        Assert.True(IconDrawing.ParseTransform("").IsIdentity);
        Assert.True(IconDrawing.ParseTransform("skewX(20)").IsIdentity); // unknown: left alone

        Assert.Null(IconDrawing.FromBody("", 24, Colors.White));
        Assert.Null(IconDrawing.FromBody("<path d=\"M0 0h10\" fill=\"none\"/>", 24, Colors.White)); // paints nothing
        Assert.Null(IconDrawing.FromBody("<path d=", 24, Colors.White));                               // not XML
        Assert.Null(IconDrawing.FromDocument("<html/>", Colors.White));
        Assert.Null(IconDrawing.FromDocument("not svg at all", Colors.White));

        var drawing = IconDrawing.FromDocument(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 16\"><rect x=\"1\" y=\"1\" width=\"30\" height=\"14\" rx=\"3\"/><circle cx=\"8\" cy=\"8\" r=\"3\"/></svg>",
            Colors.White);
        Assert.NotNull(drawing);
        Assert.Equal(new Size(32, 16), drawing.Size);
    }

    /// <summary>Keeps a picture of the window when ZENKEI_TEST_ARTIFACTS is set.</summary>
    private static void SaveFrame(Window window, string fileName)
    {
        if (Environment.GetEnvironmentVariable("ZENKEI_TEST_ARTIFACTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()
            ?.Save(Path.Combine(dir, fileName), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}
