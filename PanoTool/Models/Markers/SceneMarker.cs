using System.ComponentModel;
using Zenkei.Editing;
using Zenkei.PropertyGrid;

namespace Zenkei.Models.Markers;

public class SceneMarker : MarkerBase
{
    public override string Type => "scene";

    private string _targetScene = "";
    [SceneId]
    [Undoable(nameof(S.Undo_ChangeLinkTarget), Coalesce = false)]
    [LocalizedCategory(nameof(S.Category_SceneLink)), LocalizedDescription(nameof(S.Desc_IDOfTheTargetSceneToNavigate))]
    [LocalizedDisplayName(nameof(S.Prop_TargetScene))]
    public string TargetScene { get => _targetScene; set { _targetScene = value; OnPropertyChanged(); } }

    private string? _text;
    [Undoable(nameof(S.Undo_EditMarkerLabel))]
    [LocalizedCategory(nameof(S.Category_SceneLink)), LocalizedDescription(nameof(S.Desc_OptionalTransitionLabelShownOnTheMarker))]
    [LocalizedDisplayName(nameof(S.Prop_Text))]
    public string? Text { get => _text; set { _text = value; OnPropertyChanged(); } }
}
