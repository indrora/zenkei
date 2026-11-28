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
    [Undoable(nameof(S.Undo_ChangeDefaultFieldOfView))]
    [LocalizedDisplayName(nameof(S.Prop_FieldOfView))]
    [LocalizedCategory(nameof(S.Category_View)), LocalizedDescription(nameof(S.Desc_HorizontalFieldOfViewScenesOpenWith))]
    public double HFov
    {
        get => _hFov;
        set { _hFov = value; Notify(); }
    }

    private MarkerIconTheme _markerTheme = MarkerIconTheme.Fluent;
    /// <summary>Icon set the built-in marker icons are drawn with, in the editor and the exported tour.</summary>
    [Browsable(false)] // has its own control in Project Settings
    [Undoable(nameof(S.Undo_ChangeMarkerTheme), Coalesce = false)]
    public MarkerIconTheme MarkerTheme
    {
        get => _markerTheme;
        set { _markerTheme = value; Notify(); }
    }

    private string? _firstScene;
    /// <summary>Scene ID shown first when the tour loads; null = use the first scene in document order.</summary>
    [Browsable(false)] // has its own control in Project Settings
    [Undoable(nameof(S.Undo_ChangeFirstScene), Coalesce = false)]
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
    [Undoable(nameof(S.Undo_ChangeDefaultZoomLimit))]
    [LocalizedDisplayName(nameof(S.Prop_NarrowestView))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_SmallestFieldOfViewVisitorsCanZoom))]
    public double? MinHFov { get => _minHFov; set { _minHFov = value; Notify(); } }

    private double? _maxHFov;
    [Degrees, Range(1.0, 170.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultZoomLimit))]
    [LocalizedDisplayName(nameof(S.Prop_WidestView))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_LargestFieldOfViewVisitorsCanZoom))]
    public double? MaxHFov { get => _maxHFov; set { _maxHFov = value; Notify(); } }

    private double? _minYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_LeftmostYaw))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarLeftVisitorsCanTurnEmpty))]
    public double? MinYaw { get => _minYaw; set { _minYaw = value; Notify(); } }

    private double? _maxYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_RightmostYaw))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarRightVisitorsCanTurnEmpty))]
    public double? MaxYaw { get => _maxYaw; set { _maxYaw = value; Notify(); } }

    private double? _minPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_LowestPitch))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarDownVisitorsCanLook90))]
    public double? MinPitch { get => _minPitch; set { _minPitch = value; Notify(); } }

    private double? _maxPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_HighestPitch))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarUpVisitorsCanLook90))]
    public double? MaxPitch { get => _maxPitch; set { _maxPitch = value; Notify(); } }

    private double? _autoRotate;
    [Unit("°/s"), Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultAutoRotate))]
    [LocalizedDisplayName(nameof(S.Prop_AutoRotateSpeed))]
    [LocalizedCategory(nameof(S.Category_Motion)), LocalizedDescription(nameof(S.Desc_TurnsTheViewByItselfAtThis))]
    public double? AutoRotate { get => _autoRotate; set { _autoRotate = value; Notify(); } }

    private double? _autoRotateInactivityDelay;
    [Unit("ms"), Range(0.0, 3_600_000.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultAutoRotate))]
    [LocalizedDisplayName(nameof(S.Prop_ResumeAfter))]
    [LocalizedCategory(nameof(S.Category_Motion)), LocalizedDescription(nameof(S.Desc_StartRotatingAgainThisLongAfterThe))]
    public double? AutoRotateInactivityDelay
    {
        get => _autoRotateInactivityDelay;
        set { _autoRotateInactivityDelay = value; Notify(); }
    }

    private bool _compass;
    [Undoable(nameof(S.Undo_ChangeDefaultCompass), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_ShowCompass))]
    [LocalizedCategory(nameof(S.Category_Compass)), LocalizedDescription(nameof(S.Desc_ShowACompassInTheViewerUnless))]
    public bool Compass { get => _compass; set { _compass = value; Notify(); } }

    private double? _northOffset;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultCompass))]
    [LocalizedDisplayName(nameof(S.Prop_NorthOffset))]
    [LocalizedCategory(nameof(S.Category_Compass)), LocalizedDescription(nameof(S.Desc_YawOfTheImageCentreMeasuredFrom2))]
    public double? NorthOffset { get => _northOffset; set { _northOffset = value; Notify(); } }

    private double? _horizonPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultHorizonCorrection))]
    [LocalizedDisplayName(nameof(S.Prop_HorizonPitch))]
    [LocalizedCategory(nameof(S.Category_Horizon)), LocalizedDescription(nameof(S.Desc_CorrectsPanoramasWhoseHorizonIsTiltedForwards))]
    public double? HorizonPitch { get => _horizonPitch; set { _horizonPitch = value; Notify(); } }

    private double? _horizonRoll;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultHorizonCorrection))]
    [LocalizedDisplayName(nameof(S.Prop_HorizonRoll))]
    [LocalizedCategory(nameof(S.Category_Horizon)), LocalizedDescription(nameof(S.Desc_CorrectsPanoramasWhoseHorizonIsRolledTo))]
    public double? HorizonRoll { get => _horizonRoll; set { _horizonRoll = value; Notify(); } }

    // ── Partial panoramas ──────────────────────────────────────────────────────
    // An image that is not a full 360° × 180° panorama needs to say how much it covers,
    // or it is stretched over the whole sphere.  See PanoramaCoverage.

    private double? _haov;
    [Degrees, Range(1.0, 360.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultPanoramaCoverage))]
    [LocalizedDisplayName(nameof(S.Prop_HorizontalCoverage))]
    [LocalizedCategory(nameof(S.Category_PanoramaCoverage)), LocalizedDescription(nameof(S.Desc_HowManyDegreesTheToursImagesSpan))]
    public double? Haov { get => _haov; set { _haov = value; Notify(); } }

    private double? _vaov;
    [Degrees, Range(1.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultPanoramaCoverage))]
    [LocalizedDisplayName(nameof(S.Prop_VerticalCoverage))]
    [LocalizedCategory(nameof(S.Category_PanoramaCoverage)), LocalizedDescription(nameof(S.Desc_HowManyDegreesTheToursImagesSpan2))]
    public double? Vaov { get => _vaov; set { _vaov = value; Notify(); } }

    private double? _vOffset;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeDefaultPanoramaCoverage))]
    [LocalizedDisplayName(nameof(S.Prop_VerticalOffset))]
    [LocalizedCategory(nameof(S.Category_PanoramaCoverage)), LocalizedDescription(nameof(S.Desc_PitchOfTheImagesCentreLineWhen))]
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
