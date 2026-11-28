using System.Globalization;
using Avalonia.Data.Converters;

namespace Zenkei.Services;

/// <summary>
/// Converts an enum value to its label in the user's language: the entry named
/// <c>Enum_&lt;Type&gt;_&lt;Member&gt;</c> in Strings.resx, or the member name when
/// there is no such entry.
/// Used to render human-readable labels in ComboBoxes whose ItemsSource is an
/// enum value collection.
/// </summary>
public sealed class EnumDescriptionConverter : IValueConverter
{
    public static readonly EnumDescriptionConverter Instance = new();

    /// <summary>The value's label, or its name when it has none.</summary>
    public static string Describe(Enum value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var name = value.ToString();
        // Checked first, so a value without an entry (a combined flag, a number cast to
        // the enum) shows its name rather than the library's "missing" marker.
        return Zenkei.Localization.Loc.TryByName($"Enum_{value.GetType().Name}_{name}") ?? name;
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            null   => null,
            Enum e => Describe(e),
            _      => value.ToString(),
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
