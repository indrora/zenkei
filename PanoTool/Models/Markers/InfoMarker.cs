using System.ComponentModel;
using Zenkei.Editing;
using Zenkei.PropertyGrid;

namespace Zenkei.Models.Markers;

public class InfoMarker : MarkerBase
{
    public override string Type => "info";

    private string _text = "";
    [Multiline]
    [Undoable(nameof(S.Undo_EditMarkerText))]
    [LocalizedCategory(nameof(S.Category_Info)), LocalizedDescription(nameof(S.Desc_TextToDisplayWhenThisMarkerIs))]
    [LocalizedDisplayName(nameof(S.Prop_Text))]
    public string Text { get => _text; set { _text = value; OnPropertyChanged(); } }
}
