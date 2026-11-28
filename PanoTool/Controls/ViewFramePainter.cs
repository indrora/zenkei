using Avalonia;
using Avalonia.Media;
using Zenkei.Models;

namespace Zenkei.Controls;

/// <summary>
/// Draws a <see cref="ViewFrame"/> over an equirectangular picture: the parts of the
/// panorama visitors can never bring into view are shaded, and — when the frame is
/// about the opening view — rectangles show how much one screen takes in.
///
/// Shared by the panorama canvas and the yaw/pitch mini-map so both tell the same
/// story.  The picture is assumed to span yaw −180…180 left to right and pitch 90…−90
/// top to bottom inside <c>image</c>.
/// </summary>
internal static class ViewFramePainter
{
    /// <summary>Colours for one surface (a photo needs darkening, a dark schematic a tint).</summary>
    public readonly record struct Style(Color Shade, Color Edge, Color Frame, double Thickness)
    {
        /// <summary>Over a photograph: dim what is out of reach.</summary>
        public static readonly Style Photo = new(
            Color.FromArgb(125, 0, 0, 0), Color.FromArgb(230, 255, 120, 90), Color.FromArgb(230, 255, 200, 0), 1.5);

        /// <summary>Over the dark mini-map: tint what is out of reach.</summary>
        public static readonly Style Schematic = new(
            Color.FromArgb(80, 225, 80, 70), Color.FromArgb(220, 240, 110, 95), Color.FromArgb(220, 255, 200, 0), 1.0);
    }

    /// <param name="image">Where the whole panorama is drawn, in the context's coordinates.</param>
    /// <param name="centerYaw">Yaw of the opening view in degrees (0 = image centre); null to skip the field-of-view frames.</param>
    /// <param name="centerPitch">Pitch of the opening view in degrees (0 = horizon, 90 = up).</param>
    /// <param name="clip">
    /// Where drawing is allowed; null for <paramref name="image"/>.  For a partial
    /// panorama <paramref name="image"/> is the (larger) rectangle the whole sphere
    /// would occupy, and this is the part of it the picture actually fills.
    /// </param>
    public static void Draw(DrawingContext context, Rect image, ViewFrame frame,
        double? centerYaw, double? centerPitch, Style style, Rect? clip = null)
    {
        if (context == null || frame.IsEmpty) return;
        if (image.Width <= 0 || image.Height <= 0) return;

        using var clipState = context.PushClip(clip ?? image);

        double X(double yaw)   => image.X + (Math.Clamp(yaw, -180, 180) + 180.0) / 360.0 * image.Width;
        double Y(double pitch) => image.Y + (90.0 - Math.Clamp(pitch, -90, 90)) / 180.0 * image.Height;

        // ── Out of reach ──────────────────────────────────────────────────────
        // The viewer keeps the edges of the screen inside these limits, so everything
        // beyond them is never shown.  A pair given the wrong way round (min ≥ max) is
        // not something the viewer can honour; draw nothing for it rather than guess.
        var shade = new SolidColorBrush(style.Shade);
        var edge  = new Pen(new SolidColorBrush(style.Edge), style.Thickness);

        var yawOk   = frame.MinYaw   is not { } y0 || frame.MaxYaw   is not { } y1 || y0 < y1;
        var pitchOk = frame.MinPitch is not { } p0 || frame.MaxPitch is not { } p1 || p0 < p1;

        if (yawOk)
        {
            if (frame.MinYaw is { } minYaw && minYaw > -180)
            {
                var x = X(minYaw);
                context.FillRectangle(shade, new Rect(image.X, image.Y, x - image.X, image.Height));
                context.DrawLine(edge, new Point(x, image.Y), new Point(x, image.Bottom));
            }
            if (frame.MaxYaw is { } maxYaw && maxYaw < 180)
            {
                var x = X(maxYaw);
                context.FillRectangle(shade, new Rect(x, image.Y, image.Right - x, image.Height));
                context.DrawLine(edge, new Point(x, image.Y), new Point(x, image.Bottom));
            }
        }
        if (pitchOk)
        {
            if (frame.MaxPitch is { } maxPitch && maxPitch < 90)
            {
                var y = Y(maxPitch);
                context.FillRectangle(shade, new Rect(image.X, image.Y, image.Width, y - image.Y));
                context.DrawLine(edge, new Point(image.X, y), new Point(image.Right, y));
            }
            if (frame.MinPitch is { } minPitch && minPitch > -90)
            {
                var y = Y(minPitch);
                context.FillRectangle(shade, new Rect(image.X, y, image.Width, image.Bottom - y));
                context.DrawLine(edge, new Point(image.X, y), new Point(image.Right, y));
            }
        }

        // ── Field of view around the opening view ─────────────────────────────
        if (centerYaw is not { } cYaw || centerPitch is not { } cPitch) return;
        if (!double.IsFinite(cYaw) || !double.IsFinite(cPitch)) return;

        var frameBrush = new SolidColorBrush(style.Frame);
        var solid      = new Pen(frameBrush, style.Thickness);
        var dashed     = new Pen(frameBrush, style.Thickness) { DashStyle = new DashStyle([4, 3], 0) };

        // Zoom limits first so the opening view's solid frame is drawn on top.
        if (frame.MinHFov is { } narrowest) DrawFov(narrowest, dashed);
        if (frame.MaxHFov is { } widest)    DrawFov(widest, dashed);
        if (frame.HFov    is { } opening)   DrawFov(opening, solid);

        // One screenful as a rectangle.  On a flat panorama the true outline bulges
        // away from the horizon; a rectangle is close enough to judge framing by.
        void DrawFov(double hfov, Pen pen)
        {
            if (!double.IsFinite(hfov) || hfov <= 0) return;
            var w  = Math.Min(hfov, 360.0) / 360.0 * image.Width;
            var h  = ViewFrame.VerticalFov(hfov) / 180.0 * image.Height;
            var cx = image.X + (cYaw + 180.0) / 360.0 * image.Width;
            var cy = image.Y + (90.0 - cPitch) / 180.0 * image.Height;

            // The panorama wraps left to right: repeat the frame so the part that
            // runs off one edge comes back in on the other (the clip trims the rest).
            foreach (var shift in new[] { 0.0, -image.Width, image.Width })
                context.DrawRectangle(null, pen, new Rect(cx - w / 2 + shift, cy - h / 2, w, h));
        }
    }
}
