using SkiaSharp;

namespace Zenkei.Serialization;

/// <summary>
/// Scales panorama images down for export (smaller downloads, thumbnails).
/// Pure SkiaSharp — no UI objects — so it is safe on the exporter's worker thread.
/// </summary>
internal static class ImageScaler
{
    /// <summary>
    /// Returns <paramref name="source"/> re-encoded as a JPEG no wider than
    /// <paramref name="maxWidth"/> (aspect ratio kept), or null when there is nothing
    /// to do or it cannot be done — the image is already narrow enough (unless
    /// <paramref name="always"/>), or it cannot be decoded.  Callers fall back to the
    /// original bytes on null, so a problem here never loses an image.
    /// </summary>
    /// <param name="always">Re-encode even if the image already fits (used for thumbnails).</param>
    public static byte[]? ScaleDown(byte[] source, int maxWidth, int quality, bool always = false)
    {
        if (source == null || source.Length == 0 || maxWidth < 1) return null;
        quality = Math.Clamp(quality, 1, 100);

        try
        {
            using var data  = SKData.CreateCopy(source);
            using var codec = SKCodec.Create(data);
            if (codec == null) return null;

            var full = codec.Info;
            if (full.Width <= 0 || full.Height <= 0) return null;
            if (full.Width <= maxWidth && !always) return null;

            var targetW = Math.Min(maxWidth, full.Width);
            var targetH = Math.Max(1, (int)Math.Round(full.Height * (double)targetW / full.Width));

            // JPEG can decode straight to 1/8 … 8/8 of its size, which avoids ever
            // holding a huge panorama at full resolution.  The codec rounds to the
            // nearest step, possibly below the target; step up until it is not, so the
            // final resize only ever shrinks.
            var scale = (float)targetW / full.Width;
            var dims  = codec.GetScaledDimensions(scale);
            while (dims.Width < targetW && scale < 1f)
            {
                scale = Math.Min(1f, scale + 0.125f);
                dims  = codec.GetScaledDimensions(scale);
            }

            var decodeInfo = new SKImageInfo(dims.Width, dims.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var decoded = new SKBitmap(decodeInfo);
            var result = codec.GetPixels(decodeInfo, decoded.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                return null;

            SKBitmap? resized = null;
            try
            {
                var output = decoded;
                if (dims.Width != targetW || dims.Height != targetH)
                {
                    resized = decoded.Resize(
                        new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul),
                        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    if (resized == null) return null;
                    output = resized;
                }

                using var image   = SKImage.FromBitmap(output);
                using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality);
                return encoded?.ToArray();
            }
            finally
            {
                resized?.Dispose();
            }
        }
        catch
        {
            // Corrupt or exotic input: report "could not scale"; the caller keeps the original.
            return null;
        }
    }
}
