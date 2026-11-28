namespace Zenkei.PropertyGrid;

/// <summary>
/// Marks a string property as the name of a marker icon.
/// ZenkeiPropertyGrid renders it as a picker listing <see cref="Zenkei.Icons.MarkerIconLibrary"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MarkerIconAttribute : Attribute { }
