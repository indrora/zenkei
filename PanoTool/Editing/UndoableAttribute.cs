namespace Zenkei.Editing;

/// <summary>
/// Marks a model property whose changes the <see cref="DocumentChangeTracker"/> records
/// as undo steps.  The property must raise <c>PropertyChanged</c> from its setter and
/// hold an immutable value (string, number, record struct), because the tracker keeps
/// the previous value by reference.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class UndoableAttribute : Attribute
{
    /// <summary>Label shown after "Undo"/"Redo" in the Edit menu, e.g. "Move Marker".</summary>
    /// In the user's language, looked up each time it is asked for.
    public string Description => Zenkei.Localization.Loc.ByName(KeyName);

    /// <summary>Name of the entry in Strings.resx that holds the label.</summary>
    public string KeyName { get; }

    /// <summary>
    /// When true (the default) rapid successive changes merge into one step — right for
    /// text and drags.  Set false for discrete choices such as dropdowns.
    /// </summary>
    public bool Coalesce { get; init; } = true;

    /// <param name="keyName">Entry in Strings.resx: <c>[Undoable(nameof(S.Undo_MoveMarker))]</c>.</param>
    public UndoableAttribute(string keyName) => KeyName = keyName ?? "";
}

/// <summary>
/// Marks a model property the <see cref="DocumentChangeTracker"/> should ignore: a view
/// over another tracked property (e.g. degrees over radians) or runtime-only state.
/// Change notifications for properties carrying neither attribute are treated as edits
/// the tracker cannot undo, and flag the document as modified.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class UndoIgnoredAttribute : Attribute { }
