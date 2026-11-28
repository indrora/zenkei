using Zenkei.Storage;

namespace Zenkei.Models;

public class TourDocument
{
    public TourInfo Information { get; set; } = new();
    public TourDefaults Default { get; set; } = new();

    /// <summary>Whole-viewer behaviour (controls, mouse and keyboard); not overridden per scene.</summary>
    public TourViewerOptions Viewer { get; set; } = new();

    // Keyed by scene ID.
    public Dictionary<string, Scene> Scenes { get; set; } = [];

    // Named icons: name → file path (relative to tour file, or store key).
    public Dictionary<string, string> Icons { get; set; } = [];

    // Set for .zkp projects; null for legacy loose-file .yml projects.
    public ZipProjectStore? Store { get; set; }

    // Runtime-only save path for .yml (loose-file) mode.
    // For .zkp, the path lives inside Store.FilePath.
    public string? FilePath { get; set; }

    /// <summary>The current save path regardless of format (ZIP or legacy YAML).</summary>
    public string? CurrentPath => Store?.FilePath ?? FilePath;
}
