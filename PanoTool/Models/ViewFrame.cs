namespace Zenkei.Models;

/// <summary>
/// What a visitor can see of a scene, for drawing over a panorama: how far the view
/// may turn and tilt, and how much of the image one screen shows.  Every value is the
/// one in effect (the scene's own, else the tour's default); null means no limit / not
/// applicable.  Degrees, in the viewer's convention (see <see cref="IViewerSettings"/>).
/// </summary>
/// <param name="HFov">Field of view of the opening view; null when the frame is not about the initial view.</param>
public readonly record struct ViewFrame(
    double? MinYaw, double? MaxYaw, double? MinPitch, double? MaxPitch,
    double? HFov = null, double? MinHFov = null, double? MaxHFov = null)
{
    /// <summary>Screens are assumed to be this wide for their height when drawing a field of view.</summary>
    public const double AssumedAspect = 16.0 / 9.0;

    /// <summary>True when there is nothing to draw.</summary>
    public bool IsEmpty =>
        MinYaw == null && MaxYaw == null && MinPitch == null && MaxPitch == null
        && HFov == null && MinHFov == null && MaxHFov == null;

    /// <summary>
    /// The limits in effect for <paramref name="scene"/>, falling back to the tour's
    /// <paramref name="defaults"/>.  With <paramref name="withFieldOfView"/>, also the
    /// opening field of view and the zoom limits.
    /// </summary>
    public static ViewFrame For(Scene scene, TourDefaults? defaults, bool withFieldOfView)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new ViewFrame(
            scene.MinYaw   ?? defaults?.MinYaw,
            scene.MaxYaw   ?? defaults?.MaxYaw,
            scene.MinPitch ?? defaults?.MinPitch,
            scene.MaxPitch ?? defaults?.MaxPitch);
        if (!withFieldOfView) return frame;

        return frame with
        {
            HFov    = scene.HFov    ?? defaults?.HFov,
            MinHFov = scene.MinHFov ?? defaults?.MinHFov,
            MaxHFov = scene.MaxHFov ?? defaults?.MaxHFov,
        };
    }

    /// <summary>
    /// Vertical field of view (degrees) that goes with a horizontal one on a screen of
    /// <see cref="AssumedAspect"/>.  The input is clamped to what a flat screen can show.
    /// </summary>
    public static double VerticalFov(double hfovDegrees)
    {
        var h = Math.Clamp(hfovDegrees, 1.0, 170.0) * Math.PI / 180.0;
        return 2.0 * Math.Atan(Math.Tan(h / 2.0) / AssumedAspect) * 180.0 / Math.PI;
    }

    /// <summary>
    /// The names of the <see cref="Scene"/> / <see cref="TourDefaults"/> properties a
    /// frame is built from, so views know when to redraw.
    /// </summary>
    public static bool DependsOn(string? propertyName) => propertyName is null
        or nameof(Scene.HFov)
        or nameof(IViewerSettings.MinHFov) or nameof(IViewerSettings.MaxHFov)
        or nameof(IViewerSettings.MinYaw)  or nameof(IViewerSettings.MaxYaw)
        or nameof(IViewerSettings.MinPitch) or nameof(IViewerSettings.MaxPitch);
}
