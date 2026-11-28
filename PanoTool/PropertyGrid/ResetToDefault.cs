using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using FluentIcons.Avalonia;
using FluentIcons.Common;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Shared pieces of the cells for settings that can be left on a default: the small
/// "reset" button shown while a value is set, and the wording for what the default is.
/// </summary>
internal static class ResetToDefault
{
    /// <summary>Marks the reset buttons so styles and tests can find them.</summary>
    public const string ButtonClass = "resetToDefault";

    /// <summary>Placeholder shown in a cell whose value is not set and whose default is not known.</summary>
    public static string Placeholder => T(S.ValueDefault);

    /// <summary>A flat icon button; hidden until the cell says its value is set.</summary>
    public static Button CreateButton()
    {
        var button = new Button
        {
            Content           = new SymbolIcon { Symbol = Symbol.ArrowReset, FontSize = 14 },
            Padding           = new Avalonia.Thickness(5),
            Margin            = new Avalonia.Thickness(4, 0, 0, 0),
            Background        = Avalonia.Media.Brushes.Transparent,
            BorderThickness   = new Avalonia.Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible         = false,
        };
        button.Classes.Add(ButtonClass);
        return button;
    }

    /// <summary>
    /// The inherited value as short text ("120", "on"), or null when there is none to
    /// show.  Numbers are written without trailing zeros, in the invariant culture like
    /// the cells themselves.
    /// </summary>
    public static string? Describe(object? inherited) => inherited switch
    {
        null   => null,
        bool b => b ? T(S.ValueOn) : T(S.ValueOff),
        IConvertible number when IsNumber(number) =>
            Convert.ToDouble(number, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture),
        _ => inherited.ToString(),
    };

    /// <summary>Tooltip for the reset button, naming the default when it is known.</summary>
    public static string ToolTipFor(object? inherited, string? suffix = null) =>
        Describe(inherited) is { } text
            ? T(S.ResetToTheDefaultValue, text, suffix)
            : T(S.ResetToTheDefault);

    private static bool IsNumber(IConvertible value) => value.GetTypeCode() is
        TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
        or TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Decimal;
}
