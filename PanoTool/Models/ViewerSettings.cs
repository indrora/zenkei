namespace Zenkei.Models;

/// <summary>
/// The optional numeric viewer settings (Pannellum's own options) that can be set for
/// the whole tour (<see cref="TourDefaults"/>) and overridden per <see cref="Scene"/>.
///
/// Null always means "not set here": a scene then uses the tour's value, and the tour
/// leaves it to the viewer's built-in default.  Angles are in the viewer's convention:
/// yaw −180…180 (0 = image centre), pitch −90 (down) … 90 (up).
/// </summary>
public interface IViewerSettings
{
    double? MinHFov { get; set; }
    double? MaxHFov { get; set; }
    double? MinYaw { get; set; }
    double? MaxYaw { get; set; }
    double? MinPitch { get; set; }
    double? MaxPitch { get; set; }
    double? AutoRotate { get; set; }
    double? AutoRotateInactivityDelay { get; set; }
    double? NorthOffset { get; set; }
    double? HorizonPitch { get; set; }
    double? HorizonRoll { get; set; }

    // Partial panoramas: how much of the sphere the image covers (see PanoramaCoverage).
    double? Haov { get; set; }
    double? Vaov { get; set; }
    double? VOffset { get; set; }
}
