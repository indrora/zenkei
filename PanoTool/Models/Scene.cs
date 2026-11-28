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
    [LocalizedCategory(nameof(S.Category_Scene)), ReadOnly(true), LocalizedDescription(nameof(S.Desc_SceneIDRightClickToRename))]
    [LocalizedDisplayName(nameof(S.Prop_Id))]
    public string Id
    {
        get => _id;
        set { _id = value; OnPropertyChanged(); }
    }

    private string _image = "";
    [SceneImage]
    [LocalizedCategory(nameof(S.Category_Scene)), LocalizedDescription(nameof(S.Desc_PanoramaImage))]
    [LocalizedDisplayName(nameof(S.Prop_Image))]
    public string Image { get => _image; set { _image = value; OnPropertyChanged(); } }

    // Runtime-only — injected by SceneListViewModel after load; never serialized.
    [Browsable(false)]
    public ZipProjectStore? RuntimeStore { get; set; }

    [Browsable(false)]
    public Func<Task>? RequestImageReplace { get; set; }

    private string _title = "";
    [Undoable(nameof(S.Undo_EditSceneTitle))]
    [LocalizedCategory(nameof(S.Category_Scene)), LocalizedDescription(nameof(S.Desc_DisplayNameForThisScene))]
    [LocalizedDisplayName(nameof(S.Prop_Title))]
    public string Title { get => _title; set { _title = value; OnPropertyChanged(); } }

    private string? _description;
    [Multiline]
    [Undoable(nameof(S.Undo_EditSceneDescription))]
    [LocalizedCategory(nameof(S.Category_Scene)), LocalizedDescription(nameof(S.Desc_OptionalDescriptionText))]
    [LocalizedDisplayName(nameof(S.Prop_Description))]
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
    [Undoable(nameof(S.Undo_MoveInitialView))]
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
    [LocalizedCategory(nameof(S.Category_View)), LocalizedDescription(nameof(S.Desc_InitialCameraDirectionDegrees))]
    [LocalizedDisplayName(nameof(S.Prop_InitialPosition))]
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
    [Undoable(nameof(S.Undo_ChangeFieldOfView))]
    [LocalizedDisplayName(nameof(S.Prop_FieldOfView))]
    [LocalizedCategory(nameof(S.Category_View)), LocalizedDescription(nameof(S.Desc_HorizontalFieldOfViewThisSceneOpens))]
    public double? HFov { get => _hFov; set { _hFov = value; OnPropertyChanged(); } }

    // ── Viewer behaviour (Pannellum per-scene settings) ────────────────────────
    // All optional: null means "not set for this scene" — the tour's default of the
    // same name (TourDefaults) applies, and failing that the viewer's own.  Nothing is
    // written to the project file or the exported tour for an unset value.  Angles are
    // in the viewer's own convention: yaw −180…180 (0 = image centre), pitch −90 (down)
    // … 90 (up).

    private string? _author;
    [Undoable(nameof(S.Undo_EditSceneAuthor))]
    [LocalizedCategory(nameof(S.Category_Scene)), LocalizedDescription(nameof(S.Desc_CreditShownWithTheSceneTitleIn))]
    [LocalizedDisplayName(nameof(S.Prop_Author))]
    public string? Author { get => _author; set { _author = value; OnPropertyChanged(); } }

    private double? _minHFov;
    [Degrees, Range(1.0, 170.0)]
    [Undoable(nameof(S.Undo_ChangeZoomLimit))]
    [LocalizedDisplayName(nameof(S.Prop_NarrowestView))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_SmallestFieldOfViewVisitorsCanZoom))]
    public double? MinHFov { get => _minHFov; set { _minHFov = value; OnPropertyChanged(); } }

    private double? _maxHFov;
    [Degrees, Range(1.0, 170.0)]
    [Undoable(nameof(S.Undo_ChangeZoomLimit))]
    [LocalizedDisplayName(nameof(S.Prop_WidestView))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_LargestFieldOfViewVisitorsCanZoom))]
    public double? MaxHFov { get => _maxHFov; set { _maxHFov = value; OnPropertyChanged(); } }

    private double? _minYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_LeftmostYaw))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarLeftVisitorsCanTurnEmpty))]
    public double? MinYaw { get => _minYaw; set { _minYaw = value; OnPropertyChanged(); } }

    private double? _maxYaw;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_RightmostYaw))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarRightVisitorsCanTurnEmpty))]
    public double? MaxYaw { get => _maxYaw; set { _maxYaw = value; OnPropertyChanged(); } }

    private double? _minPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_LowestPitch))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarDownVisitorsCanLook90))]
    public double? MinPitch { get => _minPitch; set { _minPitch = value; OnPropertyChanged(); } }

    private double? _maxPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeLookLimit))]
    [LocalizedDisplayName(nameof(S.Prop_HighestPitch))]
    [LocalizedCategory(nameof(S.Category_ViewLimits)), LocalizedDescription(nameof(S.Desc_HowFarUpVisitorsCanLook90))]
    public double? MaxPitch { get => _maxPitch; set { _maxPitch = value; OnPropertyChanged(); } }

    private double? _autoRotate;
    [Unit("°/s"), Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeAutoRotate))]
    [LocalizedDisplayName(nameof(S.Prop_AutoRotateSpeed))]
    [LocalizedCategory(nameof(S.Category_Motion)), LocalizedDescription(nameof(S.Desc_TurnsTheViewByItselfAtThis))]
    public double? AutoRotate { get => _autoRotate; set { _autoRotate = value; OnPropertyChanged(); } }

    private double? _autoRotateInactivityDelay;
    [Unit("ms"), Range(0.0, 3_600_000.0)]
    [Undoable(nameof(S.Undo_ChangeAutoRotate))]
    [LocalizedDisplayName(nameof(S.Prop_ResumeAfter))]
    [LocalizedCategory(nameof(S.Category_Motion)), LocalizedDescription(nameof(S.Desc_StartRotatingAgainThisLongAfterThe))]
    public double? AutoRotateInactivityDelay
    {
        get => _autoRotateInactivityDelay;
        set { _autoRotateInactivityDelay = value; OnPropertyChanged(); }
    }

    // Three states: null follows the tour's default, true / false override it.
    private bool? _compass;
    [Undoable(nameof(S.Undo_ChangeCompass), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_ShowCompass))]
    [LocalizedCategory(nameof(S.Category_Compass)), LocalizedDescription(nameof(S.Desc_ShowACompassInTheViewerReset))]
    public bool? Compass { get => _compass; set { _compass = value; OnPropertyChanged(); } }

    private double? _northOffset;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeCompass))]
    [LocalizedDisplayName(nameof(S.Prop_NorthOffset))]
    [LocalizedCategory(nameof(S.Category_Compass)), LocalizedDescription(nameof(S.Desc_YawOfTheImageCentreMeasuredFrom))]
    public double? NorthOffset { get => _northOffset; set { _northOffset = value; OnPropertyChanged(); } }

    private double? _horizonPitch;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangeHorizonCorrection))]
    [LocalizedDisplayName(nameof(S.Prop_HorizonPitch))]
    [LocalizedCategory(nameof(S.Category_Horizon)), LocalizedDescription(nameof(S.Desc_CorrectsAPanoramaWhoseHorizonIsTilted))]
    public double? HorizonPitch { get => _horizonPitch; set { _horizonPitch = value; OnPropertyChanged(); } }

    private double? _horizonRoll;
    [Degrees, Range(-180.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangeHorizonCorrection))]
    [LocalizedDisplayName(nameof(S.Prop_HorizonRoll))]
    [LocalizedCategory(nameof(S.Category_Horizon)), LocalizedDescription(nameof(S.Desc_CorrectsAPanoramaWhoseHorizonIsRolled))]
    public double? HorizonRoll { get => _horizonRoll; set { _horizonRoll = value; OnPropertyChanged(); } }

    // ── Partial panoramas ──────────────────────────────────────────────────────
    // An image that is not a full 360° × 180° panorama needs to say how much it covers,
    // or it is stretched over the whole sphere.  See PanoramaCoverage.

    private double? _haov;
    [Degrees, Range(1.0, 360.0)]
    [Undoable(nameof(S.Undo_ChangePanoramaCoverage))]
    [LocalizedDisplayName(nameof(S.Prop_HorizontalCoverage))]
    [LocalizedCategory(nameof(S.Category_PanoramaCoverage)), LocalizedDescription(nameof(S.Desc_HowManyDegreesTheImageSpansLeft))]
    public double? Haov { get => _haov; set { _haov = value; OnPropertyChanged(); } }

    private double? _vaov;
    [Degrees, Range(1.0, 180.0)]
    [Undoable(nameof(S.Undo_ChangePanoramaCoverage))]
    [LocalizedDisplayName(nameof(S.Prop_VerticalCoverage))]
    [LocalizedCategory(nameof(S.Category_PanoramaCoverage)), LocalizedDescription(nameof(S.Desc_HowManyDegreesTheImageSpansTop))]
    public double? Vaov { get => _vaov; set { _vaov = value; OnPropertyChanged(); } }

    private double? _vOffset;
    [Degrees, Range(-90.0, 90.0)]
    [Undoable(nameof(S.Undo_ChangePanoramaCoverage))]
    [LocalizedDisplayName(nameof(S.Prop_VerticalOffset))]
    [LocalizedCategory(nameof(S.Category_PanoramaCoverage)), LocalizedDescription(nameof(S.Desc_PitchOfTheImagesCentreLineFor))]
    public double? VOffset { get => _vOffset; set { _vOffset = value; OnPropertyChanged(); } }

    // Get-only: the tree, the canvas and the undo tracker subscribe to this instance,
    // so it must never be swapped for another collection.
    [Browsable(false)]
    public ObservableCollection<MarkerBase> Markers { get; } = [];
}
