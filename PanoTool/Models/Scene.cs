using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using Zenkei.Editing;
using Zenkei.Models.Markers;
using Zenkei.PropertyGrid; // [Degrees], [Multiline], [SceneImage]
using Zenkei.Storage;

namespace Zenkei.Models;

public class Scene : INotifyPropertyChanged, IViewerSettings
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
    [DisplayName("Field of View")]
    [Category("View"), Description("Horizontal field of view this scene opens with; empty to use the tour's default")]
    public double? HFov { get => _hFov; set { _hFov = value; OnPropertyChanged(); } }

    // ── Viewer behaviour (Pannellum per-scene settings) ────────────────────────
    // All optional: null means "not set for this scene" — the tour's default of the
    // same name (TourDefaults) applies, and failing that the viewer's own.  Nothing is
    // written to the project file or the exported tour for an unset value.  Angles are
    // in the viewer's own convention: yaw −180…180 (0 = image centre), pitch −90 (down)
    // … 90 (up).

    private string? _author;
    [Undoable("Edit Scene Author")]
    [Category("Scene"), Description("Credit shown with the scene title in the tour (e.g. the photographer)")]
    public string? Author { get => _author; set { _author = value; OnPropertyChanged(); } }

    private double? _minHFov;
    [Degrees, Range(1.0, 170.0)]
    [Undoable("Change Zoom Limit")]
    [DisplayName("Narrowest View")]
    [Category("View Limits"), Description("Smallest field of view visitors can zoom in to (viewer default: 50°)")]
    public double? MinHFov { get => _minHFov; set { _minHFov = value; OnPropertyChanged(); } }

    private double? _maxHFov;
    [Degrees, Range(1.0, 170.0)]
    [Undoable("Change Zoom Limit")]
    [DisplayName("Widest View")]
    [Category("View Limits"), Description("Largest field of view visitors can zoom out to (viewer default: 120°)")]
    public double? MaxHFov { get => _maxHFov; set { _maxHFov = value; OnPropertyChanged(); } }

    private double? _minYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Look Limit")]
    [DisplayName("Leftmost Yaw")]
    [Category("View Limits"), Description("How far left visitors can turn; empty for a full circle")]
    public double? MinYaw { get => _minYaw; set { _minYaw = value; OnPropertyChanged(); } }

    private double? _maxYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Look Limit")]
    [DisplayName("Rightmost Yaw")]
    [Category("View Limits"), Description("How far right visitors can turn; empty for a full circle")]
    public double? MaxYaw { get => _maxYaw; set { _maxYaw = value; OnPropertyChanged(); } }

    private double? _minPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Look Limit")]
    [DisplayName("Lowest Pitch")]
    [Category("View Limits"), Description("How far down visitors can look (−90° is straight down)")]
    public double? MinPitch { get => _minPitch; set { _minPitch = value; OnPropertyChanged(); } }

    private double? _maxPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Look Limit")]
    [DisplayName("Highest Pitch")]
    [Category("View Limits"), Description("How far up visitors can look (90° is straight up)")]
    public double? MaxPitch { get => _maxPitch; set { _maxPitch = value; OnPropertyChanged(); } }

    private double? _autoRotate;
    [Unit("°/s"), Range(-90.0, 90.0)]
    [Undoable("Change Auto-Rotate")]
    [DisplayName("Auto-Rotate Speed")]
    [Category("Motion"), Description("Turns the view by itself at this speed; positive turns left, negative right, empty for off")]
    public double? AutoRotate { get => _autoRotate; set { _autoRotate = value; OnPropertyChanged(); } }

    private double? _autoRotateInactivityDelay;
    [Unit("ms"), Range(0.0, 3_600_000.0)]
    [Undoable("Change Auto-Rotate")]
    [DisplayName("Resume After")]
    [Category("Motion"), Description("Start rotating again this long after the visitor stops interacting; empty = never resume")]
    public double? AutoRotateInactivityDelay
    {
        get => _autoRotateInactivityDelay;
        set { _autoRotateInactivityDelay = value; OnPropertyChanged(); }
    }

    // Three states: null follows the tour's default, true / false override it.
    private bool? _compass;
    [Undoable("Change Compass", Coalesce = false)]
    [DisplayName("Show Compass")]
    [Category("Compass"), Description("Show a compass in the viewer; reset to follow the tour's default")]
    public bool? Compass { get => _compass; set { _compass = value; OnPropertyChanged(); } }

    private double? _northOffset;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Compass")]
    [DisplayName("North Offset")]
    [Category("Compass"), Description("Yaw of the image centre measured from north, so the compass points the right way")]
    public double? NorthOffset { get => _northOffset; set { _northOffset = value; OnPropertyChanged(); } }

    private double? _horizonPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Horizon Correction")]
    [DisplayName("Horizon Pitch")]
    [Category("Horizon"), Description("Corrects a panorama whose horizon is tilted forwards or backwards")]
    public double? HorizonPitch { get => _horizonPitch; set { _horizonPitch = value; OnPropertyChanged(); } }

    private double? _horizonRoll;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Horizon Correction")]
    [DisplayName("Horizon Roll")]
    [Category("Horizon"), Description("Corrects a panorama whose horizon is rolled to one side")]
    public double? HorizonRoll { get => _horizonRoll; set { _horizonRoll = value; OnPropertyChanged(); } }

    // ── Partial panoramas ──────────────────────────────────────────────────────
    // An image that is not a full 360° × 180° panorama needs to say how much it covers,
    // or it is stretched over the whole sphere.  See PanoramaCoverage.

    private double? _haov;
    [Degrees, Range(1.0, 360.0)]
    [Undoable("Change Panorama Coverage")]
    [DisplayName("Horizontal Coverage")]
    [Category("Panorama Coverage"), Description("How many degrees the image spans left to right; empty for a full circle (360°)")]
    public double? Haov { get => _haov; set { _haov = value; OnPropertyChanged(); } }

    private double? _vaov;
    [Degrees, Range(1.0, 180.0)]
    [Undoable("Change Panorama Coverage")]
    [DisplayName("Vertical Coverage")]
    [Category("Panorama Coverage"), Description("How many degrees the image spans top to bottom; empty for straight up to straight down (180°)")]
    public double? Vaov { get => _vaov; set { _vaov = value; OnPropertyChanged(); } }

    private double? _vOffset;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Panorama Coverage")]
    [DisplayName("Vertical Offset")]
    [Category("Panorama Coverage"), Description("Pitch of the image's centre line, for an image that is not centred on the horizon")]
    public double? VOffset { get => _vOffset; set { _vOffset = value; OnPropertyChanged(); } }

    // Get-only: the tree, the canvas and the undo tracker subscribe to this instance,
    // so it must never be swapped for another collection.
    [Browsable(false)]
    public ObservableCollection<MarkerBase> Markers { get; } = [];
}
