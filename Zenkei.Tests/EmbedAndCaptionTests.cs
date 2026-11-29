using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Storage;
using Zenkei.Views;

namespace Zenkei.Tests;

/// <summary>Video-site recognition for embedded links, attachment title and caption, and the full colour picker.</summary>
public class EmbedAndCaptionTests
{
    // ── Recognising video links ───────────────────────────────────────────────

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ",          "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ",                         "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("youtu.be/dQw4w9WgXcQ",                                 "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ&list=PL1",   "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ",           "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ",             "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ",            "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=1m30s",                 "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?start=90")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=45",     "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?start=45")]
    [InlineData("https://vimeo.com/76979871",                           "https://player.vimeo.com/video/76979871")]
    [InlineData("https://vimeo.com/76979871/abcdef1234",                "https://player.vimeo.com/video/76979871?h=abcdef1234")]
    [InlineData("https://vimeo.com/channels/staffpicks/76979871",       "https://player.vimeo.com/video/76979871")]
    [InlineData("https://player.vimeo.com/video/76979871?h=abcdef1234", "https://player.vimeo.com/video/76979871?h=abcdef1234")]
    [InlineData("https://www.dailymotion.com/video/x8abc12_some-title", "https://www.dailymotion.com/embed/video/x8abc12")]
    [InlineData("https://dai.ly/x8abc12",                               "https://www.dailymotion.com/embed/video/x8abc12")]
    [InlineData("https://www.loom.com/share/0123456789abcdef",          "https://www.loom.com/embed/0123456789abcdef")]
    public void KnownVideoLinks_BecomeTheirPlayerAddress(string url, string expected) =>
        Assert.Equal(expected, EmbedUrls.ToPlayerUrl(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://example.org/watch?v=dQw4w9WgXcQ")]       // not a video site
    [InlineData("https://www.youtube.com/")]                      // no video
    [InlineData("https://www.youtube.com/@somechannel")]
    [InlineData("https://www.youtube.com/watch?v=short")]         // too short to be an id
    [InlineData("https://www.youtube.com/watch?v=a/b\"><script>")] // would change the address
    [InlineData("https://vimeo.com/about")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://evil.example/youtube.com/watch?v=dQw4w9WgXcQ")]
    public void OtherAddresses_AreLeftAlone(string? url) =>
        Assert.Null(EmbedUrls.ToPlayerUrl(url));

    [Theory]
    [InlineData("90", 90)] [InlineData("90s", 90)] [InlineData("1m30s", 90)]
    [InlineData("1h2m3s", 3723)] [InlineData("abc", 0)] [InlineData("", 0)] [InlineData("-5", 0)]
    public void StartTimes_AreReadAsSeconds(string text, int seconds) =>
        Assert.Equal(seconds, EmbedUrls.ParseSeconds(text));

    // ── Export ────────────────────────────────────────────────────────────────

    private static JsonElement[] ExportSpots(TourDocument doc)
    {
        var outDir = Path.Combine(TestData.NewTempDirectory(), "export");
        PannellumExporter.Export(doc, outDir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "tour.json"))).RootElement
            .GetProperty("scenes").GetProperty("lobby").GetProperty("hotSpots").EnumerateArray().ToArray();
    }

    private static TourDocument DocWith(params MarkerBase[] markers)
    {
        var doc   = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        var scene = new Scene { Id = "lobby", Title = "Lobby" };
        foreach (var m in markers) { m.Coords = new YawPitch(0, 1.5); scene.Markers.Add(m); }
        doc.Scenes[scene.Id] = scene;
        return doc;
    }

    [Fact]
    public void Export_EmbeddedVideoLink_UsesThePlayer_AndKeepsThePageForNewTab()
    {
        var spots = ExportSpots(DocWith(
            new LinkMarker { Url = "https://youtu.be/dQw4w9WgXcQ", Embed = true },
            new LinkMarker { Url = "https://youtu.be/dQw4w9WgXcQ", Embed = false },
            new LinkMarker { Url = "https://example.org/", Embed = true }));

        Assert.Equal("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", spots[0].GetProperty("zkEmbed").GetString());
        Assert.Equal("https://youtu.be/dQw4w9WgXcQ", spots[0].GetProperty("zkEmbedPage").GetString());

        // Not set to embed: a plain new-tab link to the page as written.
        Assert.Equal("https://youtu.be/dQw4w9WgXcQ", spots[1].GetProperty("URL").GetString());
        Assert.False(spots[1].TryGetProperty("zkEmbed", out _));

        // Unknown site: as before, and no separate page address.
        Assert.Equal("https://example.org/", spots[2].GetProperty("zkEmbed").GetString());
        Assert.False(spots[2].TryGetProperty("zkEmbedPage", out _));
    }

    [Fact]
    public void Export_AttachmentTitleAndCaption_GoToThePage_AndTitleFallsBackToTheLabel()
    {
        var doc = DocWith(
            new AttachmentMarker { File = "attachments/x.png", FileName = "x.png", Title = " Plan ", Caption = "Ground floor\nsouth wing" },
            new AttachmentMarker { File = "attachments/x.png", FileName = "x.png", Text = "Hover only" });
        doc.Store!.PutImageBytes("attachments/x.png", [1, 2, 3]);

        var spots = ExportSpots(doc);

        var first = spots[0].GetProperty("zkAttachment");
        Assert.Equal("Plan", first.GetProperty("title").GetString());
        Assert.Equal("Ground floor\nsouth wing", first.GetProperty("caption").GetString());
        Assert.Equal("Plan", spots[0].GetProperty("text").GetString());   // no label: the title

        var second = spots[1].GetProperty("zkAttachment");
        Assert.False(second.TryGetProperty("title", out _));
        Assert.False(second.TryGetProperty("caption", out _));
        Assert.Equal("Hover only", spots[1].GetProperty("text").GetString());
    }

    [Fact]
    public void Attachment_TitleAndCaption_RoundTripThroughTheProjectFile()
    {
        var doc = DocWith(new AttachmentMarker { File = "attachments/a.pdf", Title = "Plan", Caption = "Line 1\nLine 2" });
        var store = ZipProjectStore.CreateEmpty();
        store.PutManifestYaml(TourYamlSerializer.Serialize(doc));

        var loaded = Assert.IsType<AttachmentMarker>(TourYamlSerializer.LoadFromStore(store).Scenes["lobby"].Markers.Single());
        Assert.Equal("Plan", loaded.Title);
        Assert.Equal("Line 1\nLine 2", loaded.Caption);
    }

    // ── Colour picker ─────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void ColourChoice_FullPicker_ChangesTheColour_AndFollowsTypedOnes()
    {
        var choice = new ColorChoice("#FFFFFF");
        var window = new Window { Content = choice };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var more = window.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout != null);
        var picker = Assert.IsType<Avalonia.Controls.ColorView>(((Flyout)more.Flyout!).Content);
        var changes = 0;
        choice.Changed += () => changes++;

        picker.Color = Avalonia.Media.Color.Parse("#12AB34");
        Assert.Equal("#12AB34", choice.Color);
        Assert.Equal("#12AB34", choice.Box.Text);
        Assert.Equal(1, changes);

        // A typed colour moves the picker without coming back as a second change.
        choice.Box.Text = "#FF0000";
        Assert.Equal(Avalonia.Media.Color.Parse("#FF0000"), picker.Color);
        Assert.Equal(2, changes);
        window.Close();
    }
}
