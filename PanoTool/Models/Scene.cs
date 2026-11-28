using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Zenkei.Editing;
using Zenkei.Models.Markers;
using Zenkei.PropertyGrid; // [Degrees], [Multiline], [SceneImage]
using Zenkei.Storage;

namespace Zenkei.Models;

public class Scene : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    // Scene key in TourDocument.Scenes — not stored in YAML body.
    // Shown read-only in Properties; rename via right-click.
    // Id and Image carry no [Undoable]: they only change inside the rename / replace-image
    // operations, which the view-models record as whole undo steps.
    private string _id = "";
    [Category("Scene"), ReadOnly(true), Description("Scene ID — right-click to rename")]
    public string Id
    {
        get => _id;
        set { _id = value; OnPropertyChanged(); }
    }

    private string _image = "";
    [SceneImage]
    [Category("Scene"), Description("Panorama image")]
    public string Image { get => _image; set { _image = value; OnPropertyChanged(); } }

    // Runtime-only — injected by SceneListViewModel after load; never serialized.
    [Browsable(false)]
    public ZipProjectStore? RuntimeStore { get; set; }

    [Browsable(false)]
    public Func<Task>? RequestImageReplace { get; set; }

    private string _title = "";
    [Undoable("Edit Scene Title")]
    [Category("Scene"), Description("Display name for this scene")]
    public string Title { get => _title; set { _title = value; OnPropertyChanged(); } }

    private string? _description;
    [Multiline]
    [Undoable("Edit Scene Description")]
    [Category("Scene"), Description("Optional description text")]
    public string? Description { get => _description; set { _description = value; OnPropertyChanged(); } }

    // Runtime-only — never written to YAML
    [Browsable(false)]
    public string? BaseDirectory { get; set; }

    [Browsable(false)]
    public string ResolvedImagePath =>
        string.IsNullOrEmpty(Image) || Path.IsPathRooted(Image) || string.IsNullOrEmpty(BaseDirectory)
            ? Image
            : Path.Combine(BaseDirectory, Image);

    // Radians — read/written by the canvas and serializer; degrees via InitialPosition below.
    // Default is straight ahead at equatorial center (yaw=0°, pitch=90°).
    private YawPitch _initial = new YawPitch(0.0, Math.PI / 2);
    [Browsable(false)]
    [Undoable("Move Initial View")]
    public YawPitch Initial
    {
        get => _initial;
        set
        {
            _initial = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(InitialPosition));
        }
    }

    /// <summary>
    /// Initial viewpoint in degrees — shown in the Properties panel and rendered by
    /// YawPitchCellFactory. Backed by <see cref="Initial"/> which stores radians.
    /// </summary>
    [UndoIgnored] // degrees view over Initial, which is what gets recorded
    [Category("View"), Description("Initial camera direction (degrees)")]
    public YawPitch InitialPosition
    {
        get => new(Initial.Yaw   * 180.0 / Math.PI,
                   Initial.Pitch * 180.0 / Math.PI);
        set
        {
            Initial = new YawPitch(value.Yaw   * Math.PI / 180.0,
                                   value.Pitch * Math.PI / 180.0);
            OnPropertyChanged();
        }
    }

    private double? _hFov;
    [Degrees]
    [Undoable("Change Field of View")]
    [Category("View"), Description("Horizontal field of view in degrees (overrides tour default)")]
    public double? HFov { get => _hFov; set { _hFov = value; OnPropertyChanged(); } }

    // Get-only: the tree, the canvas and the undo tracker subscribe to this instance,
    // so it must never be swapped for another collection.
    [Browsable(false)]
    public ObservableCollection<MarkerBase> Markers { get; } = [];
}
