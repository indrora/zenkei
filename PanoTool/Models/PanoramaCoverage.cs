namespace Zenkei.Models;

/// <summary>
/// How much of the sphere a scene's image covers, in degrees: all the way round and
/// from straight up to straight down for a full panorama, less for a partial one.
/// These are the viewer's <c>haov</c>, <c>vaov</c> and <c>vOffset</c> settings with
/// their defaults filled in, so the values are always usable for arithmetic.
/// </summary>
/// <param name="Haov">Horizontal coverage, 1…360.</param>
/// <param name="Vaov">Vertical coverage, 1…180.</param>
/// <param name="VOffset">Pitch of the image's centre line, −90…90 (0 = the horizon).</param>
public readonly record struct PanoramaCoverage(double Haov, double Vaov, double VOffset)
{
    /// <summary>A complete 360° × 180° panorama.</summary>
    public static readonly PanoramaCoverage Full = new(360, 180, 0);

    /// <summary>How far an image's width:height may be from 2:1 and still count as a full panorama.</summary>
    public const double AspectTolerance = 0.02;

    /// <summary>True when the image wraps the whole sphere.</summary>
    public bool IsFull => Haov >= 360 && Vaov >= 180;

    /// <summary>
    /// The coverage in effect for <paramref name="scene"/>: its own settings, else the
    /// tour's <paramref name="defaults"/>, else a full panorama.  Out-of-range values
    /// are clamped rather than trusted.
    /// </summary>
    public static PanoramaCoverage For(Scene scene, TourDefaults? defaults)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new PanoramaCoverage(
            Clamp(scene.Haov    ?? defaults?.Haov    ?? 360, 1, 360),
            Clamp(scene.Vaov    ?? defaults?.Vaov    ?? 180, 1, 180),
            Clamp(scene.VOffset ?? defaults?.VOffset ?? 0, -90, 90));
    }

    /// <summary>True when the scene or the tour says anything about coverage at all.</summary>
    public static bool IsSetFor(Scene scene, TourDefaults? defaults)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.Haov != null || scene.Vaov != null || defaults?.Haov != null || defaults?.Vaov != null;
    }

    /// <summary>
    /// True when an image of this size has the 2:1 shape of a full equirectangular
    /// panorama (within <see cref="AspectTolerance"/>).  Unknown sizes count as full:
    /// there is nothing to warn about.
    /// </summary>
    public static bool LooksFull(int width, int height)
    {
        if (width <= 0 || height <= 0) return true;
        return Math.Abs((double)width / height - 2.0) <= AspectTolerance;
    }

    /// <summary>
    /// A first guess at the coverage of an image that is not 2:1: a wide image is taken
    /// to go all the way round with its top and bottom missing, a tall one to reach from
    /// straight up to straight down without going all the way round.  Only a guess — the
    /// image itself cannot say.
    /// </summary>
    public static PanoramaCoverage Suggest(int width, int height)
    {
        if (LooksFull(width, height)) return Full;
        var ratio = (double)width / height;
        return ratio > 2.0
            ? new PanoramaCoverage(360, Clamp(Math.Round(360.0 / ratio), 1, 180), 0)
            : new PanoramaCoverage(Clamp(Math.Round(180.0 * ratio), 1, 360), 180, 0);
    }

    /// <summary>
    /// How well this coverage matches an image's shape: true when width:height is
    /// within 5% of Haov:Vaov, so the picture will not look stretched.
    /// </summary>
    public bool Fits(int width, int height)
    {
        if (width <= 0 || height <= 0 || Vaov <= 0) return true;
        var image    = (double)width / height;
        var coverage = Haov / Vaov;
        return Math.Abs(image - coverage) <= 0.05 * coverage;
    }

    // ── Where a direction falls on the image ──────────────────────────────────
    // The image spans yaw −Haov/2…Haov/2 left to right and pitch VOffset+Vaov/2 …
    // VOffset−Vaov/2 top to bottom (viewer degrees: yaw 0 = image centre, pitch 0 = the
    // horizon, 90 = straight up).  Positions are fractions of the image, 0…1 inside it.

    /// <summary>
    /// The point on the image showing the direction (<paramref name="yaw"/>,
    /// <paramref name="pitch"/>), as fractions of its width and height.  Outside 0…1
    /// when a partial image does not show that direction.
    /// </summary>
    public (double X, double Y) ToImage(double yaw, double pitch) =>
        (yaw / Haov + 0.5, (VOffset + Vaov / 2.0 - pitch) / Vaov);

    /// <summary>The direction shown at the image position (<paramref name="x"/>, <paramref name="y"/>), given as fractions.</summary>
    public (double Yaw, double Pitch) FromImage(double x, double y) =>
        ((x - 0.5) * Haov, VOffset + Vaov / 2.0 - y * Vaov);

    /// <summary>The names of the scene / tour properties a coverage is built from.</summary>
    public static bool DependsOn(string? propertyName) => propertyName is null
        or nameof(IViewerSettings.Haov) or nameof(IViewerSettings.Vaov) or nameof(IViewerSettings.VOffset);

    private static double Clamp(double value, double min, double max) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : max;
}
