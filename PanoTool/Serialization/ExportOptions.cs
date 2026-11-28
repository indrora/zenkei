namespace Zenkei.Serialization;

/// <summary>
/// Choices that shape an exported tour.  The defaults are what
/// <c>zenkei &lt;project&gt; --export &lt;dir&gt;</c> uses.
/// </summary>
public sealed record ExportOptions
{
    /// <summary>Smallest value accepted for <see cref="MaxImageWidth"/>.</summary>
    public const int MinImageWidth = 512;

    /// <summary>
    /// Panoramas wider than this many pixels are scaled down (and re-encoded as JPEG)
    /// on export; null keeps every image exactly as stored in the project.
    /// Smaller images are never enlarged.
    /// </summary>
    public int? MaxImageWidth { get; init; }

    /// <summary>JPEG quality (1–100) for images that are scaled down or cut into tiles.</summary>
    public int JpegQuality { get; init; } = 90;

    /// <summary>
    /// Export each panorama as a pyramid of small tiles (Pannellum "multires") instead
    /// of one big image.  Visitors then download only what they look at, at the detail
    /// they need — much faster for large panoramas, at the cost of many more files and
    /// a slower export.
    /// </summary>
    public bool Tiles { get; init; }

    /// <summary>
    /// Load the first panorama as soon as the page opens, instead of showing
    /// Pannellum's "Click to Load Panorama" button first.
    /// </summary>
    public bool AutoLoad { get; init; } = true;

    /// <summary>
    /// Add a scene list (with thumbnails) to the page so visitors can jump to any
    /// scene.  Left out automatically for a tour with a single scene.
    /// </summary>
    public bool SceneList { get; init; } = true;

    /// <summary>Show a small picture of the destination when hovering a scene link.</summary>
    public bool ScenePreviews { get; init; } = true;

    public static ExportOptions Default { get; } = new();

    /// <summary>A copy with every value forced into its valid range.</summary>
    public ExportOptions Normalized() => this with
    {
        MaxImageWidth = MaxImageWidth is { } w ? Math.Max(MinImageWidth, w) : null,
        JpegQuality   = Math.Clamp(JpegQuality, 1, 100),
    };
}

/// <summary>What the export dialog hands back: where to export, how, and what to do afterwards.</summary>
/// <param name="OutputDirectory">Folder the tour is written to (created if missing).</param>
/// <param name="OpenFolderWhenDone">Show the folder in the file manager after a successful export.</param>
public sealed record ExportRequest(string OutputDirectory, ExportOptions Options, bool OpenFolderWhenDone);
