using System.ComponentModel;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Styling;
using Devolutions.AvaloniaTheme.DevExpress;
using Devolutions.AvaloniaTheme.MacOS;
using Zenkei.Controls;

namespace Zenkei.Services;

/// <summary>
/// Manages user preferences: loads from and saves to %LocalAppData%\Zenkei\settings.json.
/// Call Load() before creating MainWindow, then Apply() to push settings to the running app.
/// </summary>
public static class SettingsService
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Zenkei", "settings.json");

    /// <summary>Longest File ▸ Open Recent list that is kept.</summary>
    public const int MaxRecentFiles = 10;

    public static AppSettings Current { get; private set; } = new();

    // True once Load() has run.  Until then the settings are in-memory defaults and
    // background bookkeeping (the recent-files list) must not write them to disk —
    // that would replace the user's real settings with defaults.  This is also what
    // keeps test runs from touching %LocalAppData%.
    private static bool _loaded;

    /// <summary>Raised after the recent-files list changed.</summary>
    public static event Action? RecentFilesChanged;

    public static void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch { Current = new(); }

        // Older settings files have no list; a hand-edited one may hold nulls.
        Current.RecentFiles = (Current.RecentFiles ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Take(MaxRecentFiles)
            .ToList();
        _loaded = true;
    }

    /// <summary>Moves <paramref name="path"/> to the top of the recent-files list.</summary>
    public static void AddRecentFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return; } // not a usable path; nothing to remember

        var list = Current.RecentFiles ??= [];
        list.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, full);
        if (list.Count > MaxRecentFiles)
            list.RemoveRange(MaxRecentFiles, list.Count - MaxRecentFiles);
        PersistRecentFiles();
    }

    /// <summary>Drops <paramref name="path"/> from the recent-files list (e.g. the file is gone).</summary>
    public static void RemoveRecentFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Current.RecentFiles == null) return;
        if (Current.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0)
            PersistRecentFiles();
    }

    public static void ClearRecentFiles()
    {
        if (Current.RecentFiles is not { Count: > 0 }) return;
        Current.RecentFiles.Clear();
        PersistRecentFiles();
    }

    private static void PersistRecentFiles()
    {
        TrySave();
        RecentFilesChanged?.Invoke();
    }

    /// <summary>
    /// Saves settings that the app updates on its own (recent files, last export
    /// choices).  Does nothing before <see cref="Load"/> has run, and never throws:
    /// losing such bookkeeping is harmless, breaking Open/Save/Export over it is not.
    /// </summary>
    public static void TrySave()
    {
        if (!_loaded) return;
        try { Save(); } catch { /* best effort */ }
    }

    public static void Save()
    {
        var dir = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(SettingsPath,
            JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Apply all current settings to the running Avalonia application.</summary>
    public static void Apply()
    {
        ApplyThemeVariant();
        ApplyLookAndFeel();
        BitmapCache.MaxEditorHeight = Current.BitmapCacheMaxHeight;
    }

    public static void ApplyThemeVariant()
    {
        if (Application.Current == null) return;
        Application.Current.RequestedThemeVariant = Current.ThemeVariant switch
        {
            ThemeVariantSetting.Light  => ThemeVariant.Light,
            ThemeVariantSetting.System => ThemeVariant.Default,
            _                          => ThemeVariant.Dark,
        };
    }

    /// <summary>
    /// Switches the theme package at runtime by managing Application.Styles.
    /// DockFluentTheme stays in App.axaml always — dock chrome always looks Fluent.
    /// Cupertino (MacOS) and DevExpress layers are added/removed dynamically on top.
    /// </summary>
    /// <summary>
    /// Applies Look &amp; Feel at startup only; Look &amp; Feel changes at runtime
    /// require a restart (handled by SettingsWindow).
    /// </summary>
    public static void ApplyLookAndFeel()
    {
        if (Application.Current == null) return;
        var styles = Application.Current.Styles;

        IStyle? theme = Current.LookAndFeel switch
        {
            LookAndFeel.Cupertino  => InitTheme(new DevolutionsMacOsTheme()),
            LookAndFeel.DevExpress => InitTheme(new DevolutionsDevExpressTheme()),
            _                      => null,
        };

        if (theme != null)
            styles.Add(theme);
    }

    // Devolutions themes implement ISupportInitialize; their embedded AXAML styles are
    // only added to the Styles collection inside EndInit() — calling new T() alone
    // produces an empty Styles object and nothing is applied at runtime.
    private static T InitTheme<T>(T theme) where T : ISupportInitialize, IStyle
    {
        theme.BeginInit();
        theme.EndInit();
        return theme;
    }
}
