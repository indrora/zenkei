using Zenkei.Services;

namespace Zenkei.Controls;

/// <summary>
/// Lightweight image metadata reader.  Reads dimensions directly from file headers
/// without fully decoding the bitmap, and formats human-readable info strings.
/// </summary>
internal static class ImageInfo
{
    public static string GetFormatName(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "JPEG",
        ".png"            => "PNG",
        ".webp"           => "WebP",
        var e             => e.TrimStart('.').ToUpperInvariant()
    };

    public static string FormatSizeMb(long bytes)
    {
        if (bytes >= 1_048_576) return T(S.SizeMegabytes, Fmt(bytes / 1_048_576.0, "F1"));
        if (bytes >= 1_024)     return T(S.SizeKilobytes, Fmt(bytes / 1_024.0, "F0"));
        return T(S.SizeBytes, bytes);
    }

    // Keep the old name as an alias so existing callers don't break.
    public static string FormatSize(long bytes) => FormatSizeMb(bytes);

    public static string FormatSizeBytes(long bytes) => T(S.SizeBytes, Fmt(bytes, "N0"));

    public static string FormatMegapixels(int w, int h) =>
        T(S.SizeMegapixels, Fmt(w * (long)h / 1_000_000.0, "F1"));

    /// <summary>
    /// Builds the image info string for the Properties panel according to
    /// the user's chosen <see cref="ImageInfoStyle"/>.
    /// </summary>
    public static string FormatInfo(
        string format,
        long?  bytes,
        (int w, int h)? dims,
        ImageInfoStyle style)
    {
        var sb = new System.Text.StringBuilder(format);

        var sizeText = bytes.HasValue ? style switch
        {
            ImageInfoStyle.MbAndDimensions    => FormatSizeMb(bytes.Value),
            ImageInfoStyle.BytesAndMegapixels => FormatSizeBytes(bytes.Value),
            _                                 => null
        } : null;

        var dimsText = dims.HasValue ? $"{dims.Value.w}×{dims.Value.h}" : "? × ?";

        var mpText = (style == ImageInfoStyle.BytesAndMegapixels && dims.HasValue)
            ? FormatMegapixels(dims.Value.w, dims.Value.h)
            : null;

        switch (style)
        {
            case ImageInfoStyle.MbAndDimensions:
                if (sizeText != null) sb.Append(", ").Append(sizeText);
                sb.Append(", ").Append(dimsText);
                break;

            case ImageInfoStyle.BytesAndMegapixels:
                if (sizeText != null) sb.Append(", ").Append(sizeText);
                if (mpText   != null) sb.Append(", ").Append(mpText);
                break;

            case ImageInfoStyle.DimensionsOnly:
                sb.Append(", ").Append(dimsText);
                break;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Reads the pixel dimensions of an image by inspecting its header bytes.
    /// Supports JPEG, PNG, and WebP.  Returns null for unknown formats or truncated data.
    /// The stream is read from its current position and may be left at any offset.
    /// </summary>
    public static (int width, int height)? ReadDimensions(Stream stream)
    {
        // 64-byte peek covers PNG IHDR (24 B) and WebP VP8X (30 B) completely;
        // for JPEG we'll scan further below.
        var header = new byte[64];
        int n = stream.Read(header, 0, header.Length);
        if (n < 12) return null;

        // PNG: 8-byte signature "\x89PNG\r\n\x1a\n" then IHDR chunk
        if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
        {
            if (n < 24) return null;
            int w = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            int h = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            return (w, h);
        }

        // WebP: "RIFF" + 4-byte size + "WEBP" + chunk type
        if (header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 &&
            n >= 16 &&
            header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
        {
            // VP8  (simple lossy): frame tag at [20], then key-frame info
            if (header[12] == 0x56 && header[13] == 0x50 && header[14] == 0x38 && header[15] == 0x20)
            {
                // Key frame: 3-byte tag starting at [20]; then 3 bytes signature; then w/h
                // Width in bits [0..13] of LE uint16 at [26]; height in bits [0..13] at [28]
                if (n >= 30)
                {
                    int w = (header[26] | (header[27] << 8)) & 0x3FFF;
                    int h = (header[28] | (header[29] << 8)) & 0x3FFF;
                    return (w, h);
                }
            }
            // VP8X (extended): canvas width−1 at [24..26] LE 3-byte, height−1 at [27..29]
            else if (header[12] == 0x56 && header[13] == 0x50 && header[14] == 0x38 && header[15] == 0x58)
            {
                if (n >= 30)
                {
                    int w = (header[24] | (header[25] << 8) | (header[26] << 16)) + 1;
                    int h = (header[27] | (header[28] << 8) | (header[29] << 16)) + 1;
                    return (w, h);
                }
            }
            return null;
        }

        // JPEG: FF D8 — scan up to 64 KB for an SOF segment
        if (header[0] == 0xFF && header[1] == 0xD8)
            return ReadJpegDimensions(stream, header, n);

        return null;
    }

    private static (int, int)? ReadJpegDimensions(Stream rest, byte[] alreadyRead, int alreadyCount)
    {
        // Assemble a buffer of up to 64 KB (enough to reach the SOF in any reasonable JPEG)
        const int MaxScan = 65536;
        using var ms = new MemoryStream(Math.Min(MaxScan, 4096));
        ms.Write(alreadyRead, 0, alreadyCount);

        var chunk = new byte[4096];
        int read;
        while (ms.Length < MaxScan && (read = rest.Read(chunk, 0, chunk.Length)) > 0)
            ms.Write(chunk, 0, read);

        var data  = ms.GetBuffer();
        int total = (int)ms.Length;
        int pos   = 2; // skip FF D8

        while (pos + 3 < total)
        {
            if (data[pos] != 0xFF) break; // lost sync — malformed JPEG

            // Skip padding 0xFF bytes
            while (pos < total && data[pos] == 0xFF) pos++;
            if (pos >= total) break;

            byte marker = data[pos++];

            // Markers with no payload: SOI, EOI, RST0-RST7
            if (marker == 0xD8 || marker == 0xD9 || (marker >= 0xD0 && marker <= 0xD7))
                continue;

            if (pos + 2 > total) break;
            int segLen = (data[pos] << 8) | data[pos + 1]; // includes the 2 length bytes

            // SOF markers carry image dimensions (everything from C0 to CF except DHT/DAC/RES)
            bool isSof = marker >= 0xC0 && marker <= 0xCF
                         && marker != 0xC4  // DHT
                         && marker != 0xC8  // JPEGn (reserved)
                         && marker != 0xCC; // DAC
            if (isSof && pos + 8 < total)
            {
                // SOF payload: [length(2)] [precision(1)] [height(2)] [width(2)] ...
                int h = (data[pos + 3] << 8) | data[pos + 4];
                int w = (data[pos + 5] << 8) | data[pos + 6];
                return (w, h);
            }

            pos += segLen;
        }

        return null;
    }
}
