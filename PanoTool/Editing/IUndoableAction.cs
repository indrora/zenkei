using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.Editing;

/// <summary>
/// One reversible edit to the tour document, held on the <see cref="UndoStack"/>.
///
/// Implementations must be symmetric: after <see cref="Undo"/> the document is exactly
/// as it was before the edit, and after <see cref="Redo"/> exactly as it was after it.
/// Both are only ever called on the UI thread, alternately, starting with Undo for an
/// action that was <see cref="UndoStack.Push">pushed</see> after being performed.
/// </summary>
public interface IUndoableAction
{
    /// <summary>Short title-case label shown after "Undo"/"Redo" in the Edit menu, e.g. "Move Marker".</summary>
    string Description { get; }

    void Undo();
    void Redo();

    /// <summary>
    /// Folds <paramref name="next"/> (a later edit) into this action so that a burst of
    /// changes — a drag, a run of typing — undoes as one step.  Returns false to keep
    /// the two as separate steps.
    /// </summary>
    bool TryMerge(IUndoableAction next);

    /// <summary>Scene the edit belongs to, so the UI can bring it into view; null for tour-level edits.</summary>
    Scene? Scene { get; }

    /// <summary>Marker the edit belongs to, if any.</summary>
    MarkerBase? Marker { get; }
}
