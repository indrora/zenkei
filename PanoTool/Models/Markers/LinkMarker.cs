using System.ComponentModel;
using Zenkei.Editing;

namespace Zenkei.Models.Markers;

/// <summary>A marker that opens a web address.</summary>
public class LinkMarker : MarkerBase
{
    public override string Type => "link";

    private string _url = "";
    [Undoable("Edit Link URL")]
    [Category("Link"), Description("URL to open when the marker is clicked")]
    public string Url { get => _url; set { _url = value; OnPropertyChanged(); } }

    // Shown as the hotspot's tooltip and as the title of the embedded window.
    private string? _text;
    [Undoable("Edit Link Label")]
    [DisplayName("Label")]
    [Category("Link"), Description("Text shown when hovering the marker; the page address is used when empty")]
    public string? Text { get => _text; set { _text = value; OnPropertyChanged(); } }

    // False: the link opens in a new browser tab.  True: the exported tour shows the
    // page in a window on top of the panorama, with close and "open in new tab" buttons.
    private bool _embed;
    [Undoable("Change Link Mode", Coalesce = false)]
    [DisplayName("Open Embedded")]
    [Category("Link"), Description("Show the page in a window inside the tour instead of a new browser tab. Some sites refuse to be embedded; the window's pop-out button still opens them.")]
    public bool Embed { get => _embed; set { _embed = value; OnPropertyChanged(); } }
}
