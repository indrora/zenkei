using System.ComponentModel;

namespace Zenkei.Services;

public enum ThemeVariantSetting
{
    [Description("Dark")]   Dark,
    [Description("Light")]  Light,
    [Description("System")] System,
}

/// <summary>
/// Look-and-feel theme package.
/// Fluent = Avalonia's Fluent 2 theme (default).
/// Cupertino = Devolutions macOS-style theme (Devolutions.AvaloniaTheme.MacOS).
/// DevExpress = Devolutions DevExpress-style theme (Devolutions.AvaloniaTheme.DevExpress).
/// </summary>
public enum LookAndFeel
{
    [Description("Fluent")]     Fluent,
    [Description("Cupertino")]  Cupertino,
    [Description("DevExpress")] DevExpress,
}

/// <summary>
/// Colours of the docked panels (Explorer, Properties, Output, document tabs): one of
/// the Dock library's IDE presets.  Each has a light and a dark version; the one that
/// matches the application theme is used.
/// </summary>
public enum DockThemeSetting
{
    /// <summary>No preset: the Dock theme's own colours.</summary>
    [Description("Default")] Default,
    [Description("Rider")]   Rider,
    [Description("VS Code")] VsCode,
}

/// <summary>Controls what metadata is displayed in the scene Properties panel.</summary>
public enum ImageInfoStyle
{
    [Description("MB and Dimensions")]    MbAndDimensions,
    [Description("Bytes and Megapixels")] BytesAndMegapixels,
    [Description("Dimensions Only")]      DimensionsOnly,
}

public class AppSettings
{
    public ThemeVariantSetting ThemeVariant  { get; set; } = ThemeVariantSetting.Dark;
    public LookAndFeel         LookAndFeel   { get; set; } = LookAndFeel.Fluent;
    /// <summary>Colour preset for the docked panels; follows the theme's light / dark.</summary>
    public DockThemeSetting    DockTheme     { get; set; } = DockThemeSetting.Rider;
    /// <summary>Max pixel height for editor thumbnail decode (BitmapCache).</summary>
    public int  BitmapCacheMaxHeight         { get; set; } = 2048;
    /// <summary>Decode and cache all scene images in the background after opening a project.</summary>
    public bool PreCacheOnOpen               { get; set; } = true;
    /// <summary>
    /// Only pre-cache images with at least this many megapixels; 0 pre-caches all.
    /// Small images decode fast enough on first view that warming them is wasted work.
    /// </summary>
    public double PreCacheMinMegapixels      { get; set; } = 0;

    // ── Canvas ────────────────────────────────────────────────────────────────
    /// <summary>
    /// Draw what visitors can see (view limits, opening field of view) over the panorama
    /// in the editor canvas.  View ▸ Show Visible Area.  The yaw/pitch map in Properties
    /// always shows it.
    /// </summary>
    public bool ShowViewFrameOnCanvas       { get; set; } = true;

    // ── Image info display ────────────────────────────────────────────────────
    /// <summary>Which metadata fields to show in the Properties image info row.</summary>
    public ImageInfoStyle ImageInfoStyle     { get; set; } = ImageInfoStyle.MbAndDimensions;

    // ── Import transcoding ────────────────────────────────────────────────────
    /// <summary>Transcode non-JPEG images to JPEG when importing into the project.</summary>
    public bool TranscodeToJpeg             { get; set; } = false;
    /// <summary>JPEG quality used when TranscodeToJpeg is true (1–100).</summary>
    public int  JpegQuality                 { get; set; } = 85;

    // ── Export dialog: last used choices ──────────────────────────────────────
    /// <summary>Scale exported panoramas down to this width; null = keep originals.</summary>
    public int? ExportMaxImageWidth         { get; set; }
    /// <summary>JPEG quality for exported panoramas that are scaled down (1–100).</summary>
    public int  ExportJpegQuality           { get; set; } = 90;
    public bool ExportAutoLoad              { get; set; } = true;
    public bool ExportSceneList             { get; set; } = true;
    public bool ExportTiles                 { get; set; } = false;
    public bool ExportScenePreviews         { get; set; } = true;
    public bool ExportOpenFolderWhenDone    { get; set; } = true;

    // ── File ▸ Open Recent ────────────────────────────────────────────────────
    /// <summary>Full paths of recently opened/saved projects, most recent first.</summary>
    public List<string> RecentFiles         { get; set; } = [];
}
