namespace Zenkei.Services;

public enum ThemeVariantSetting { Dark, Light, System }

/// <summary>
/// Look-and-feel theme package.
/// Fluent = Avalonia Fluent Design (default).
/// Cupertino = Devolutions macOS-style theme (Devolutions.AvaloniaTheme.MacOS).
/// DevExpress = Devolutions DevExpress-style theme (Devolutions.AvaloniaTheme.DevExpress).
/// </summary>
public enum LookAndFeel { Fluent, Cupertino, DevExpress }

/// <summary>Controls what metadata is displayed in the scene Properties panel.</summary>
public enum ImageInfoStyle
{
    /// JPEG, 24.3 MB, 20000×10000
    MbAndDimensions,
    /// JPEG, 25,497,600 B, 200.0 MP
    BytesAndMegapixels,
    /// JPEG, 20000×10000
    DimensionsOnly,
}

public class AppSettings
{
    public ThemeVariantSetting ThemeVariant  { get; set; } = ThemeVariantSetting.Dark;
    public LookAndFeel         LookAndFeel   { get; set; } = LookAndFeel.Fluent;
    /// <summary>Max pixel height for editor thumbnail decode (BitmapCache).</summary>
    public int  BitmapCacheMaxHeight         { get; set; } = 2048;
    /// <summary>Decode and cache all scene images in the background after opening a project.</summary>
    public bool PreCacheOnOpen               { get; set; } = true;

    // ── Image info display ────────────────────────────────────────────────────
    /// <summary>Which metadata fields to show in the Properties image info row.</summary>
    public ImageInfoStyle ImageInfoStyle     { get; set; } = ImageInfoStyle.MbAndDimensions;

    // ── Import transcoding ────────────────────────────────────────────────────
    /// <summary>Transcode non-JPEG images to JPEG when importing into the project.</summary>
    public bool TranscodeToJpeg             { get; set; } = false;
    /// <summary>JPEG quality used when TranscodeToJpeg is true (1–100).</summary>
    public int  JpegQuality                 { get; set; } = 85;
}
