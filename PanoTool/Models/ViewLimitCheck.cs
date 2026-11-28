using System.Globalization;

namespace Zenkei.Models;

/// <summary>
/// Finds view limits that cannot work: a lower bound that is not below its upper
/// bound, limits too tight to hold the narrowest view, an opening view that the limits
/// do not allow.  Each number is valid on its own (the boxes enforce their ranges);
/// these are the combinations that are not.
///
/// A problem is reported against the properties that are set on the object being
/// checked — the ones the user can fix there.  A scene is checked with the tour's
/// defaults (and then the viewer's own) filled in for whatever it leaves unset; a
/// conflict that lies entirely in the tour's defaults is reported for the tour, not
/// for each scene.
/// </summary>
public static class ViewLimitCheck
{
    /// <summary>Key for a problem with a scene's opening view (its <see cref="Scene.InitialPosition"/>).</summary>
    public const string OpeningView = nameof(Scene.InitialPosition);

    /// <summary>Problems with <paramref name="scene"/>'s limits: property name → what is wrong.</summary>
    public static IReadOnlyDictionary<string, string> ForScene(Scene scene, TourDefaults? defaults)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Check(scene, defaults,
            openingHFov: scene.HFov ?? defaults?.HFov,
            ownsHFov: scene.HFov != null,
            // Internal angles are radians with pitch counted down from straight up.
            opening: (scene.Initial.Yaw * 180.0 / Math.PI, 90.0 - scene.Initial.Pitch * 180.0 / Math.PI));
    }

    /// <summary>Problems with the tour-wide defaults: property name → what is wrong.</summary>
    public static IReadOnlyDictionary<string, string> ForTour(TourDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        return Check(defaults, fallback: null, openingHFov: defaults.HFov, ownsHFov: true, opening: null);
    }

    /// <summary>Every distinct problem of a scene, for a log or a list.</summary>
    public static IReadOnlyList<string> Messages(Scene scene, TourDefaults? defaults) =>
        ForScene(scene, defaults).Values.Distinct().ToArray();

    private static Dictionary<string, string> Check(IViewerSettings own, IViewerSettings? fallback,
        double? openingHFov, bool ownsHFov, (double Yaw, double Pitch)? opening)
    {
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);

        // The value in effect: set here, else inherited, else the viewer's own.
        double Effective(Func<IViewerSettings, double?> get, string name) =>
            get(own) ?? (fallback != null ? get(fallback) : null)
            ?? (ViewerBuiltIns.Get(name) is double builtIn ? builtIn : 0.0);

        // Report against the properties that are set on this object; the first problem
        // found for a property is the one shown.
        void Flag(string message, params (string Name, bool SetHere)[] properties)
        {
            foreach (var (name, setHere) in properties)
                if (setHere) problems.TryAdd(name, message);
        }

        var minYaw   = Effective(s => s.MinYaw,   nameof(IViewerSettings.MinYaw));
        var maxYaw   = Effective(s => s.MaxYaw,   nameof(IViewerSettings.MaxYaw));
        var minPitch = Effective(s => s.MinPitch, nameof(IViewerSettings.MinPitch));
        var maxPitch = Effective(s => s.MaxPitch, nameof(IViewerSettings.MaxPitch));
        var minHFov  = Effective(s => s.MinHFov,  nameof(IViewerSettings.MinHFov));
        var maxHFov  = Effective(s => s.MaxHFov,  nameof(IViewerSettings.MaxHFov));

        var pMinYaw   = (nameof(IViewerSettings.MinYaw),   own.MinYaw != null);
        var pMaxYaw   = (nameof(IViewerSettings.MaxYaw),   own.MaxYaw != null);
        var pMinPitch = (nameof(IViewerSettings.MinPitch), own.MinPitch != null);
        var pMaxPitch = (nameof(IViewerSettings.MaxPitch), own.MaxPitch != null);
        var pMinHFov  = (nameof(IViewerSettings.MinHFov),  own.MinHFov != null);
        var pMaxHFov  = (nameof(IViewerSettings.MaxHFov),  own.MaxHFov != null);

        // ── Bounds the wrong way round ────────────────────────────────────────
        var yawOk   = minYaw < maxYaw;
        var pitchOk = minPitch < maxPitch;
        var zoomOk  = minHFov <= maxHFov;

        if (!yawOk)
            Flag($"Leftmost yaw ({N(minYaw)}°) must be less than rightmost yaw ({N(maxYaw)}°): as set, there is nowhere to look.",
                pMinYaw, pMaxYaw);
        if (!pitchOk)
            Flag($"Lowest pitch ({N(minPitch)}°) must be less than highest pitch ({N(maxPitch)}°): as set, there is nowhere to look.",
                pMinPitch, pMaxPitch);
        if (!zoomOk)
            Flag($"Narrowest view ({N(minHFov)}°) is wider than widest view ({N(maxHFov)}°).",
                pMinHFov, pMaxHFov);

        // ── Limits too tight for the narrowest view ───────────────────────────
        // The viewer keeps the edges of the screen inside the yaw limits, so the gap
        // between them has to be at least as wide as the most zoomed-in view.
        var yawSpan = maxYaw - minYaw;
        if (yawOk && zoomOk && yawSpan < 360 && yawSpan < minHFov)
            Flag($"The yaw limits leave {N(yawSpan)}° from left to right, less than the narrowest view ({N(minHFov)}°): the view cannot fit between them.",
                pMinYaw, pMaxYaw, pMinHFov);

        // ── Opening field of view outside the zoom limits ─────────────────────
        if (zoomOk && openingHFov is { } hfov && (hfov < minHFov || hfov > maxHFov))
            Flag($"The opening field of view ({N(hfov)}°) is outside the zoom limits ({N(minHFov)}° to {N(maxHFov)}°); the viewer will open at {N(Math.Clamp(hfov, minHFov, maxHFov))}° instead.",
                (nameof(Scene.HFov), ownsHFov), pMinHFov, pMaxHFov);

        // ── Opening view outside the look limits (scenes) ─────────────────────
        if (opening is { } view)
        {
            // A little slack: the view is dragged, the limits are typed.
            const double slack = 0.5;
            if (yawOk && (view.Yaw < minYaw - slack || view.Yaw > maxYaw + slack))
                Flag($"The opening view looks at yaw {N(view.Yaw)}°, outside the yaw limits ({N(minYaw)}° to {N(maxYaw)}°).",
                    (OpeningView, true), pMinYaw, pMaxYaw);
            if (pitchOk && (view.Pitch < minPitch - slack || view.Pitch > maxPitch + slack))
                Flag($"The opening view looks at pitch {N(view.Pitch)}°, outside the pitch limits ({N(minPitch)}° to {N(maxPitch)}°).",
                    (OpeningView, true), pMinPitch, pMaxPitch);
        }

        return problems;
    }

    private static string N(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);
}
