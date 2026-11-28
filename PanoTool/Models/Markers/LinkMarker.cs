using System.ComponentModel;
using Zenkei.Editing;

namespace Zenkei.Models.Markers;

/// <summary>A marker that opens a web address.</summary>
public class LinkMarker : MarkerBase
{
    public override string Type => "link";

    private string _url = "";
    [Undoable(nameof(S.Undo_EditLinkURL))]
    [LocalizedCategory(nameof(S.Category_Link)), LocalizedDescription(nameof(S.Desc_URLToOpenWhenTheMarkerIs))]
    [LocalizedDisplayName(nameof(S.Prop_Url))]
    public string Url { get => _url; set { _url = value; OnPropertyChanged(); } }

    // Shown as the hotspot's tooltip and as the title of the embedded window.
    private string? _text;
    [Undoable(nameof(S.Undo_EditLinkLabel))]
    [LocalizedDisplayName(nameof(S.Prop_Label))]
    [LocalizedCategory(nameof(S.Category_Link)), LocalizedDescription(nameof(S.Desc_TextShownWhenHoveringTheMarkerThe))]
    public string? Text { get => _text; set { _text = value; OnPropertyChanged(); } }

    // False: the link opens in a new browser tab.  True: the exported tour shows the
    // page in a window on top of the panorama, with close and "open in new tab" buttons.
    private bool _embed;
    [Undoable(nameof(S.Undo_ChangeLinkMode), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_OpenEmbedded))]
    [LocalizedCategory(nameof(S.Category_Link)), LocalizedDescription(nameof(S.Desc_ShowThePageInAWindowInside))]
    public bool Embed { get => _embed; set { _embed = value; OnPropertyChanged(); } }
}
