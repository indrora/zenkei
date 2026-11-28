using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Zenkei.Localization;
using Zenkei.Services;

namespace Zenkei.ViewModels;

/// <summary>
/// Holds an editable working copy of AppSettings for the Preferences dialog.
/// Writes back to SettingsService.Current and applies live only on Commit().
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    // ── Language ──────────────────────────────────────────────────────────────
    /// <summary>The languages on offer; the first entry (empty code) follows the system.</summary>
    public IReadOnlyList<LanguageInfo> Languages { get; }

    [ObservableProperty] private LanguageInfo _language;

    // ── Appearance ────────────────────────────────────────────────────────────
    [ObservableProperty] private ThemeVariantSetting _themeVariant;
    [ObservableProperty] private LookAndFeel _lookAndFeel;
    [ObservableProperty] private DockThemeSetting _dockTheme;

    // ── Performance ───────────────────────────────────────────────────────────
    // NumericUpDown.Value is decimal? — keep as decimal here, convert to int on commit.
    [ObservableProperty] private decimal _bitmapCacheMaxHeight;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreCacheThresholdEnabled))]
    private bool _preCacheOnOpen;

    // Megapixels; 0 = pre-cache every image.
    [ObservableProperty] private decimal _preCacheMinMegapixels;

    /// <summary>True when the threshold spinner should be interactive.</summary>
    public bool PreCacheThresholdEnabled => PreCacheOnOpen;

    // ── Scene info display ────────────────────────────────────────────────────
    [ObservableProperty] private ImageInfoStyle _imageInfoStyle;

    // ── Import transcoding ────────────────────────────────────────────────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(JpegQualityEnabled))]
    private bool _transcodeToJpeg;

    // NumericUpDown.Value is decimal?
    [ObservableProperty] private decimal _jpegQuality;

    /// <summary>True when the quality spinner should be interactive.</summary>
    public bool JpegQualityEnabled => TranscodeToJpeg;

    // ── Enum collections for combo boxes ─────────────────────────────────────
    public IEnumerable<ThemeVariantSetting> ThemeVariants   => Enum.GetValues<ThemeVariantSetting>();
    public IEnumerable<LookAndFeel>         LookAndFeels    => Enum.GetValues<LookAndFeel>();
    public IEnumerable<DockThemeSetting>    DockThemes      => Enum.GetValues<DockThemeSetting>();
    public IEnumerable<ImageInfoStyle>      ImageInfoStyles => Enum.GetValues<ImageInfoStyle>();

    public SettingsViewModel()
    {
        var s = SettingsService.Current;
        Languages = [new LanguageInfo("", T(S.SystemDefault)), .. Localization.Loc.Available()];
        _language = Languages.FirstOrDefault(l => l.Code.Equals(s.Language ?? "", StringComparison.OrdinalIgnoreCase))
                    ?? Languages[0];
        _themeVariant       = s.ThemeVariant;
        _lookAndFeel        = s.LookAndFeel;
        _dockTheme          = s.DockTheme;
        _bitmapCacheMaxHeight = s.BitmapCacheMaxHeight;
        _preCacheOnOpen     = s.PreCacheOnOpen;
        _preCacheMinMegapixels = (decimal)Math.Clamp(s.PreCacheMinMegapixels, 0, 1000);
        _imageInfoStyle     = s.ImageInfoStyle;
        _transcodeToJpeg    = s.TranscodeToJpeg;
        _jpegQuality        = s.JpegQuality;
    }

    /// <summary>Persist the working copy and apply to the running application.</summary>
    public void Commit()
    {
        var s = SettingsService.Current;
        s.Language            = Language?.Code ?? "";
        s.ThemeVariant        = ThemeVariant;
        s.LookAndFeel         = LookAndFeel;
        s.DockTheme           = DockTheme;
        s.BitmapCacheMaxHeight = (int)BitmapCacheMaxHeight;
        s.PreCacheOnOpen      = PreCacheOnOpen;
        s.PreCacheMinMegapixels = (double)Math.Clamp(PreCacheMinMegapixels, 0, 1000);
        s.ImageInfoStyle      = ImageInfoStyle;
        s.TranscodeToJpeg     = TranscodeToJpeg;
        s.JpegQuality         = (int)Math.Clamp(JpegQuality, 1, 100);
        SettingsService.Save();
        SettingsService.Apply();
    }
}
