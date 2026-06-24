using SkiaSharp;

namespace Zenkei.Controls;

/// <summary>
/// Transcodes an arbitrary image (PNG, WebP, JPEG, …) to JPEG using SkiaSharp/Skia.
/// Used during import to keep project archives compact when the user enables
/// "Transcode to JPEG on import" in Preferences.
/// </summary>
internal static class JpegTranscoder
{
    /// <summary>
    /// Reads <paramref name="source"/> and returns a new <see cref="MemoryStream"/>
    /// containing JPEG-encoded bytes at the specified quality (1–100).
    ///
    /// If the source cannot be decoded (unsupported format / truncated data) the
    /// original bytes are returned unchanged so the import never silently drops data.
    /// The caller owns the returned stream and must dispose it.
    /// </summary>
    public static MemoryStream Transcode(Stream source, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);

        SKData? skData = null;
        SKImage? skImage = null;
        SKData? encoded = null;
        try
        {
            skData  = SKData.Create(source);
            skImage = SKImage.FromEncodedData(skData);

            if (skImage == null)
            {
                // Unrecognised — return original bytes so the caller can still store them.
                source.Position = 0;
                var fallback = new MemoryStream();
                source.CopyTo(fallback);
                fallback.Position = 0;
                return fallback;
            }

            encoded = skImage.Encode(SKEncodedImageFormat.Jpeg, quality);
            var result = new MemoryStream((int)encoded.Size);
            encoded.SaveTo(result);
            result.Position = 0;
            return result;
        }
        finally
        {
            encoded?.Dispose();
            skImage?.Dispose();
            skData?.Dispose();
        }
    }
}
