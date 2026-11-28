using System.ComponentModel;
using System.Runtime.CompilerServices;
using Zenkei.Editing;
using Zenkei.PropertyGrid;

namespace Zenkei.Models.Markers;

public abstract class MarkerBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    [Browsable(false)]
    public abstract string Type { get; }

    // Raw radians — serialised to YAML; Position exposes the same value in degrees.
    // Notifies on change so the canvas, the PropertyGrid and the undo tracker all
    // follow a move no matter who made it (drag, typed value, undo).
    private YawPitch? _coords;
    [Browsable(false)]
    [Undoable(nameof(S.Undo_MoveMarker))]
    public YawPitch? Coords
    {
        get => _coords;
        set
        {
            if (_coords == value) return;
            _coords = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Position));
        }
    }

    // ── Position as combined Yaw/Pitch (degrees) ───────────────────────────────
    // Rendered by YawPitchCellFactory + YawPitchControl in the PropertyGrid.

    [UndoIgnored] // degrees view over Coords, which is what gets recorded
    [LocalizedCategory(nameof(S.Category_Position)), LocalizedDescription(nameof(S.Desc_YawAndPitchInDegrees))]
    [LocalizedDisplayName(nameof(S.Prop_Position))]
    public YawPitch Position
    {
        get => Coords.HasValue
            ? new YawPitch(Coords.Value.Yaw   * 180.0 / Math.PI,
                           Coords.Value.Pitch * 180.0 / Math.PI)
            : new YawPitch(0.0, 0.0);
        // The Coords setter raises both change notifications.
        set => Coords = new YawPitch(
            value.Yaw   * Math.PI / 180.0,
            value.Pitch * Math.PI / 180.0);
    }

    // Name of an icon from MarkerIconLibrary (or a custom entry in TourDocument.Icons);
    // null/empty means "use the default icon for this marker type".
    private string? _marker;
    [MarkerIcon]
    [Undoable(nameof(S.Undo_ChangeMarkerIcon), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_Icon))]
    [LocalizedCategory(nameof(S.Category_Appearance)), LocalizedDescription(nameof(S.Desc_IconShownForThisMarkerDefaultFollows))]
    public string? Marker { get => _marker; set { _marker = value; OnPropertyChanged(); } }

    // A bookmarked marker is listed under its scene in the exported tour's Scenes
    // panel, so visitors can jump straight to it.
    private bool _bookmark;
    [Undoable(nameof(S.Undo_ChangeBookmark), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_Bookmark))]
    [LocalizedCategory(nameof(S.Category_Appearance)), LocalizedDescription(nameof(S.Desc_ListThisMarkerUnderItsSceneIn))]
    public bool Bookmark { get => _bookmark; set { _bookmark = value; OnPropertyChanged(); } }
}
