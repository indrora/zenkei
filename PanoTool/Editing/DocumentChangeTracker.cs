using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.Editing;

/// <summary>
/// Watches every model object of the open <see cref="TourDocument"/> and turns the
/// changes it sees into <see cref="UndoStack"/> steps.
///
/// Recording at the model, rather than at each place the UI edits it, means the
/// PropertyGrid, canvas drags, tree context menus and keyboard shortcuts are all
/// undoable without any of them knowing about the stack:
///   • a change to an <see cref="UndoableAttribute">[Undoable]</see> property becomes a
///     <see cref="PropertyChangeAction"/>;
///   • a marker added to / removed from <see cref="Scene.Markers"/> becomes a
///     <see cref="MarkerListAction"/>.
///
/// <c>INotifyPropertyChanged</c> does not carry the previous value, so the tracker
/// keeps a snapshot of each tracked property and diffs against it.
///
/// Scene-level edits (add / remove / reorder / rename / replace image) involve the
/// project store and the dock layout as well as the model; the view-models run those
/// through <see cref="UndoStack.Execute"/>, during which this tracker only refreshes
/// its snapshots.
///
/// UI thread only.
/// </summary>
public sealed class DocumentChangeTracker
{
    private readonly UndoStack _stack;
    private readonly Action    _onUntrackedChange;

    // Last known value of every tracked property, per object.  Reference-keyed so two
    // model objects that happen to be Equal never share an entry.
    private readonly Dictionary<object, Dictionary<string, object?>> _snapshots =
        new(ReferenceEqualityComparer.Instance);

    // Scene each tracked marker belongs to (for "reveal after undo").
    private readonly Dictionary<MarkerBase, Scene> _markerOwner =
        new(ReferenceEqualityComparer.Instance);

    // Per-scene collection handlers, kept so they can be unsubscribed on Detach.
    private readonly Dictionary<Scene, NotifyCollectionChangedEventHandler> _markerListHandlers =
        new(ReferenceEqualityComparer.Instance);

    // Reflection results per model type: tracked properties and names to ignore.
    private static readonly Dictionary<Type, TrackedType> s_types = [];

    /// <summary>Monotonic millisecond clock; replaceable so tests can control merging.</summary>
    public Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <param name="onUntrackedChange">
    /// Called when a model object reports a change the tracker cannot undo (a property
    /// without [Undoable], a collection reset).  The host should flag the document as
    /// modified so the edit is at least not lost silently.
    /// </param>
    public DocumentChangeTracker(UndoStack stack, Action onUntrackedChange)
    {
        _stack             = stack             ?? throw new ArgumentNullException(nameof(stack));
        _onUntrackedChange = onUntrackedChange ?? throw new ArgumentNullException(nameof(onUntrackedChange));
    }

    // ── Attach / detach ───────────────────────────────────────────────────────

    /// <summary>Stops watching the previous document (if any) and starts watching <paramref name="doc"/>.</summary>
    public void Attach(TourDocument? doc)
    {
        Detach();
        if (doc == null) return;

        TrackObject(doc.Information, owner: null);
        TrackObject(doc.Default,     owner: null);
        TrackObject(doc.Viewer,      owner: null);
        foreach (var scene in doc.Scenes.Values)
            TrackScene(scene);
    }

    /// <summary>Unsubscribes from everything.</summary>
    public void Detach()
    {
        foreach (var obj in _snapshots.Keys)
            if (obj is INotifyPropertyChanged inpc)
                inpc.PropertyChanged -= OnPropertyChanged;
        _snapshots.Clear();

        foreach (var (scene, handler) in _markerListHandlers)
            scene.Markers.CollectionChanged -= handler;
        _markerListHandlers.Clear();
        _markerOwner.Clear();
    }

    /// <summary>
    /// Starts watching a scene and its markers.  Safe to call again for a scene that is
    /// already tracked (e.g. one restored by undo): its snapshot is simply refreshed.
    /// </summary>
    public void TrackScene(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        TrackObject(scene, owner: scene);

        if (!_markerListHandlers.ContainsKey(scene))
        {
            NotifyCollectionChangedEventHandler handler = (_, e) => OnMarkersChanged(scene, e);
            scene.Markers.CollectionChanged += handler;
            _markerListHandlers[scene] = handler;
        }

        foreach (var marker in scene.Markers)
            TrackMarker(marker, scene);
    }

    private void TrackMarker(MarkerBase marker, Scene scene)
    {
        _markerOwner[marker] = scene;
        TrackObject(marker, owner: scene);
    }

    private void TrackObject(object obj, Scene? owner)
    {
        var info = GetTypeInfo(obj.GetType());
        if (!_snapshots.TryGetValue(obj, out var snapshot))
        {
            snapshot = new Dictionary<string, object?>(info.Tracked.Count);
            _snapshots[obj] = snapshot;
            if (obj is INotifyPropertyChanged inpc)
                inpc.PropertyChanged += OnPropertyChanged;
        }

        // (Re)read every tracked value so later diffs start from the current state.
        foreach (var (name, tracked) in info.Tracked)
            snapshot[name] = tracked.Property.GetValue(obj);
    }

    // ── Change handlers ───────────────────────────────────────────────────────

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == null || !_snapshots.TryGetValue(sender, out var snapshot)) return;
        var info = GetTypeInfo(sender.GetType());

        // Null/empty name means "everything may have changed": resync, cannot undo.
        if (string.IsNullOrEmpty(e.PropertyName))
        {
            foreach (var (name, t) in info.Tracked)
                snapshot[name] = t.Property.GetValue(sender);
            if (!_stack.IsRecordingSuppressed) _onUntrackedChange();
            return;
        }

        if (!info.Tracked.TryGetValue(e.PropertyName, out var tracked))
        {
            // Not undoable.  Unless it is a derived/runtime property, make sure the
            // document is at least marked modified.
            if (!info.Ignored.Contains(e.PropertyName) && !_stack.IsRecordingSuppressed)
                _onUntrackedChange();
            return;
        }

        snapshot.TryGetValue(e.PropertyName, out var oldValue);
        var newValue = tracked.Property.GetValue(sender);
        if (Equals(oldValue, newValue)) return; // re-notification without a real change

        // Always keep the snapshot current — also during undo/redo — so the next real
        // edit diffs against the right "before" value.
        snapshot[e.PropertyName] = newValue;
        if (_stack.IsRecordingSuppressed) return;

        var owner = sender as Scene
                    ?? (sender is MarkerBase m && _markerOwner.TryGetValue(m, out var s) ? s : null);

        _stack.Push(new PropertyChangeAction(
            sender, tracked.Property, oldValue, newValue,
            tracked.Attribute.Description, owner, tracked.Attribute.Coalesce, Clock()));
    }

    private void OnMarkersChanged(Scene scene, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewItems != null:
            {
                var index = e.NewStartingIndex >= 0 ? e.NewStartingIndex : scene.Markers.Count - e.NewItems.Count;
                foreach (MarkerBase marker in e.NewItems)
                {
                    TrackMarker(marker, scene);
                    _stack.Push(new MarkerListAction(scene, marker, index++, isAdd: true));
                }
                break;
            }

            case NotifyCollectionChangedAction.Remove when e.OldItems != null:
            {
                // The marker stays tracked: undo can bring the same object back.
                var index = Math.Max(0, e.OldStartingIndex);
                foreach (MarkerBase marker in e.OldItems)
                    _stack.Push(new MarkerListAction(scene, marker, index, isAdd: false));
                break;
            }

            default:
                // Replace / Move / Reset are not produced by the editor today.  Keep the
                // tracking tables correct and fall back to "modified, not undoable".
                foreach (var marker in scene.Markers)
                    TrackMarker(marker, scene);
                if (!_stack.IsRecordingSuppressed) _onUntrackedChange();
                break;
        }
    }

    // ── Reflection cache ──────────────────────────────────────────────────────

    private sealed record TrackedProperty(PropertyInfo Property, UndoableAttribute Attribute);

    private sealed record TrackedType(
        IReadOnlyDictionary<string, TrackedProperty> Tracked,
        IReadOnlySet<string> Ignored);

    private static TrackedType GetTypeInfo(Type type)
    {
        if (s_types.TryGetValue(type, out var cached)) return cached;

        var tracked = new Dictionary<string, TrackedProperty>();
        var ignored = new HashSet<string>();
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var undoable = prop.GetCustomAttribute<UndoableAttribute>(inherit: true);
            if (undoable != null)
            {
                // Fail fast on a mis-applied attribute rather than silently not undoing.
                if (!prop.CanRead || !prop.CanWrite)
                    throw new InvalidOperationException(
                        $"[Undoable] property {type.Name}.{prop.Name} must be readable and writable.");
                tracked[prop.Name] = new TrackedProperty(prop, undoable);
            }
            else if (prop.GetCustomAttribute<UndoIgnoredAttribute>(inherit: true) != null)
            {
                ignored.Add(prop.Name);
            }
        }

        var info = new TrackedType(tracked, ignored);
        s_types[type] = info;
        return info;
    }
}
