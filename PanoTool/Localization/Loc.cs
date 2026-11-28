using System.Globalization;
using System.Runtime.CompilerServices;
using RentADeveloper.ResXLocalization;
using RentADeveloper.ResXLocalization.MessageFormat;
using Zenkei.Resources;
using Zenkei.Services;

namespace Zenkei.Localization;

/// <summary>A language the user can choose in Preferences.</summary>
/// <param name="Code">Culture name ("de", "pt-BR"); "en" is the built-in English.</param>
/// <param name="Name">The language's own name for itself.</param>
public sealed record LanguageInfo(string Code, string Name);

/// <summary>
/// The application's text, in the user's language.
///
/// The text lives in <c>Resources/Strings.resx</c> (English) and, for a translation,
/// <c>Strings.&lt;culture&gt;.resx</c> beside it.  The ResXLocalization library does the
/// looking-up and generates a typed key per entry — <c>StringsKeys</c>, imported in
/// every file as <c>S</c> — so a misspelt key does not compile.  This class is only the
/// short way to it from code (its functions are imported in every file too):
/// <code>
/// Title = T(S.OpenFailed);                          // plain text
/// Text  = T(S.ExportingScenes, done, total);        // "Exporting {0}/{1} scenes…"
/// Text  = T(S.SceneCount, n);                       // "{0, plural, one {# scene} other {# scenes}}"
/// Text  = T(S.DecodedBitmapsMB, live, Fmt(bytes / Mb, "F1")); // numbers with a fixed format
/// </code>
/// XAML uses the library directly: <c>{l:Localize {x:Static res:StringsKeys.Open}}</c>.
///
/// Values are ICU MessageFormat patterns: <c>{0}</c> places an argument, plurals are
/// written as above, a literal apostrophe is doubled (<c>''</c>), and there are no .NET
/// format specifiers (<c>{0:F1}</c>) — format such a number with <see cref="Fmt"/> and
/// pass the result.
///
/// The language is chosen once, at start-up (<see cref="Apply"/>): much of the interface
/// is built in code and keeps the text it was built with.
/// </summary>
public static class Loc
{
    /// <summary>Code of the built-in language, the one in <c>Strings.resx</c>.</summary>
    public const string English = "en";

    /// <summary>
    /// Runs when the assembly is loaded, so every route to a string — code, XAML, an
    /// attribute read by the property grid, a test — finds the library set up.
    /// </summary>
#pragma warning disable CA2255 // an application, not a library: nothing else loads this module
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize()
    {
        var localizer = Localizer.Current;
        localizer.RegisterResourceManager(StringsKeys.ResourceManager);
        localizer.UseMessageFormat(); // ICU patterns: plurals that work in any language
        localizer.LookupFailed += (_, e) =>
        {
            // The library shows "!key!" in place of the text; say why in the log.
            if (e?.Failure is not { } f) return;
            AppLog.Warn($"Text '{f.Key}' ({f.Culture?.Name}): {f.Reason}" +
                        (f.Exception != null ? $": {f.Exception.Message}" : ""));
        };
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(PseudoVariable)))
            Pseudo = true;
    }

    // ── Pseudo-localisation ───────────────────────────────────────────────────

    /// <summary>Set this environment variable (to anything) to start with <see cref="Pseudo"/> on.</summary>
    public const string PseudoVariable = "ZENKEI_PSEUDO";

    private static IMessageFormatter? _plainFormatter;

    /// <summary>
    /// When on, every text that comes from the resources is shown ⟦in brackets⟧.  What
    /// is left without them on screen was written straight into the program and would
    /// stay English in a translation — the quick way to find such text.
    /// </summary>
    public static bool Pseudo
    {
        get => _plainFormatter != null;
        set
        {
            if (value == Pseudo) return;
            var localizer = Localizer.Current;
            if (value)
            {
                _plainFormatter = localizer.MessageFormatter;
                localizer.MessageFormatter = new BracketingFormatter(_plainFormatter);
            }
            else
            {
                localizer.MessageFormatter = _plainFormatter!;
                _plainFormatter = null;
            }
        }
    }

    /// <summary>Formats as the formatter it wraps does, then brackets the result.</summary>
    private sealed class BracketingFormatter(IMessageFormatter inner) : IMessageFormatter
    {
        public string Format(string pattern, MessageArguments arguments, CultureInfo culture) =>
            "⟦" + inner.Format(pattern, arguments, culture) + "⟧";
    }

    // ── Getting text ──────────────────────────────────────────────────────────

    /// <summary>The text for <paramref name="key"/>.</summary>
    public static string T(ResourceKey key) => Localizer.Current.Get(key);

    /// <summary>
    /// The text for <paramref name="key"/> with <paramref name="args"/> put in its
    /// placeholders (<c>{0}</c>, <c>{1}</c>, …).  Pass a count as a number so a plural
    /// pattern can choose its form.
    /// </summary>
    public static string T(ResourceKey key, params object?[] args) =>
        args is { Length: > 0 }
            ? Localizer.Current.Get(key, MessageArguments.FromValues(args!))
            : Localizer.Current.Get(key);

    /// <summary>The text for an enum value: the entry named <c>Enum_&lt;Type&gt;_&lt;Member&gt;</c>.</summary>
    public static string T(Enum value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Localizer.Current.Get(value, resourceManager: StringsKeys.ResourceManager);
    }

    /// <summary>
    /// The text for a key given by name, for the places that can only hold a constant
    /// (attributes): <c>[LocalizedDisplayName(nameof(S.Prop_Title))]</c>.
    /// </summary>
    public static string ByName(string keyName) =>
        string.IsNullOrEmpty(keyName)
            ? ""
            : Localizer.Current.Get(keyName, resourceManager: StringsKeys.ResourceManager);

    /// <summary>The text for a key given by name, or null when there is no such entry (nothing is logged).</summary>
    public static string? TryByName(string? keyName)
    {
        if (string.IsNullOrEmpty(keyName)) return null;
        try
        {
            // Asked of the resources directly: the library treats a miss as a failure.
            return StringsKeys.ResourceManager.GetString(keyName, CultureInfo.InvariantCulture) == null
                ? null
                : ByName(keyName);
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// A number (or date) written the way the user's region writes it, with a .NET
    /// format: <c>Fmt(1.5, "F1")</c>.  For the arguments of <see cref="T(ResourceKey, object?[])"/>
    /// that need more than the plain value.
    /// </summary>
    public static string Fmt(IFormattable value, string format) =>
        value?.ToString(format, CultureInfo.CurrentCulture) ?? "";

    // ── Choosing the language ─────────────────────────────────────────────────

    /// <summary>
    /// Every language on offer: English first, then the translations built into the
    /// program (one per <c>Strings.&lt;culture&gt;.resx</c>), by name.
    /// </summary>
    public static IReadOnlyList<LanguageInfo> Available()
    {
        var found = new Dictionary<string, LanguageInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var culture in Localizer.Current.GetAvailableCultures(StringsKeys.ResourceManager))
            {
                // The neutral resources are the English ones.
                if (culture == null || string.IsNullOrEmpty(culture.Name)) continue;
                found[culture.Name] = new LanguageInfo(culture.Name, Capitalised(culture));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"The list of translations could not be read: {ex.Message}");
        }
        found.Remove(English);

        var list = new List<LanguageInfo> { new(English, "English") };
        list.AddRange(found.Values.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase));
        return list;

        // Many languages write their own name without a capital ("français"); in a list
        // of languages each stands alone, as a title.
        static string Capitalised(CultureInfo c) =>
            c.NativeName.Length == 0 ? c.Name : c.TextInfo.ToUpper(c.NativeName[0]) + c.NativeName[1..];
    }

    /// <summary>
    /// Makes <paramref name="code"/> the language of the application, or the system's
    /// language when it is null or empty.  A language without a translation shows
    /// English (the resources fall back: "de-AT" → "de" → English).  Number and date
    /// formats stay the system's: they are a matter of region, not of language.
    /// Call before any window is created: text already on screen does not change.
    /// </summary>
    /// <returns>The culture now in use.</returns>
    public static CultureInfo Apply(string? code)
    {
        var culture = CultureInfo.CurrentUICulture;
        if (!string.IsNullOrWhiteSpace(code))
        {
            try { culture = CultureInfo.GetCultureInfo(code.Trim()); }
            catch (CultureNotFoundException)
            {
                AppLog.Warn($"Unknown language '{code}' in the settings; using the system's.");
            }
        }

        Localizer.Current.CurrentCulture = culture;
        // Libraries with text of their own (the property grid, the framework) follow these.
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        // The property grid has a few texts of its own (its search box, its headings)
        // and its own translations of them; ask it to follow where it has one.
        try { Avalonia.PropertyGrid.Services.LocalizationService.Default.SelectCulture(culture.Name); }
        catch (Exception ex) { AppLog.Warn($"The property grid has no '{culture.Name}' text: {ex.Message}"); }
        return culture;
    }
}
