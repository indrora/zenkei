namespace Zenkei.PropertyGrid;

/// <summary>
/// Marks a numeric property as a quantity with a unit (e.g. "ms", "°/s").
/// ZenkeiPropertyGrid renders it like a <see cref="DegreesAttribute"/> property, with
/// <see cref="Suffix"/> shown inside the box.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class UnitAttribute : Attribute
{
    public string Suffix { get; }

    public UnitAttribute(string suffix) => Suffix = suffix ?? "";
}
