using System.ComponentModel;
using System.Runtime.CompilerServices;
using Zenkei.Editing;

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
    [Undoable("Move Marker")]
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
    [Category("Position"), Description("Yaw and pitch in degrees")]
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

    private string? _marker;
    [Undoable("Change Marker Icon", Coalesce = false)]
    [Category("Appearance"), Description("Named icon override from the tour's icon library")]
    public string? Marker { get => _marker; set { _marker = value; OnPropertyChanged(); } }
}
