using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using EnumDisplayNameAttribute = PropertyModels.ComponentModel.EnumDisplayNameAttribute;
using Zenkei.Editing;
using Zenkei.PropertyGrid; // [Unit], [HexColor]

namespace Zenkei.Models;

/// <summary>How the mouse wheel zooms the tour.</summary>
public enum MouseZoomMode
{
    // EnumDisplayName is what the property grid's drop-down shows.
    [EnumDisplayName(nameof(S.Enum_MouseZoomMode_Default))] Default,
    [EnumDisplayName(nameof(S.Enum_MouseZoomMode_On))] On,
    [EnumDisplayName(nameof(S.Enum_MouseZoomMode_Off))] Off,
    [EnumDisplayName(nameof(S.Enum_MouseZoomMode_FullScreenOnly))] FullScreenOnly,
}

/// <summary>
/// Settings for the viewer as a whole — which controls it shows and how it responds to
/// the mouse, keyboard and touch.  Unlike <see cref="TourDefaults"/> these are not
/// something a scene overrides; they are edited on the "Viewer" tab of Project Settings.
///
/// Everything is optional: null (or <see cref="MouseZoomMode.Default"/>) leaves the
/// viewer's built-in behaviour alone, and nothing is written to the project file or the
/// exported tour for it.  <see cref="ViewerBuiltIns"/> says what that behaviour is.
/// </summary>
public class TourViewerOptions : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    // ── Controls ───────────────────────────────────────────────────────────────

    private bool? _showControls;
    [Undoable(nameof(S.Undo_ChangeViewerControls), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_ShowControls))]
    [LocalizedCategory(nameof(S.Category_Controls)), LocalizedDescription(nameof(S.Desc_ShowTheViewersOnScreenButtonsAt))]
    public bool? ShowControls { get => _showControls; set { _showControls = value; Notify(); } }

    private bool? _showZoomCtrl;
    [Undoable(nameof(S.Undo_ChangeViewerControls), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_ZoomButtons))]
    [LocalizedCategory(nameof(S.Category_Controls)), LocalizedDescription(nameof(S.Desc_ShowTheAndZoomButtons))]
    public bool? ShowZoomCtrl { get => _showZoomCtrl; set { _showZoomCtrl = value; Notify(); } }

    private bool? _showFullscreenCtrl;
    [Undoable(nameof(S.Undo_ChangeViewerControls), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_FullScreenButton))]
    [LocalizedCategory(nameof(S.Category_Controls)), LocalizedDescription(nameof(S.Desc_ShowTheFullScreenButton))]
    public bool? ShowFullscreenCtrl { get => _showFullscreenCtrl; set { _showFullscreenCtrl = value; Notify(); } }

    // ── Mouse, keyboard and touch ──────────────────────────────────────────────

    private bool? _draggable;
    [Undoable(nameof(S.Undo_ChangeViewerInteraction), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_DragToLookAround))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_LetVisitorsTurnTheViewByDragging))]
    public bool? Draggable { get => _draggable; set { _draggable = value; Notify(); } }

    private MouseZoomMode _mouseZoom = MouseZoomMode.Default;
    [Undoable(nameof(S.Undo_ChangeViewerInteraction), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_MouseWheelZoom))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_WhetherTheMouseWheelZoomsOnlyIn))]
    public MouseZoomMode MouseZoom { get => _mouseZoom; set { _mouseZoom = value; Notify(); } }

    private bool? _doubleClickZoom;
    [Undoable(nameof(S.Undo_ChangeViewerInteraction), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_DoubleClickZoom))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_ZoomInWhenThePanoramaIsDouble))]
    public bool? DoubleClickZoom { get => _doubleClickZoom; set { _doubleClickZoom = value; Notify(); } }

    private bool? _keyboardZoom;
    [Undoable(nameof(S.Undo_ChangeViewerInteraction), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_KeyboardZoom))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_ZoomWithTheAndKeys))]
    public bool? KeyboardZoom { get => _keyboardZoom; set { _keyboardZoom = value; Notify(); } }

    // The viewer's own option is the negative ("disableKeyboardCtrl"); a positive
    // check box reads better, so it is turned round here and back again on the way out.
    private bool? _keyboardControl;
    [Undoable(nameof(S.Undo_ChangeViewerInteraction), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_KeyboardControl))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_TurnAndZoomTheViewWithThe))]
    public bool? KeyboardControl { get => _keyboardControl; set { _keyboardControl = value; Notify(); } }

    private bool? _orientationOnByDefault;
    [Undoable(nameof(S.Undo_ChangeViewerInteraction), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_StartWithDeviceOrientation))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_OnPhonesAndTabletsStartByFollowing))]
    public bool? OrientationOnByDefault { get => _orientationOnByDefault; set { _orientationOnByDefault = value; Notify(); } }

    private double? _friction;
    [Unit(""), Range(0.0, 1.0)]
    [Undoable(nameof(S.Undo_ChangeViewerInteraction))]
    [LocalizedDisplayName(nameof(S.Prop_DragFriction))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_HowQuicklyTheViewStopsAfterA))]
    public double? Friction { get => _friction; set { _friction = value; Notify(); } }

    private double? _touchPanSpeedCoeffFactor;
    [Unit("×"), Range(0.1, 10.0)]
    [Undoable(nameof(S.Undo_ChangeViewerInteraction))]
    [LocalizedDisplayName(nameof(S.Prop_TouchPanSpeed))]
    [LocalizedCategory(nameof(S.Category_Interaction)), LocalizedDescription(nameof(S.Desc_HowFarTheViewTurnsForA))]
    public double? TouchPanSpeedCoeffFactor { get => _touchPanSpeedCoeffFactor; set { _touchPanSpeedCoeffFactor = value; Notify(); } }

    // ── Transitions ────────────────────────────────────────────────────────────

    private double? _sceneFadeDuration;
    [Unit("ms"), Range(0.0, 10_000.0)]
    [Undoable(nameof(S.Undo_ChangeViewerTransitions))]
    [LocalizedDisplayName(nameof(S.Prop_SceneFade))]
    [LocalizedCategory(nameof(S.Category_Transitions)), LocalizedDescription(nameof(S.Desc_HowLongOneSceneTakesToFade))]
    public double? SceneFadeDuration { get => _sceneFadeDuration; set { _sceneFadeDuration = value; Notify(); } }

    private double? _autoRotateStopDelay;
    [Unit("ms"), Range(0.0, 3_600_000.0)]
    [Undoable(nameof(S.Undo_ChangeViewerTransitions))]
    [LocalizedDisplayName(nameof(S.Prop_StopAutoRotateAfter))]
    [LocalizedCategory(nameof(S.Category_Transitions)), LocalizedDescription(nameof(S.Desc_StopTurningByItselfThisLongAfter))]
    public double? AutoRotateStopDelay { get => _autoRotateStopDelay; set { _autoRotateStopDelay = value; Notify(); } }

    // ── Background ─────────────────────────────────────────────────────────────

    private string? _backgroundColor;
    /// <summary>"#RRGGBB", or null for the viewer's black.  Always stored normalised.</summary>
    [HexColor]
    [Undoable(nameof(S.Undo_ChangeViewerBackground))]
    [LocalizedDisplayName(nameof(S.Prop_BackgroundColour))]
    [LocalizedCategory(nameof(S.Category_Background)), LocalizedDescription(nameof(S.Desc_ColourShownWhereAPartialPanoramaHas))]
    public string? BackgroundColor
    {
        get => _backgroundColor;
        set { _backgroundColor = NormalizeColor(value); Notify(); }
    }

    private bool? _avoidShowingBackground;
    [Undoable(nameof(S.Undo_ChangeViewerBackground), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_KeepBackgroundOutOfView))]
    [LocalizedCategory(nameof(S.Category_Background)), LocalizedDescription(nameof(S.Desc_StopAPartialPanoramasViewAtThe))]
    public bool? AvoidShowingBackground { get => _avoidShowingBackground; set { _avoidShowingBackground = value; Notify(); } }

    // ── Advanced ───────────────────────────────────────────────────────────────

    private bool? _hotSpotDebug;
    [Undoable(nameof(S.Undo_ChangeViewerDebugging), Coalesce = false)]
    [LocalizedDisplayName(nameof(S.Prop_LogClickedPositions))]
    [LocalizedCategory(nameof(S.Category_Advanced)), LocalizedDescription(nameof(S.Desc_WriteTheYawAndPitchOfEvery))]
    public bool? HotSpotDebug { get => _hotSpotDebug; set { _hotSpotDebug = value; Notify(); } }

    // ── Tables: one place that knows the viewer's names ────────────────────────

    /// <summary>
    /// Yes/no options: the viewer's key, accessors, and whether the viewer's option is
    /// the opposite of ours (see <see cref="KeyboardControl"/>).
    /// </summary>
    public static readonly (string Key, Func<TourViewerOptions, bool?> Get, Action<TourViewerOptions, bool?> Set, bool Inverted)[] Flags =
    [
        ("showControls",           o => o.ShowControls,           (o, v) => o.ShowControls = v,           false),
        ("showZoomCtrl",           o => o.ShowZoomCtrl,           (o, v) => o.ShowZoomCtrl = v,           false),
        ("showFullscreenCtrl",     o => o.ShowFullscreenCtrl,     (o, v) => o.ShowFullscreenCtrl = v,     false),
        ("draggable",              o => o.Draggable,              (o, v) => o.Draggable = v,              false),
        ("doubleClickZoom",        o => o.DoubleClickZoom,        (o, v) => o.DoubleClickZoom = v,        false),
        ("keyboardZoom",           o => o.KeyboardZoom,           (o, v) => o.KeyboardZoom = v,           false),
        ("disableKeyboardCtrl",    o => o.KeyboardControl,        (o, v) => o.KeyboardControl = v,        true),
        ("orientationOnByDefault", o => o.OrientationOnByDefault, (o, v) => o.OrientationOnByDefault = v, false),
        ("avoidShowingBackground", o => o.AvoidShowingBackground, (o, v) => o.AvoidShowingBackground = v, false),
        ("hotSpotDebug",           o => o.HotSpotDebug,           (o, v) => o.HotSpotDebug = v,           false),
    ];

    /// <summary>Numeric options: the viewer's key and accessors.</summary>
    public static readonly (string Key, Func<TourViewerOptions, double?> Get, Action<TourViewerOptions, double?> Set)[] Numbers =
    [
        ("friction",                 o => o.Friction,                 (o, v) => o.Friction = v),
        ("touchPanSpeedCoeffFactor", o => o.TouchPanSpeedCoeffFactor, (o, v) => o.TouchPanSpeedCoeffFactor = v),
        ("sceneFadeDuration",        o => o.SceneFadeDuration,        (o, v) => o.SceneFadeDuration = v),
        ("autoRotateStopDelay",      o => o.AutoRotateStopDelay,      (o, v) => o.AutoRotateStopDelay = v),
    ];

    /// <summary>True when nothing is set, so there is nothing to write.</summary>
    [Browsable(false)]
    public bool IsEmpty =>
        MouseZoom == MouseZoomMode.Default && BackgroundColor == null
        && Flags.All(f => f.Get(this) == null) && Numbers.All(n => n.Get(this) == null);

    // ── Colour ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// "#RRGGBB" in upper case for anything that reads as a colour — "#rgb", "rrggbb",
    /// with or without the hash — and null for empty or unreadable text.
    /// </summary>
    public static string? NormalizeColor(string? text)
    {
        var s = text?.Trim().TrimStart('#');
        if (string.IsNullOrEmpty(s)) return null;
        if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
        if (s.Length != 6 || !s.All(Uri.IsHexDigit)) return null;
        return "#" + s.ToUpperInvariant();
    }

    /// <summary>The colour as the viewer wants it: red, green and blue from 0 to 1; null when unset.</summary>
    [Browsable(false)]
    public (double R, double G, double B)? BackgroundRgb
    {
        get
        {
            if (NormalizeColor(_backgroundColor) is not { } hex) return null;
            double Part(int at) => int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return (Part(1), Part(3), Part(5));
        }
    }

    // ── Copying (Project Settings edits a working copy) ───────────────────────

    /// <summary>An independent copy with the same values and no subscribers.</summary>
    public TourViewerOptions Clone()
    {
        var copy = new TourViewerOptions();
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>
    /// Takes every value from <paramref name="other"/>.  Only what actually differs is
    /// assigned, so nothing is notified (or recorded for undo) needlessly.
    /// </summary>
    public void CopyFrom(TourViewerOptions other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(other, this)) return;

        foreach (var flag in Flags)
            if (flag.Get(this) != flag.Get(other)) flag.Set(this, flag.Get(other));
        foreach (var number in Numbers)
            if (!Nullable.Equals(number.Get(this), number.Get(other))) number.Set(this, number.Get(other));
        if (MouseZoom != other.MouseZoom)             MouseZoom       = other.MouseZoom;
        if (BackgroundColor != other.BackgroundColor) BackgroundColor = other.BackgroundColor;
    }
}

/// <summary>
/// What the viewer does when a setting is left alone (Pannellum 2.5's own defaults, and
/// the one this editor adds: a one-second scene fade).  Shown as the placeholder of an
/// unset setting, so "default" is a value rather than a mystery.
/// </summary>
public static class ViewerBuiltIns
{
    /// <summary>Scene fade the exporter writes when the project does not set one.</summary>
    public const double SceneFadeDuration = 1000;

    /// <summary>The built-in value of the setting called <paramref name="propertyName"/>, or null when there is none to show.</summary>
    public static object? Get(string? propertyName) => propertyName switch
    {
        // Per-scene settings and their tour defaults
        nameof(IViewerSettings.MinHFov)      => 50.0,
        nameof(IViewerSettings.MaxHFov)      => 120.0,
        nameof(IViewerSettings.MinYaw)       => -180.0,
        nameof(IViewerSettings.MaxYaw)       => 180.0,
        nameof(IViewerSettings.MinPitch)     => -90.0,
        nameof(IViewerSettings.MaxPitch)     => 90.0,
        nameof(IViewerSettings.NorthOffset)  => 0.0,
        nameof(IViewerSettings.HorizonPitch) => 0.0,
        nameof(IViewerSettings.HorizonRoll)  => 0.0,
        nameof(IViewerSettings.Haov)         => 360.0,
        nameof(IViewerSettings.Vaov)         => 180.0,
        nameof(IViewerSettings.VOffset)      => 0.0,
        // (auto-rotate has no number to show: unset means it does not rotate)

        // Whole-viewer options
        nameof(TourViewerOptions.ShowControls)             => true,
        nameof(TourViewerOptions.ShowZoomCtrl)             => true,
        nameof(TourViewerOptions.ShowFullscreenCtrl)       => true,
        nameof(TourViewerOptions.Draggable)                => true,
        nameof(TourViewerOptions.DoubleClickZoom)          => true,
        nameof(TourViewerOptions.KeyboardZoom)             => true,
        nameof(TourViewerOptions.KeyboardControl)          => true,
        nameof(TourViewerOptions.OrientationOnByDefault)   => false,
        nameof(TourViewerOptions.AvoidShowingBackground)   => false,
        nameof(TourViewerOptions.HotSpotDebug)             => false,
        nameof(TourViewerOptions.Friction)                 => 0.15,
        nameof(TourViewerOptions.TouchPanSpeedCoeffFactor) => 1.0,
        nameof(TourViewerOptions.SceneFadeDuration)        => SceneFadeDuration,
        nameof(TourViewerOptions.BackgroundColor)          => "#000000",
        _ => null,
    };
}
