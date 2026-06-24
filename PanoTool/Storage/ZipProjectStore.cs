using System.IO.Compression;
using System.Text;

namespace Zenkei.Storage;

/// <summary>
/// In-memory ZIP archive that backs a .zkp project file.
///
/// The archive lives entirely in RAM from creation until an explicit Save,
/// so users can work without choosing a save location up-front.
///
/// Layout inside the archive:
///   tour.yaml          – serialised TourDocument manifest
///   scenes/&lt;id&gt;.ext   – panorama images keyed by scene ID
/// </summary>
public sealed class ZipProjectStore : IDisposable
{
    private MemoryStream _ms;
    private ZipArchive _archive;

    // Stable across saves — used to key BitmapCache entries so they survive
    // a SaveToFile/reopen cycle without forcing a full re-decode.
    private readonly Guid _id = Guid.NewGuid();

    public string? FilePath { get; private set; }
    public bool IsOnDisk => FilePath != null;

    private ZipProjectStore(MemoryStream ms, ZipArchive archive, string? filePath)
    {
        _ms      = ms;
        _archive = archive;
        FilePath = filePath;
    }

    // ── Factory ───────────────────────────────────────────────────────────────

    public static ZipProjectStore CreateEmpty()
    {
        var ms      = new MemoryStream();
        var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true);
        return new ZipProjectStore(ms, archive, filePath: null);
    }

    public static ZipProjectStore OpenFromFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var ms    = new MemoryStream(bytes.Length);
        ms.Write(bytes, 0, bytes.Length);
        ms.Position = 0;
        var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true);
        return new ZipProjectStore(ms, archive, filePath: path);
    }

    // ── Manifest ──────────────────────────────────────────────────────────────

    public string? GetManifestYaml()
    {
        var entry = _archive.GetEntry("tour.yaml");
        if (entry == null) return null;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public void PutManifestYaml(string yaml)
    {
        _archive.GetEntry("tour.yaml")?.Delete();
        var entry = _archive.CreateEntry("tour.yaml", CompressionLevel.Fastest);
        // No BOM — some YAML parsers choke on it
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(yaml);
    }

    // ── Images ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Copies an image from <paramref name="source"/> into the archive under
    /// <c>scenes/&lt;sceneId&gt;&lt;ext&gt;</c>.  Removes any prior entry for this scene
    /// regardless of extension.  Returns the entry key, e.g. <c>scenes/lobby.jpg</c>.
    /// </summary>
    public string PutImage(string sceneId, string ext, Stream source)
    {
        // Remove any prior image for this scene, regardless of extension.
        foreach (var old in _archive.Entries
            .Where(e => e.FullName.StartsWith($"scenes/{sceneId}.", StringComparison.OrdinalIgnoreCase))
            .ToList())
            old.Delete();

        var key   = $"scenes/{sceneId}{ext.ToLowerInvariant()}";
        // NoCompression: JPEG/PNG/WebP are already compressed; deflating adds latency for no gain.
        var entry = _archive.CreateEntry(key, CompressionLevel.NoCompression);
        using var dest = entry.Open();
        source.CopyTo(dest);
        return key;
    }

    /// <summary>
    /// Returns a copy of the image data as a seekable <see cref="MemoryStream"/>,
    /// or <see langword="null"/> if the entry is not present.
    /// </summary>
    public Stream? GetImageStream(string key)
    {
        var entry = _archive.GetEntry(key);
        if (entry == null) return null;

        // Copy to a fresh MemoryStream so callers get a seekable, independently-owned stream.
        var copy = new MemoryStream((int)entry.Length);
        using var src = entry.Open();
        src.CopyTo(copy);
        copy.Position = 0;
        return copy;
    }

    public void DeleteImage(string key) => _archive.GetEntry(key)?.Delete();

    /// <summary>
    /// Returns the uncompressed byte length of the stored image entry, or null if not found.
    /// Images are stored without compression, so this equals the original file size.
    /// </summary>
    public long? GetImageEntrySize(string key) => _archive.GetEntry(key)?.Length;

    /// <summary>
    /// Returns a stable <see cref="BitmapCache"/> key for <paramref name="entryKey"/>
    /// that is unique to this store instance.
    /// </summary>
    public string CacheKeyFor(string entryKey) => $"zkp:{_id}/{entryKey}";

    // ── Persistence ───────────────────────────────────────────────────────────

    /// <summary>
    /// Writes the archive to disk atomically via a temp-file rename and updates
    /// <see cref="FilePath"/>.  The store remains open for continued editing.
    /// </summary>
    public void SaveToFile(string path)
    {
        // Dispose finalises the archive (writes the central directory to the stream).
        _archive.Dispose();
        var bytes = _ms.ToArray();
        _ms.Dispose();

        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
        FilePath = path;

        // Reopen so editing can continue after saving.
        _ms      = new MemoryStream(bytes.Length);
        _ms.Write(bytes, 0, bytes.Length);
        _ms.Position = 0;
        _archive = new ZipArchive(_ms, ZipArchiveMode.Update, leaveOpen: true);
    }

    public void Dispose()
    {
        _archive.Dispose();
        _ms.Dispose();
    }
}
