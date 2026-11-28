using CommunityToolkit.Mvvm.ComponentModel;

namespace Zenkei.Editing;

/// <summary>
/// Linear undo/redo history for the open tour document.
///
/// Edits reach the stack in one of two ways:
///   • <see cref="Push"/> — the edit has already happened (the
///     <see cref="DocumentChangeTracker"/> observed it) and is only being recorded.
///   • <see cref="Execute"/> — the stack performs the edit by calling
///     <see cref="IUndoableAction.Redo"/> and then records it.
///
/// The stack also knows which history position matches the file on disk
/// (<see cref="MarkSaved"/> / <see cref="IsAtSavePoint"/>), so undoing back to the
/// last save clears the document's "modified" state.
///
/// Not thread-safe: use from the UI thread only.
/// </summary>
public sealed class UndoStack : ObservableObject
{
    /// <summary>Default number of steps kept before the oldest are discarded.</summary>
    public const int DefaultLimit = 200;

    private readonly List<IUndoableAction> _undo = [];
    private readonly List<IUndoableAction> _redo = [];
    private readonly int _limit;

    // The action that was on top of _undo at the last save (null = the stack was empty).
    private IUndoableAction? _savedTop;
    // True once the saved position can no longer be reached by undo/redo.
    private bool _savePointLost;
    // True when the top action must not absorb further merges (see Seal).
    private bool _sealed;
    private int  _applyDepth;     // > 0 while Undo()/Redo() is running an action
    private int  _suppressDepth;  // > 0 inside a SuppressRecording() scope

    // Open BeginGroup scope: pushes are collected here instead of going on the stack.
    private List<IUndoableAction>? _group;
    private string _groupDescription = "";
    private int    _groupDepth;

    public UndoStack(int limit = DefaultLimit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        _limit = limit;
    }

    // ── State ─────────────────────────────────────────────────────────────────

    public bool CanUndo => _undo.Count > 0 && !IsApplying && _group == null;
    public bool CanRedo => _redo.Count > 0 && !IsApplying && _group == null;

    /// <summary>Label of the step <see cref="Undo"/> would revert, or null when there is none.</summary>
    public string? UndoDescription => _undo.Count > 0 ? _undo[^1].Description : null;

    /// <summary>Label of the step <see cref="Redo"/> would re-apply, or null when there is none.</summary>
    public string? RedoDescription => _redo.Count > 0 ? _redo[^1].Description : null;

    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    /// <summary>True while an action's Undo/Redo is running.</summary>
    public bool IsApplying => _applyDepth > 0;

    /// <summary>
    /// True when observed document changes must not be recorded: they are the effect
    /// of an undo/redo, or of an action that is recorded as a whole by its caller.
    /// </summary>
    public bool IsRecordingSuppressed => IsApplying || _suppressDepth > 0;

    /// <summary>True when the document content equals what was last saved (or loaded).</summary>
    public bool IsAtSavePoint =>
        !_savePointLost && ReferenceEquals(_undo.Count > 0 ? _undo[^1] : null, _savedTop);

    /// <summary>Raised after any change to the history (push, undo, redo, clear, save point).</summary>
    public event EventHandler? Changed;

    /// <summary>Raised after an action was undone (true) or redone (false).</summary>
    public event Action<IUndoableAction, bool>? Applied;

    /// <summary>
    /// Raised when an action threw during undo/redo.  The history is cleared first,
    /// because the document may be half-reverted and no recorded step can be trusted.
    /// </summary>
    public event Action<Exception>? Failed;

    // ── Recording ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Records an edit that has already been applied to the document.
    /// Ignored while <see cref="IsRecordingSuppressed"/>.
    /// </summary>
    public void Push(IUndoableAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsRecordingSuppressed) return;

        if (_group != null)
        {
            // Inside a group: collect, coalescing with the previous grouped edit if possible.
            if (_group.Count == 0 || !_group[^1].TryMerge(action))
                _group.Add(action);
            return;
        }

        var merged = !_sealed && _undo.Count > 0 && _undo[^1].TryMerge(action);
        if (!merged)
        {
            _undo.Add(action);
            Trim();
        }

        _sealed = false;
        // A new edit forks history; the undone steps can no longer be re-applied.
        _redo.Clear();
        RaiseChanged();
    }

    /// <summary>
    /// Performs <paramref name="action"/> (via <see cref="IUndoableAction.Redo"/>) and
    /// records it as one step.  Document changes it causes are not recorded separately.
    /// </summary>
    public void Execute(IUndoableAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        using (SuppressRecording())
            action.Redo();
        Push(action);
    }

    /// <summary>
    /// Until the returned scope is disposed, <see cref="Push"/> is a no-op.  Use for
    /// changes that must not be undoable on their own (loading, save-time fix-ups).
    /// </summary>
    public IDisposable SuppressRecording()
    {
        _suppressDepth++;
        return new Scope(() => _suppressDepth--);
    }

    /// <summary>
    /// Collects every edit pushed until the returned scope is disposed into a single
    /// step labelled <paramref name="description"/>.  Nested groups join the outermost.
    /// </summary>
    public IDisposable BeginGroup(string description)
    {
        if (_groupDepth++ == 0)
        {
            _group = [];
            _groupDescription = description ?? "";
            RaiseChanged(); // CanUndo/CanRedo are false while a group is open
        }
        return new Scope(EndGroup);
    }

    private void EndGroup()
    {
        if (_groupDepth == 0) return;      // defensive: unbalanced dispose
        if (--_groupDepth > 0) return;

        var actions = _group ?? [];
        _group = null;

        if (actions.Count > 0)
            Push(new CompositeAction(_groupDescription, actions));
        // Push is a no-op while recording is suppressed, so always announce that the
        // group has closed (CanUndo/CanRedo depend on it).
        RaiseChanged();
    }

    /// <summary>
    /// Closes the current step so the next edit starts a new one even if it could
    /// merge (end of a drag, selection moved elsewhere).
    /// </summary>
    public void Seal() => _sealed = true;

    // ── Undo / redo ───────────────────────────────────────────────────────────

    /// <summary>Reverts the most recent step.  Returns false if there was nothing to undo.</summary>
    public bool Undo() => Apply(_undo, _redo, isUndo: true);

    /// <summary>Re-applies the most recently undone step.  Returns false if there was none.</summary>
    public bool Redo() => Apply(_redo, _undo, isUndo: false);

    private bool Apply(List<IUndoableAction> from, List<IUndoableAction> to, bool isUndo)
    {
        if (from.Count == 0 || IsApplying || _group != null) return false;

        var action = from[^1];
        _applyDepth++;
        try
        {
            if (isUndo) action.Undo();
            else        action.Redo();
        }
        catch (Exception ex)
        {
            // The document may now be partly reverted; every recorded step is suspect.
            _applyDepth--;
            _undo.Clear();
            _redo.Clear();
            _savePointLost = true;   // never report "unmodified" after a failed revert
            _sealed = true;
            RaiseChanged();
            Failed?.Invoke(ex);
            return false;
        }
        _applyDepth--;

        from.RemoveAt(from.Count - 1);
        to.Add(action);
        // Never merge a fresh edit into a step that undo/redo just exposed.
        _sealed = true;
        RaiseChanged();
        Applied?.Invoke(action, isUndo);
        return true;
    }

    // ── Lifetime / save point ─────────────────────────────────────────────────

    /// <summary>Drops all history and treats the current document state as saved.</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _group = null;
        _groupDepth = 0;
        _savedTop = null;
        _savePointLost = false;
        _sealed = false;
        RaiseChanged();
    }

    /// <summary>Records that the document has just been written to disk in its current state.</summary>
    public void MarkSaved()
    {
        _savedTop = _undo.Count > 0 ? _undo[^1] : null;
        _savePointLost = false;
        // The saved step must stay as it is: merging into it would change the document
        // while IsAtSavePoint kept reporting "unmodified".
        _sealed = true;
        RaiseChanged();
    }

    private void Trim()
    {
        while (_undo.Count > _limit)
        {
            var dropped = _undo[0];
            _undo.RemoveAt(0);
            // If the save point was this step or the bottom of the stack, undo can no
            // longer get back to it.
            if (_savedTop == null || ReferenceEquals(dropped, _savedTop))
                _savePointLost = true;
        }
    }

    private void RaiseChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoDescription));
        OnPropertyChanged(nameof(RedoDescription));
        OnPropertyChanged(nameof(IsAtSavePoint));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Runs an action once on dispose; backs the using-scopes above.</summary>
    private sealed class Scope(Action onDispose) : IDisposable
    {
        private Action? _onDispose = onDispose;

        public void Dispose()
        {
            var action = _onDispose;
            _onDispose = null;
            action?.Invoke();
        }
    }
}
