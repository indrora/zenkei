using System.Reflection;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.Editing;

/// <summary>
/// A change to one <see cref="UndoableAttribute">[Undoable]</see> model property,
/// recorded by the <see cref="DocumentChangeTracker"/> after it happened.
/// </summary>
public sealed class PropertyChangeAction : IUndoableAction
{
    /// <summary>
    /// Two changes to the same property closer together than this collapse into one
    /// step (per-frame drag updates, per-keystroke text commits).
    /// </summary>
    public const long MergeWindowMs = 1000;

    private readonly object       _target;
    private readonly PropertyInfo _property;
    private readonly object?      _oldValue;
    private object?               _newValue;
    private readonly bool         _coalesce;
    private long                  _timestampMs; // time of the latest merged change

    public string      Description { get; }
    public Scene?      Scene       { get; }
    public MarkerBase? Marker      => _target as MarkerBase;

    /// <param name="scene">Scene the target is, or belongs to; null for tour-level objects.</param>
    /// <param name="coalesce">False for discrete choices (dropdowns) that should never merge.</param>
    /// <param name="timestampMs">Monotonic time of the change, used for the merge window.</param>
    public PropertyChangeAction(object target, PropertyInfo property, object? oldValue, object? newValue,
        string description, Scene? scene, bool coalesce, long timestampMs)
    {
        _target      = target   ?? throw new ArgumentNullException(nameof(target));
        _property    = property ?? throw new ArgumentNullException(nameof(property));
        _oldValue    = oldValue;
        _newValue    = newValue;
        _coalesce    = coalesce;
        _timestampMs = timestampMs;
        Description  = description;
        Scene        = scene;
    }

    public void Undo() => _property.SetValue(_target, _oldValue);
    public void Redo() => _property.SetValue(_target, _newValue);

    public bool TryMerge(IUndoableAction next)
    {
        if (next is not PropertyChangeAction other) return false;
        if (!_coalesce || !other._coalesce) return false;
        if (!ReferenceEquals(other._target, _target)) return false;
        if (other._property.Name != _property.Name) return false;
        if (other._timestampMs - _timestampMs > MergeWindowMs) return false;

        // Keep our old value (the state before the burst) and adopt the newest value.
        _newValue    = other._newValue;
        _timestampMs = other._timestampMs;
        return true;
    }
}

/// <summary>A marker added to, or removed from, a scene's marker list.</summary>
public sealed class MarkerListAction : IUndoableAction
{
    private readonly int  _index;
    private readonly bool _isAdd;

    public Scene       Scene  { get; }
    public MarkerBase  Marker { get; }
    Scene? IUndoableAction.Scene       => Scene;
    MarkerBase? IUndoableAction.Marker => Marker;

    public string Description => _isAdd ? T(S.Undo_AddMarker) : T(S.Undo_DeleteMarker);

    /// <param name="index">Position of the marker in <c>scene.Markers</c> while it is present.</param>
    /// <param name="isAdd">True if the recorded edit added the marker, false if it removed it.</param>
    public MarkerListAction(Scene scene, MarkerBase marker, int index, bool isAdd)
    {
        Scene  = scene  ?? throw new ArgumentNullException(nameof(scene));
        Marker = marker ?? throw new ArgumentNullException(nameof(marker));
        _index = Math.Max(0, index);
        _isAdd = isAdd;
    }

    public void Undo() { if (_isAdd) Remove(); else Insert(); }
    public void Redo() { if (_isAdd) Insert(); else Remove(); }

    public bool TryMerge(IUndoableAction next) => false;

    private void Insert()
    {
        if (Scene.Markers.Contains(Marker)) return; // defensive: never duplicate
        Scene.Markers.Insert(Math.Min(_index, Scene.Markers.Count), Marker);
    }

    private void Remove() => Scene.Markers.Remove(Marker);
}

/// <summary>
/// An edit expressed as a pair of callbacks; used for scene-level operations
/// (add, remove, reorder, rename, replace image) whose logic lives in the view-models.
/// </summary>
public sealed class DelegateAction : IUndoableAction
{
    private readonly Action _undo;
    private readonly Action _redo;

    public string      Description { get; }
    public Scene?      Scene       { get; }
    public MarkerBase? Marker      => null;

    public DelegateAction(string description, Action redo, Action undo, Scene? scene = null)
    {
        Description = description;
        _redo  = redo ?? throw new ArgumentNullException(nameof(redo));
        _undo  = undo ?? throw new ArgumentNullException(nameof(undo));
        Scene  = scene;
    }

    public void Undo() => _undo();
    public void Redo() => _redo();
    public bool TryMerge(IUndoableAction next) => false;
}

/// <summary>Several edits that undo and redo together as one step.</summary>
public sealed class CompositeAction : IUndoableAction
{
    private readonly IReadOnlyList<IUndoableAction> _actions;

    public string Description { get; }

    public CompositeAction(string description, IEnumerable<IUndoableAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        Description = description;
        _actions    = actions.ToList();
    }

    // Revert in reverse order so later edits are unwound before the ones they built on.
    public void Undo() { for (var i = _actions.Count - 1; i >= 0; i--) _actions[i].Undo(); }
    public void Redo() { foreach (var a in _actions) a.Redo(); }

    public bool TryMerge(IUndoableAction next) => false;

    public Scene?      Scene  => _actions.Select(a => a.Scene).FirstOrDefault(s => s != null);
    public MarkerBase? Marker => _actions.Select(a => a.Marker).FirstOrDefault(m => m != null);
}
