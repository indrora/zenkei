using System.ComponentModel;
using PropertyModels.Localization;

namespace Zenkei.Localization;

// The property grid reads the names, categories and descriptions it shows from the
// standard System.ComponentModel attributes.  These take the *name* of an entry in
// Strings.resx instead of the text — an attribute can only hold a constant — and give
// the text in the user's language when asked:
//
//     [LocalizedDisplayName(nameof(S.Prop_FieldOfView))]
//     [LocalizedCategory(nameof(S.Category_View))]
//     [LocalizedDescription(nameof(S.Desc_HowWideTheViewIs))]
//
// nameof keeps it checked by the compiler: remove the entry and this stops building.

/// <summary>A property's name in the property grid, from Strings.resx.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Event)]
public sealed class LocalizedDisplayNameAttribute(string keyName) : DisplayNameAttribute(keyName ?? "")
{
    /// <summary>Name of the entry in Strings.resx.</summary>
    public string KeyName { get; } = keyName ?? "";

    public override string DisplayName => Loc.ByName(KeyName);
}

/// <summary>A property's category in the property grid, from Strings.resx.</summary>
[AttributeUsage(AttributeTargets.All)]
public sealed class LocalizedCategoryAttribute(string keyName) : CategoryAttribute(keyName ?? "")
{
    /// <summary>Name of the entry in Strings.resx.</summary>
    public string KeyName { get; } = keyName ?? "";

    // CategoryAttribute calls this once with the constructor's value and keeps the result.
    protected override string? GetLocalizedString(string value) => Loc.ByName(value);
}

/// <summary>A property's description (its tooltip in the property grid), from Strings.resx.</summary>
[AttributeUsage(AttributeTargets.All)]
public sealed class LocalizedDescriptionAttribute(string keyName) : DescriptionAttribute(keyName ?? "")
{
    /// <summary>Name of the entry in Strings.resx.</summary>
    public string KeyName { get; } = keyName ?? "";

    public override string Description => Loc.ByName(KeyName);
}

/// <summary>
/// Answers the property grid's own look-ups.  The grid passes every piece of text it is
/// about to show through its localisation service; most of ours arrives already in the
/// user's language (the attributes above) and goes back unchanged.  What is left is the
/// grid's own <c>[EnumDisplayName]</c>, which also holds an entry name:
/// <c>[EnumDisplayName(nameof(S.Enum_MouseZoomMode_Off))]</c>.
/// </summary>
internal sealed class GridLocalization : ILocalizationService
{
    /// <summary>Only entries with this prefix are answered, so ordinary text that happens to match an entry name is left alone.</summary>
    private const string EnumPrefix = "Enum_";

    private readonly List<ILocalizationService> _extras = [];

    /// <summary>Registers the service with the property grid library; safe to call more than once.</summary>
    public static void Install()
    {
        var grid = Avalonia.PropertyGrid.Services.LocalizationService.Default;
        if (grid.GetExtraServices().Any(s => s is GridLocalization)) return;
        grid.AddExtraService(new GridLocalization());
    }

    public string this[string key] =>
        key != null && key.StartsWith(EnumPrefix, StringComparison.Ordinal)
            ? Loc.TryByName(key) ?? key
            : key!;

    // The grid's own culture handling stays in charge of its built-in text; this
    // service only answers look-ups.
    public ICultureData CultureData => null!;
    public event EventHandler? OnCultureChanged { add { } remove { } }
    public ICultureData[] GetCultures() => [];
    public void SelectCulture(string cultureName) { }

    // Part of the library's interface (its own flavour of change notification); nothing
    // here changes while the program runs.
    public event PropertyChangedEventHandler? PropertyChanged;
    public void RaisePropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public ILocalizationService[] GetExtraServices() => [.. _extras];
    public void AddExtraService(ILocalizationService service) { if (service != null) _extras.Add(service); }
    public void RemoveExtraService(ILocalizationService service) => _extras.Remove(service);
}
