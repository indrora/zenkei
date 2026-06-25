using System.Collections.Generic;
using System.IO;
using Avalonia.Media.Imaging;

namespace Zenkei.Controls;

/// <summary>
/// Caches downscaled editor bitmaps.  Two keying modes:
///   • File-path key  – legacy .yml projects; resolved absolute path on disk.
///   • Store key      – .zkp projects; synthetic "zkp:{storeGuid}/{entryKey}" URI.
///
/// Decoded at <see cref="MaxEditorHeight"/> px tall (height constraint preserves
/// the aspect ratio of equirectangular images better than width on portrait monitors).
/// Export reads source data directly.
/// WeakReference values let GC reclaim bitmaps when no canvas holds a strong ref.
/// Must be accessed on the Avalonia UI thread only.
/// </summary>
internal static class BitmapCache
{
    // Set from SettingsService.Apply() on startup and when preferences change.
    internal static int MaxEditorHeight { get; set; } = 2048;

    private static readonly Dictionary<string, WeakReference<Bitmap>> _cache = new();

    /// <summary>
    /// Returns a cached downscaled bitmap for <paramref name="resolvedPath"/>,
    /// decoding from disk and caching on the first call or after GC eviction.
    /// Returns null if the file is missing or unreadable.
    /// </summary>
    public static Bitmap? Get(string resolvedPath)
    {
        if (_cache.TryGetValue(resolvedPath, out var weakRef)
            && weakRef.TryGetTarget(out var cached))
            return cached;

        if (!File.Exists(resolvedPath)) return null;

        try
        {
            using var stream = File.OpenRead(resolvedPath);
            var bmp = Bitmap.DecodeToHeight(stream, MaxEditorHeight, BitmapInterpolationMode.MediumQuality);
            _cache[resolvedPath] = new WeakReference<Bitmap>(bmp);
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>
    /// Returns a cached bitmap identified by <paramref name="cacheKey"/>,
    /// calling <paramref name="streamProvider"/> to open the source on first access.
    /// Used for .zkp store images where the key is a synthetic "zkp:…" URI.
    /// Returns null if the provider returns null or decoding fails.
    /// </summary>
    public static Bitmap? Get(string cacheKey, Func<Stream?> streamProvider)
    {
        if (_cache.TryGetValue(cacheKey, out var weakRef)
            && weakRef.TryGetTarget(out var cached))
            return cached;

        try
        {
            var stream = streamProvider();
            if (stream == null) return null;
            using (stream)
            {
                var bmp = Bitmap.DecodeToHeight(stream, MaxEditorHeight, BitmapInterpolationMode.MediumQuality);
                _cache[cacheKey] = new WeakReference<Bitmap>(bmp);
                return bmp;
            }
        }
        catch { return null; }
    }

    /// <summary>
    /// Drops the cache entry for <paramref name="key"/> so the next Get call
    /// re-decodes from the source.  Call before replacing a scene's image.
    /// </summary>
    public static void Invalidate(string key) => _cache.Remove(key);

    /// <summary>
    /// Removes all entries.  Call when a new project is opened so bitmaps from
    /// the previous project are not kept alive by the dictionary's key strings.
    /// </summary>
    public static void Clear() => _cache.Clear();

    /// <summary>
    /// Returns the count of WeakReference slots that still have a live target,
    /// and an estimate of the decoded pixel memory those bitmaps occupy (RGBA32).
    /// Dead slots are counted separately; they will be evicted on the next Clear.
    /// </summary>
    public static (int Live, int Dead, long EstimatedBytes) GetStats()
    {
        int live = 0, dead = 0;
        long bytes = 0;
        foreach (var weakRef in _cache.Values)
        {
            if (weakRef.TryGetTarget(out var bmp))
            {
                live++;
                bytes += (long)bmp.PixelSize.Width * bmp.PixelSize.Height * 4; // RGBA32
            }
            else
            {
                dead++;
            }
        }
        return (live, dead, bytes);
    }
}
