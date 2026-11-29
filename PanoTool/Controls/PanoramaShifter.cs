using SkiaSharp;
using Zenkei.Models;

namespace Zenkei.Controls;

/// <summary>
/// Turns a full-width panorama half way round: the left and right halves of the image
/// trade places, so what was at the seam (the left and right edges) ends up in the
/// centre.  This is the repair for an export that cut the subject in two at the edges.
///
/// <para>
/// Because the image wraps, this is a pure rotation of the sphere by 180° of yaw and
/// nothing is lost or invented: every pixel column moves to column
/// <c>(x + width/2) mod width</c>.  PNG and other lossless formats come out
/// bit-identical apart from the move.  JPEG is decoded and encoded again, which is not
/// lossless; <see cref="JpegQuality"/> is set high to keep that loss negligible.  (A
/// truly lossless JPEG swap works on the DCT blocks and needs a library that exposes
/// them; the managed and native options were weighed and set aside, see the commit
/// that added this file.)
/// </para>
///
/// <para>
/// The scene's angles have to follow the picture or markers would end up pointing at
/// the wrong thing; <see cref="HalfTurnAngles"/> does that, and can undo it exactly.
/// </para>
/// </summary>
internal static class PanoramaShifter
{
    /// <summary>
    /// Quality used when the image is a JPEG.  Deliberately higher than the import
    /// setting (85): that one trades size for quality once, this runs on an image that
    /// has already been compressed and should add as little as possible.
    /// </summary>
    public const int JpegQuality = 95;

    /// <summary>
    /// Returns <paramref name="source"/> re-encoded in its own format with the left and
    /// right halves swapped, or null when it cannot be decoded or the format cannot be
    /// written back (the caller reports that; the original is left alone).
    /// For an odd width the shift is <c>width / 2</c> rounded down, which is the
    /// closest whole-pixel turn to 180°.
    /// </summary>
    public static byte[]? ShiftHalfTurn(byte[] source)
    {
        ArgumentNullException.ThrowIfNull(source);

        // The container format decides how we write the result back.  Asking the codec
        // is more reliable than trusting the file extension.
        SKEncodedImageFormat format;
        using (var data  = SKData.CreateCopy(source))
        using (var codec = SKCodec.Create(data))
        {
            if (codec == null) return null;
            format = codec.EncodedFormat;
        }

        using var decoded = SKBitmap.Decode(source);
        if (decoded == null || decoded.Width < 2) return null;

        var width = decoded.Width;
        var turn  = width / 2;               // columns that move from the right half to the left
        using var shifted = new SKBitmap(decoded.Info);
        using (var canvas = new SKCanvas(shifted))
        {
            // Two whole-pixel copies, no scaling, so no resampling blur at the join:
            //   old [turn .. width)  ->  new [0 .. width - turn)
            //   old [0 .. turn)      ->  new [width - turn .. width)
            using (var right = new SKBitmap())
            using (var left  = new SKBitmap())
            {
                if (!decoded.ExtractSubset(right, new SKRectI(turn, 0, width, decoded.Height))
                    || !decoded.ExtractSubset(left, new SKRectI(0, 0, turn, decoded.Height)))
                    return null;

                canvas.DrawBitmap(right, 0, 0);
                canvas.DrawBitmap(left, width - turn, 0);
            }
        }

        using var image   = SKImage.FromBitmap(shifted);
        using var encoded = image.Encode(format, format == SKEncodedImageFormat.Jpeg ? JpegQuality : 100);
        return encoded?.ToArray();
    }

    /// <summary>
    /// The angles of a scene that depend on where the picture's seam is, before and
    /// after a half turn.  Applying and restoring are exact inverses of each other,
    /// including for values that were unset (null).
    /// </summary>
    public sealed class HalfTurnAngles
    {
        private readonly Scene _scene;

        // Radians: marker positions and the opening view.
        private readonly (Models.Markers.MarkerBase Marker, YawPitch? Coords)[] _markers;
        private readonly YawPitch _initial;

        // Degrees, nullable: view limits and the compass.
        private readonly double? _minYaw, _maxYaw, _northOffset;

        public HalfTurnAngles(Scene scene)
        {
            _scene       = scene;
            _markers     = scene.Markers.Select(m => (m, m.Coords)).ToArray();
            _initial     = scene.Initial;
            _minYaw      = scene.MinYaw;
            _maxYaw      = scene.MaxYaw;
            _northOffset = scene.NorthOffset;
        }

        /// <summary>Turns every dependent angle by 180°.</summary>
        public void Apply()
        {
            foreach (var (marker, coords) in _markers)
                if (coords is { } c)
                    marker.Coords = new YawPitch(WrapRadians(c.Yaw + Math.PI), c.Pitch);

            _scene.Initial = new YawPitch(WrapRadians(_initial.Yaw + Math.PI), _initial.Pitch);

            if (_northOffset is { } north)
                _scene.NorthOffset = WrapDegrees(north + 180);

            // A look limit is an arc from MinYaw to MaxYaw that cannot cross ±180°
            // (the viewer only takes MinYaw < MaxYaw).  Turning the picture moves the
            // arc, and if that makes it cross the seam it can no longer be written, so
            // the limit is dropped rather than left pointing the wrong way.
            if (_minYaw is { } min && _maxYaw is { } max)
            {
                var newMin = WrapDegrees(min + 180);
                var newMax = WrapDegrees(max + 180);
                if (newMin < newMax)
                {
                    _scene.MinYaw = newMin;
                    _scene.MaxYaw = newMax;
                }
                else
                {
                    _scene.MinYaw = null;
                    _scene.MaxYaw = null;
                }
            }
        }

        /// <summary>Puts every angle back exactly as it was before <see cref="Apply"/>.</summary>
        public void Restore()
        {
            foreach (var (marker, coords) in _markers)
                marker.Coords = coords;

            _scene.Initial     = _initial;
            _scene.MinYaw      = _minYaw;
            _scene.MaxYaw      = _maxYaw;
            _scene.NorthOffset = _northOffset;
        }

        /// <summary>True when a half turn would have to drop the scene's look limits.</summary>
        public bool WouldDropLookLimits =>
            _minYaw is { } min && _maxYaw is { } max
            && !(WrapDegrees(min + 180) < WrapDegrees(max + 180));
    }

    /// <summary>Folds an angle in radians into (−π, π].</summary>
    internal static double WrapRadians(double value)
    {
        var wrapped = value % (2 * Math.PI);
        if (wrapped > Math.PI)   wrapped -= 2 * Math.PI;
        if (wrapped <= -Math.PI) wrapped += 2 * Math.PI;
        return wrapped;
    }

    /// <summary>Folds an angle in degrees into (−180, 180].</summary>
    internal static double WrapDegrees(double value)
    {
        var wrapped = value % 360;
        if (wrapped > 180)   wrapped -= 360;
        if (wrapped <= -180) wrapped += 360;
        return wrapped;
    }
}
