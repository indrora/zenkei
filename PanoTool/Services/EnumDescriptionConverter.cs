using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using Avalonia.Data.Converters;

namespace Zenkei.Services;

/// <summary>
/// Converts an enum value to its <see cref="DescriptionAttribute"/> text,
/// falling back to the member name if no attribute is present.
/// Used to render human-readable labels in ComboBoxes whose ItemsSource is an
/// enum value collection.
/// </summary>
public sealed class EnumDescriptionConverter : IValueConverter
{
    public static readonly EnumDescriptionConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null) return null;
        var field = value.GetType().GetField(value.ToString()!);
        return field?.GetCustomAttribute<DescriptionAttribute>()?.Description
               ?? value.ToString();
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
