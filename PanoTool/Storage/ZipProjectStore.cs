using System.IO.Compression;
using System.Text;

namespace Zenkei.Storage;

/// <summary>
/// In-memory store that backs a .zkp project file.
///
/// All entries are loaded into a plain byte-array dictionary at open time; no
/// ZipArchive is kept open.  Mutations (PutImage, PutManifestYaml, DeleteImage)
/// update the dictionary directly.  SaveToFile composes a fresh ZIP from the
/// current dictionary contents — it never reads from an archive it has written.
///
/// Layout inside the archive:
///   tour.yaml          – serialised TourDocument manifest
///   scenes/&lt;id&gt;.ext   – panorama images keyed by scene ID
/// </summary>
public sealed class ZipProjectStore : IDisposable
{
    // All current entry data; reads and writes operate on this dictionary, not on
    // a ZipArchive.  Keys are lower-case entry paths (e.g. "scenes/lobby.jpg").
    private readonly Dictionary<string, byte[]> _entries =
        new(StringComparer.OrdinalIgnoreCase);

    // Stable across saves — used to key BitmapCache entries so decoded bitmaps
    // survive a SaveToFile cycle without forcing a full re-decode.
    private readonly Guid _id = Guid.NewGuid();

    public string? FilePath { get; private set; }
    public bool IsOnDisk => FilePath != null;

    private ZipProjectStore(string? filePath) => FilePath = filePath;

    // ── Factory ───────────────────────────────────────────────────────────────

    public static ZipProjectStore CreateEmpty() => new(filePath: null);

    /// <summary>
    /// Reads every entry from the ZIP on disk into memory, then closes the archive.
    /// Subsequent reads and writes operate entirely on the in-memory dictionary.
    /// </summary>
    public static ZipProjectStore OpenFromFile(string path)
    {
        var store = new ZipProjectStore(filePath: path);
        var raw   = File.ReadAllBytes(path);
        using var ms      = new MemoryStream(raw, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        foreach (var entry in archive.Entries)
        {
            using var src = entry.Open();
            using var buf = new MemoryStream((int)Math.Max(entry.Length, 0));
            src.CopyTo(buf);
            store._entries[entry.FullName] = buf.ToArray();
        }
        return store;
    }

    // ── Manifest ──────────────────────────────────────────────────────────────

    public string? GetManifestYaml()
    {
        if (!_entries.TryGetValue("tour.yaml", out var bytes)) return null;
        return Encoding.UTF8.GetString(bytes);
    }

    public void PutManifestYaml(string yaml)
    {
        // No BOM — some YAML parsers choke on it.
        _entries["tour.yaml"] =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(yaml);
    }

    // ── Images ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The entry key an image for <paramref name="sceneId"/> is stored under, e.g.
    /// <c>scenes/lobby.jpg</c>.  <paramref name="ext"/> includes the leading dot.
    /// </summary>
    public static string ImageKeyFor(string sceneId, string ext)
        => $"scenes/{sceneId}{(ext ?? "").ToLowerInvariant()}";

    /// <summary>
    /// Copies an image from <paramref name="source"/> into the store under
    /// <c>scenes/&lt;sceneId&gt;&lt;ext&gt;</c>.  Removes any prior entry for this scene
    /// regardless of extension.  Returns the entry key, e.g. <c>scenes/lobby.jpg</c>.
    /// </summary>
    public string PutImage(string sceneId, string ext, Stream source)
    {
        // Drop any pre-existing image for this scene (may be a different extension).
        foreach (var old in _entries.Keys
            .Where(k => k.StartsWith($"scenes/{sceneId}.", StringComparison.OrdinalIgnoreCase))
            .ToList())
            _entries.Remove(old);

        var key = ImageKeyFor(sceneId, ext);
        using var buf = new MemoryStream();
        source.CopyTo(buf);
        _entries[key] = buf.ToArray();
        return key;
    }

    /// <summary>
    /// Returns the image data as a seekable <see cref="MemoryStream"/> wrapping the
    /// stored bytes (no copy), or <see langword="null"/> if the entry is absent.
    /// Callers should dispose the stream; it does not affect the stored bytes.
    /// </summary>
    public Stream? GetImageStream(string key)
    {
        if (!_entries.TryGetValue(key, out var bytes)) return null;
        return new MemoryStream(bytes, writable: false);
    }

    public void DeleteImage(string key) => _entries.Remove(key);

    // ── Attachments ───────────────────────────────────────────────────────────

    /// <summary>Folder (key prefix) attachment files are stored under.</summary>
    public const string AttachmentPrefix = "attachments/";

    /// <summary>
    /// A fresh, unique entry key for an attached file, e.g.
    /// <c>attachments/1a2b3c4d-brochure.pdf</c>.  The random prefix keeps two files
    /// with the same name apart; the name is reduced to archive- and URL-safe characters.
    /// </summary>
    public static string NewAttachmentKey(string fileName)
    {
        var name = Path.GetFileName(fileName ?? "");
        var safe = new string(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray());
        if (string.IsNullOrEmpty(safe.Trim('.', '_'))) safe = "file";
        return $"{AttachmentPrefix}{Guid.NewGuid():N}"[..(AttachmentPrefix.Length + 8)] + "-" + safe;
    }

    /// <summary>
    /// Returns the stored bytes for <paramref name="key"/> (the live array, not a copy —
    /// treat it as read-only), or null if absent.  Lets undo steps keep a removed or
    /// replaced image alive without duplicating it.
    /// </summary>
    public byte[]? GetImageBytes(string key)
        => _entries.TryGetValue(key, out var bytes) ? bytes : null;

    /// <summary>
    /// Stores <paramref name="bytes"/> under exactly <paramref name="key"/>
    /// (e.g. <c>scenes/lobby.jpg</c>), replacing any existing entry.  Unlike
    /// <see cref="PutImage"/> this does not touch other extensions of the same scene.
    /// </summary>
    public void PutImageBytes(string key, byte[] bytes)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(bytes);
        _entries[key] = bytes;
    }

    /// <summary>
    /// Returns the byte length of the stored image entry, or null if not found.
    /// For images stored without compression this equals the original file size.
    /// </summary>
    public long? GetImageEntrySize(string key)
        => _entries.TryGetValue(key, out var bytes) ? bytes.Length : null;

    /// <summary>
    /// Returns a stable <see cref="BitmapCache"/> key for <paramref name="entryKey"/>
    /// that is unique to this store instance.
    /// </summary>
    public string CacheKeyFor(string entryKey) => $"zkp:{_id}/{entryKey}";

    // ── Persistence ───────────────────────────────────────────────────────────

    /// <summary>
    /// Writes all current entries to a brand-new ZIP on disk via a temp-file rename,
    /// then updates <see cref="FilePath"/>.  The dictionary is the authoritative source;
    /// the on-disk file is always composed fresh from it.
    /// </summary>
    /// <param name="include">
    /// Optional filter: entries it rejects are left out of the file but stay in memory
    /// (attachments no marker refers to any more — undo could still bring them back).
    /// </param>
    public void SaveToFile(string path, Func<string, bool>? include = null)
    {
        var tmp = path + ".tmp";
        using (var fs      = File.Create(tmp))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
        {
            foreach (var (key, bytes) in _entries)
            {
                if (include != null && !include(key)) continue;
                // Images are already compressed; only the manifest benefits from deflate.
                var level = key.StartsWith("scenes/", StringComparison.OrdinalIgnoreCase)
                    ? CompressionLevel.NoCompression
                    : CompressionLevel.Fastest;
                var entry = archive.CreateEntry(key, level);
                using var dest = entry.Open();
                dest.Write(bytes);
            }
        }
        File.Move(tmp, path, overwrite: true);
        FilePath = path;
    }

    /// <summary>What the archive currently holds in memory, by kind of entry.</summary>
    /// <param name="OtherBytes">Everything that is not a scene image: manifest, attachments, icons.</param>
    public readonly record struct StoreStats(
        int ImageCount, long ImageBytes, int OtherCount, long OtherBytes)
    {
        public long TotalBytes => ImageBytes + OtherBytes;
    }

    /// <summary>
    /// Counts and raw sizes of the entries currently held in memory, split into
    /// scene images and everything else.
    /// </summary>
    public StoreStats GetStats()
    {
        int images = 0, others = 0;
        long imageBytes = 0, otherBytes = 0;
        foreach (var (key, data) in _entries)
        {
            if (key.StartsWith("scenes/", StringComparison.OrdinalIgnoreCase))
            {
                images++;
                imageBytes += data.Length;
            }
            else
            {
                others++;
                otherBytes += data.Length;
            }
        }
        return new StoreStats(images, imageBytes, others, otherBytes);
    }

    // ── Lifetime ──────────────────────────────────────────────────────────────

    public void Dispose() => _entries.Clear();
}
