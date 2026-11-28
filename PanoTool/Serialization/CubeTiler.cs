using System.Runtime.InteropServices;
using SkiaSharp;

namespace Zenkei.Serialization;

/// <summary>
/// Turns an equirectangular panorama into Pannellum's "multires" format: six cube
/// faces, each cut into a pyramid of JPEG tiles, so the viewer only downloads the
/// parts — and the level of detail — it is actually showing.
///
/// Layout written under the output directory (one per scene):
///   &lt;level&gt;/&lt;face&gt;&lt;row&gt;_&lt;column&gt;.jpg   levels 1 (coarsest, one tile) … maxLevel (full size)
///   fallback/&lt;face&gt;.jpg                 whole faces for browsers without WebGL
/// which matches the config path "/%l/%s%y_%x" and fallbackPath "/fallback/%s".
///
/// Pure computation plus SkiaSharp — no UI objects — so it runs on the export thread.
/// </summary>
internal static class CubeTiler
{
    /// <summary>Edge length of a tile; also the size of the single tile at level 1.</summary>
    public const int TileSize = 512;

    /// <summary>Largest edge of the fallback faces.</summary>
    private const int FallbackSize = 1024;

    /// <summary>What the viewer needs to know about a generated pyramid.</summary>
    public sealed record Result(int CubeResolution, int TileResolution, int MaxLevel, int TileCount);

    // Face letters in the order the viewer builds its cube, and the corners of each
    // face in that same viewer's coordinates (x right, y up, the camera at yaw 0 looks
    // along −z): top-left, top-right, bottom-left.  Taken from the viewer's vertex
    // table, so a face's image lands the right way round on the right side.
    private static readonly (char Letter, Vec TopLeft, Vec TopRight, Vec BottomLeft)[] Faces =
    [
        ('f', new(-1,  1, -1), new( 1,  1, -1), new(-1, -1, -1)),
        ('b', new( 1,  1,  1), new(-1,  1,  1), new( 1, -1,  1)),
        ('u', new(-1,  1,  1), new( 1,  1,  1), new(-1,  1, -1)),
        ('d', new(-1, -1, -1), new( 1, -1, -1), new(-1, -1,  1)),
        ('l', new(-1,  1,  1), new(-1,  1, -1), new(-1, -1,  1)),
        ('r', new( 1,  1, -1), new( 1,  1,  1), new( 1, -1, -1)),
    ];

    private readonly record struct Vec(double X, double Y, double Z);

    /// <summary>
    /// The cube edge and number of levels for a panorama <paramref name="imageWidth"/>
    /// pixels wide.  The edge is about width/π (a face spans a quarter turn), rounded
    /// down so that every level halves to a whole number of pixels and level 1 is one tile.
    /// Returns null for images too small to be worth tiling.
    /// </summary>
    public static (int CubeResolution, int TileResolution, int MaxLevel)? Plan(int imageWidth)
    {
        var cube = (int)(imageWidth / Math.PI);
        if (cube < 64) return null;

        var tile = Math.Min(TileSize, cube);
        while (true)
        {
            var levels = (int)Math.Ceiling(Math.Log2((double)cube / tile)) + 1;
            var step   = 1 << (levels - 1);
            var even   = cube - cube % step;       // divisible by 2^(levels−1)
            if (even == cube) return (cube, tile, levels);
            cube = even;                            // may drop a level: check again
        }
    }

    /// <summary>
    /// Generates the tile pyramid for <paramref name="source"/> (an encoded
    /// equirectangular image) in <paramref name="outputDir"/>.  Returns null — writing
    /// nothing useful — if the image cannot be decoded or is too small; the caller then
    /// exports the plain image instead.
    /// </summary>
    /// <param name="maxSourceWidth">Scale the panorama down to this width first; null = full size.</param>
    public static Result? Generate(byte[] source, string outputDir, int? maxSourceWidth, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);

        int width, height;
        uint[] pixels;
        using (var bitmap = ImageScaler.Decode(source, maxSourceWidth))
        {
            if (bitmap == null) return null;
            width  = bitmap.Width;
            height = bitmap.Height;
            // Copy to a managed array: the face loops below run on several threads.
            pixels = MemoryMarshal.Cast<byte, uint>(bitmap.GetPixelSpan()).ToArray();
        }
        if (pixels.Length < (long)width * height) return null;

        if (Plan(width) is not var (cube, tile, maxLevel)) return null;

        Directory.CreateDirectory(outputDir);
        for (var level = 1; level <= maxLevel; level++)
            Directory.CreateDirectory(Path.Combine(outputDir, level.ToString()));
        Directory.CreateDirectory(Path.Combine(outputDir, "fallback"));

        var tileCount = 0;
        Parallel.ForEach(Faces, face =>
        {
            var facePixels = RenderFace(pixels, width, height, cube, face.TopLeft, face.TopRight, face.BottomLeft);

            var info = new SKImageInfo(cube, cube, SKColorType.Rgba8888, SKAlphaType.Premul);
            var current = new SKBitmap(info);
            try
            {
                MemoryMarshal.AsBytes(facePixels.AsSpan()).CopyTo(current.GetPixelSpan());

                // Fallback: the whole face, at a size any browser can take.
                var fallbackSize = Math.Min(FallbackSize, cube);
                using (var fallback = fallbackSize == cube ? null : Resize(current, fallbackSize))
                    WriteJpeg(fallback ?? current, Path.Combine(outputDir, "fallback", $"{face.Letter}.jpg"), quality);

                // Finest level first, halving for each coarser one.
                var size = cube;
                for (var level = maxLevel; level >= 1; level--)
                {
                    if (level < maxLevel)
                    {
                        var smaller = Resize(current, size);
                        current.Dispose();
                        current = smaller;
                    }

                    var tiles = (int)Math.Ceiling((double)size / tile);
                    for (var row = 0; row < tiles; row++)
                    {
                        for (var column = 0; column < tiles; column++)
                        {
                            var rect = SKRectI.Create(
                                column * tile, row * tile,
                                Math.Min(tile, size - column * tile),
                                Math.Min(tile, size - row * tile));
                            using var part = new SKBitmap();
                            if (!current.ExtractSubset(part, rect))
                                throw new InvalidOperationException("Could not cut a tile from a cube face.");
                            WriteJpeg(part, Path.Combine(outputDir, level.ToString(), $"{face.Letter}{row}_{column}.jpg"), quality);
                            Interlocked.Increment(ref tileCount);
                        }
                    }
                    size /= 2;
                }
            }
            finally
            {
                current.Dispose();
            }
        });

        return new Result(cube, tile, maxLevel, tileCount);
    }

    /// <summary>
    /// Samples one cube face (<paramref name="size"/> × <paramref name="size"/>) out of
    /// the equirectangular image, bilinearly, wrapping across the ±180° seam.
    /// </summary>
    private static uint[] RenderFace(uint[] source, int width, int height, int size,
        Vec topLeft, Vec topRight, Vec bottomLeft)
    {
        var face = new uint[size * size];

        Parallel.For(0, size, row =>
        {
            var t = (row + 0.5) / size;
            for (var column = 0; column < size; column++)
            {
                var s = (column + 0.5) / size;

                // Point on the face, hence the direction from the cube's centre.
                var x = topLeft.X + (topRight.X - topLeft.X) * s + (bottomLeft.X - topLeft.X) * t;
                var y = topLeft.Y + (topRight.Y - topLeft.Y) * s + (bottomLeft.Y - topLeft.Y) * t;
                var z = topLeft.Z + (topRight.Z - topLeft.Z) * s + (bottomLeft.Z - topLeft.Z) * t;

                // Yaw 0 looks along −z (the image centre), positive yaw turns right;
                // pitch is positive upwards.
                var yaw   = Math.Atan2(x, -z);
                var pitch = Math.Atan2(y, Math.Sqrt(x * x + z * z));

                var u = (yaw / (2 * Math.PI) + 0.5) * width - 0.5;
                var v = (0.5 - pitch / Math.PI) * height - 0.5;

                face[row * size + column] = Sample(source, width, height, u, v);
            }
        });

        return face;
    }

    private static uint Sample(uint[] source, int width, int height, double u, double v)
    {
        var x0 = (int)Math.Floor(u);
        var y0 = (int)Math.Floor(v);
        var fx = u - x0;
        var fy = v - y0;

        // Horizontally the panorama wraps round; vertically it ends at the poles.
        var xa = ((x0 % width) + width) % width;
        var xb = (xa + 1) % width;
        var ya = Math.Clamp(y0, 0, height - 1);
        var yb = Math.Clamp(y0 + 1, 0, height - 1);

        var p00 = source[ya * width + xa];
        var p10 = source[ya * width + xb];
        var p01 = source[yb * width + xa];
        var p11 = source[yb * width + xb];

        uint result = 0;
        for (var shift = 0; shift < 32; shift += 8)
        {
            var top    = ((p00 >> shift) & 0xFF) * (1 - fx) + ((p10 >> shift) & 0xFF) * fx;
            var bottom = ((p01 >> shift) & 0xFF) * (1 - fx) + ((p11 >> shift) & 0xFF) * fx;
            var value  = (uint)Math.Clamp((int)Math.Round(top * (1 - fy) + bottom * fy), 0, 255);
            result |= value << shift;
        }
        return result;
    }

    private static SKBitmap Resize(SKBitmap source, int size) =>
        source.Resize(
            new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
        ?? throw new InvalidOperationException($"Could not scale a cube face to {size} px.");

    private static void WriteJpeg(SKBitmap bitmap, string path, int quality)
    {
        using var image   = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality)
            ?? throw new InvalidOperationException($"Could not encode {Path.GetFileName(path)}.");
        using var file = File.Create(path);
        encoded.SaveTo(file);
    }
}
