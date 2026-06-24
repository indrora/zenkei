namespace Zenkei.PropertyGrid;

/// <summary>
/// Marks a string property as a scene image key.
/// ZenkeiPropertyGrid renders it as a read-only info label + "Replace…" button
/// via <see cref="SceneImageCellFactory"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SceneImageAttribute : Attribute { }
