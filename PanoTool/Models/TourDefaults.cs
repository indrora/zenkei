using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using Zenkei.Editing;
using Zenkei.Icons;
using Zenkei.PropertyGrid; // [Degrees], [Unit]

namespace Zenkei.Models;

/// <summary>
/// Tour-wide settings.  The viewer settings here are the defaults every scene starts
/// from; a scene overrides one by setting its own property of the same name.
///
/// The attributes describe how Project Settings shows them in its property grid.
/// </summary>
public class TourDefaults : INotifyPropertyChanged, IViewerSettings
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private double _hFov = 120.0;
    [Degrees, Range(10.0, 170.0)]
    [Undoable("Change Default Field of View")]
    [DisplayName("Field of View")]
    [Category("View"), Description("Horizontal field of view scenes open with, unless a scene sets its own")]
    public double HFov
    {
        get => _hFov;
        set { _hFov = value; Notify(); }
    }

    private MarkerIconTheme _markerTheme = MarkerIconTheme.Fluent;
    /// <summary>Icon set the built-in marker icons are drawn with, in the editor and the exported tour.</summary>
    [Browsable(false)] // has its own control in Project Settings
    [Undoable("Change Marker Theme", Coalesce = false)]
    public MarkerIconTheme MarkerTheme
    {
        get => _markerTheme;
        set { _markerTheme = value; Notify(); }
    }

    private string? _firstScene;
    /// <summary>Scene ID shown first when the tour loads; null = use the first scene in document order.</summary>
    [Browsable(false)] // has its own control in Project Settings
    [Undoable("Change First Scene", Coalesce = false)]
    public string? FirstScene
    {
        get => _firstScene;
        set { _firstScene = value; Notify(); }
    }

    // ── Viewer defaults (Pannellum settings every scene inherits) ──────────────
    // Null / false leaves the viewer's own built-in default in charge, and nothing is
    // written to the project file or the exported tour.  Same names, units and ranges
    // as the per-scene overrides on Scene.

    private double? _minHFov;
    [Degrees, Range(1.0, 170.0)]
    [Undoable("Change Default Zoom Limit")]
    [DisplayName("Narrowest View")]
    [Category("View Limits"), Description("Smallest field of view visitors can zoom in to (viewer default: 50°)")]
    public double? MinHFov { get => _minHFov; set { _minHFov = value; Notify(); } }

    private double? _maxHFov;
    [Degrees, Range(1.0, 170.0)]
    [Undoable("Change Default Zoom Limit")]
    [DisplayName("Widest View")]
    [Category("View Limits"), Description("Largest field of view visitors can zoom out to (viewer default: 120°)")]
    public double? MaxHFov { get => _maxHFov; set { _maxHFov = value; Notify(); } }

    private double? _minYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Default Look Limit")]
    [DisplayName("Leftmost Yaw")]
    [Category("View Limits"), Description("How far left visitors can turn; empty for a full circle")]
    public double? MinYaw { get => _minYaw; set { _minYaw = value; Notify(); } }

    private double? _maxYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Default Look Limit")]
    [DisplayName("Rightmost Yaw")]
    [Category("View Limits"), Description("How far right visitors can turn; empty for a full circle")]
    public double? MaxYaw { get => _maxYaw; set { _maxYaw = value; Notify(); } }

    private double? _minPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Default Look Limit")]
    [DisplayName("Lowest Pitch")]
    [Category("View Limits"), Description("How far down visitors can look (−90° is straight down)")]
    public double? MinPitch { get => _minPitch; set { _minPitch = value; Notify(); } }

    private double? _maxPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Default Look Limit")]
    [DisplayName("Highest Pitch")]
    [Category("View Limits"), Description("How far up visitors can look (90° is straight up)")]
    public double? MaxPitch { get => _maxPitch; set { _maxPitch = value; Notify(); } }

    private double? _autoRotate;
    [Unit("°/s"), Range(-90.0, 90.0)]
    [Undoable("Change Default Auto-Rotate")]
    [DisplayName("Auto-Rotate Speed")]
    [Category("Motion"), Description("Turns the view by itself at this speed; positive turns left, negative right, empty for off")]
    public double? AutoRotate { get => _autoRotate; set { _autoRotate = value; Notify(); } }

    private double? _autoRotateInactivityDelay;
    [Unit("ms"), Range(0.0, 3_600_000.0)]
    [Undoable("Change Default Auto-Rotate")]
    [DisplayName("Resume After")]
    [Category("Motion"), Description("Start rotating again this long after the visitor stops interacting; empty = never resume")]
    public double? AutoRotateInactivityDelay
    {
        get => _autoRotateInactivityDelay;
        set { _autoRotateInactivityDelay = value; Notify(); }
    }

    private bool _compass;
    [Undoable("Change Default Compass", Coalesce = false)]
    [DisplayName("Show Compass")]
    [Category("Compass"), Description("Show a compass in the viewer, unless a scene says otherwise")]
    public bool Compass { get => _compass; set { _compass = value; Notify(); } }

    private double? _northOffset;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Default Compass")]
    [DisplayName("North Offset")]
    [Category("Compass"), Description("Yaw of the image centre measured from north, for tours whose panoramas all face the same way")]
    public double? NorthOffset { get => _northOffset; set { _northOffset = value; Notify(); } }

    private double? _horizonPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Default Horizon Correction")]
    [DisplayName("Horizon Pitch")]
    [Category("Horizon"), Description("Corrects panoramas whose horizon is tilted forwards or backwards")]
    public double? HorizonPitch { get => _horizonPitch; set { _horizonPitch = value; Notify(); } }

    private double? _horizonRoll;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable("Change Default Horizon Correction")]
    [DisplayName("Horizon Roll")]
    [Category("Horizon"), Description("Corrects panoramas whose horizon is rolled to one side")]
    public double? HorizonRoll { get => _horizonRoll; set { _horizonRoll = value; Notify(); } }

    // ── Partial panoramas ──────────────────────────────────────────────────────
    // An image that is not a full 360° × 180° panorama needs to say how much it covers,
    // or it is stretched over the whole sphere.  See PanoramaCoverage.

    private double? _haov;
    [Degrees, Range(1.0, 360.0)]
    [Undoable("Change Default Panorama Coverage")]
    [DisplayName("Horizontal Coverage")]
    [Category("Panorama Coverage"), Description("How many degrees the tour's images span left to right, when they are all partial panoramas of the same kind; empty for a full circle (360°)")]
    public double? Haov { get => _haov; set { _haov = value; Notify(); } }

    private double? _vaov;
    [Degrees, Range(1.0, 180.0)]
    [Undoable("Change Default Panorama Coverage")]
    [DisplayName("Vertical Coverage")]
    [Category("Panorama Coverage"), Description("How many degrees the tour's images span top to bottom; empty for straight up to straight down (180°)")]
    public double? Vaov { get => _vaov; set { _vaov = value; Notify(); } }

    private double? _vOffset;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable("Change Default Panorama Coverage")]
    [DisplayName("Vertical Offset")]
    [Category("Panorama Coverage"), Description("Pitch of the images' centre line, when they are not centred on the horizon")]
    public double? VOffset { get => _vOffset; set { _vOffset = value; Notify(); } }

    // ── Copying (Project Settings edits a working copy) ───────────────────────

    /// <summary>An independent copy with the same values and no subscribers.</summary>
    public TourDefaults Clone()
    {
        var copy = new TourDefaults();
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>
    /// Takes every value from <paramref name="other"/>.  Only properties that actually
    /// differ are assigned, so nothing is notified (or recorded for undo) needlessly.
    /// </summary>
    public void CopyFrom(TourDefaults other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(other, this)) return;

        if (!HFov.Equals(other.HFov))            HFov        = other.HFov;
        if (MarkerTheme != other.MarkerTheme)    MarkerTheme = other.MarkerTheme;
        if (FirstScene != other.FirstScene)      FirstScene  = other.FirstScene;
        if (Compass != other.Compass)            Compass     = other.Compass;
        foreach (var number in ViewerSettingTable.Numbers)
        {
            var theirs = number.Get(other);
            if (!Nullable.Equals(number.Get(this), theirs))
                number.Set(this, theirs);
        }
    }
}

/// <summary>
/// The numeric viewer settings as a table: file / Pannellum key, getter and setter.
/// One table drives reading, writing, exporting and copying, so a setting cannot be
/// saved but not loaded, or exist for scenes but not as a tour default.
/// </summary>
public static class ViewerSettingTable
{
    public static readonly (string Key, Func<IViewerSettings, double?> Get, Action<IViewerSettings, double?> Set)[] Numbers =
    [
        ("minHfov",                   s => s.MinHFov,                   (s, v) => s.MinHFov = v),
        ("maxHfov",                   s => s.MaxHFov,                   (s, v) => s.MaxHFov = v),
        ("minYaw",                    s => s.MinYaw,                    (s, v) => s.MinYaw = v),
        ("maxYaw",                    s => s.MaxYaw,                    (s, v) => s.MaxYaw = v),
        ("minPitch",                  s => s.MinPitch,                  (s, v) => s.MinPitch = v),
        ("maxPitch",                  s => s.MaxPitch,                  (s, v) => s.MaxPitch = v),
        ("autoRotate",                s => s.AutoRotate,                (s, v) => s.AutoRotate = v),
        ("autoRotateInactivityDelay", s => s.AutoRotateInactivityDelay, (s, v) => s.AutoRotateInactivityDelay = v),
        ("northOffset",               s => s.NorthOffset,               (s, v) => s.NorthOffset = v),
        ("horizonPitch",              s => s.HorizonPitch,              (s, v) => s.HorizonPitch = v),
        ("horizonRoll",               s => s.HorizonRoll,               (s, v) => s.HorizonRoll = v),
        ("haov",                      s => s.Haov,                      (s, v) => s.Haov = v),
        ("vaov",                      s => s.Vaov,                      (s, v) => s.Vaov = v),
        ("vOffset",                   s => s.VOffset,                   (s, v) => s.VOffset = v),
    ];
}
