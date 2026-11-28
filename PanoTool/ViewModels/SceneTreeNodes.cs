using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.ViewModels;

/// <summary>
/// Abstract base for all VS-style solution-explorer tree nodes
/// displayed in the scene panel TreeView.
/// </summary>
public abstract class SceneTreeNode : ObservableObject
{
    /// Short icon glyph rendered before the label.
    public abstract string Icon  { get; }
    public abstract string Label { get; }
    /// Non-null for expandable nodes; null for leaves (TreeView omits the expand arrow).
    public virtual ObservableCollection<SceneTreeNode>? Children => null;
    // Helpers used by the tree selection handler.
    public virtual Scene?      RelatedScene  => null;
    public virtual MarkerBase? RelatedMarker => null;
}

// ── Root: the tour ─────────────────────────────────────────────────────────────

/// <summary>Top-level project node that shows the tour title.</summary>
public sealed class TourRootNode : SceneTreeNode
{
    private readonly TourDocument _doc;
    public override string Icon  => "◆";
    public override string Label => _doc.Information.Title is { Length: > 0 } t ? t : "Untitled Tour";
    public override ObservableCollection<SceneTreeNode> Children { get; } = [];

    public TourRootNode(TourDocument doc)
    {
        _doc = doc;
        // Refresh label when the tour title is edited via the Properties panel.
        if (doc.Information is INotifyPropertyChanged inpc)
            inpc.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TourInfo.Title))
                    OnPropertyChanged(nameof(Label));
            };
    }
}

// ── "Scenes" folder ────────────────────────────────────────────────────────────

/// <summary>"Scenes (N)" container node directly under the tour root.</summary>
public sealed class ScenesFolderNode : SceneTreeNode
{
    public override string Icon  => "";
    public override string Label => $"Scenes ({Children.Count})";
    public override ObservableCollection<SceneTreeNode> Children { get; } = [];

    public void AddScene(SceneItemNode node) => InsertScene(Children.Count, node);

    /// Inserts a scene node at <paramref name="index"/> (clamped), e.g. when undo restores a scene.
    public void InsertScene(int index, SceneItemNode node)
    {
        Children.Insert(Math.Clamp(index, 0, Children.Count), node);
        OnPropertyChanged(nameof(Label));
    }

    /// Moves a scene node to <paramref name="newIndex"/>; no-op if either position is invalid.
    public void MoveScene(SceneItemNode node, int newIndex)
    {
        var index = Children.IndexOf(node);
        if (index < 0 || newIndex < 0 || newIndex >= Children.Count || index == newIndex) return;
        Children.Move(index, newIndex);
    }

    public void RemoveScene(SceneItemNode node)
    {
        Children.Remove(node);
        OnPropertyChanged(nameof(Label));
    }

    /// Finds the tree node for a given scene, or null.
    public SceneItemNode? Find(Scene scene) =>
        Children.OfType<SceneItemNode>().FirstOrDefault(n => n.Scene == scene);
}

// ── Scene item ─────────────────────────────────────────────────────────────────

/// <summary>One scene entry, expandable to its image file and marker list.</summary>
public sealed class SceneItemNode : SceneTreeNode
{
    public Scene Scene { get; }

    private readonly SceneListViewModel _list;
    private readonly TourDefaults _defaults;

    public override string Icon => ""; // rendered as thumbnail in AXAML

    // Manual override because [ObservableProperty] cannot produce an override accessor.
    private string _label;
    public override string Label => _label;

    /// Scene thumbnail decoded from BitmapCache; null until RefreshThumbnails() is called.
    private Bitmap? _thumbnail;
    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        private set { _thumbnail = value; OnPropertyChanged(); }
    }

    /// Called by SceneListViewModel to push a freshly-decoded bitmap.
    internal void SetThumbnail(Bitmap? bmp) => Thumbnail = bmp;

    public bool IsDefaultScene => _defaults.FirstScene == Scene.Id;

    public override ObservableCollection<SceneTreeNode> Children { get; } = [];
    public override Scene? RelatedScene => Scene;

    // ── Context-menu commands ─────────────────────────────────────────────────
    public IRelayCommand RenameCommand     { get; }
    public IRelayCommand ChangeImageCommand { get; }
    public IRelayCommand RemoveCommand     { get; }

    public SceneItemNode(Scene scene, SceneListViewModel list, TourDefaults defaults)
    {
        Scene    = scene;
        _list    = list;
        _defaults = defaults;
        _label   = scene.Id;
        defaults.PropertyChanged += OnDefaultsChanged;
        scene.PropertyChanged  += OnScenePropertyChanged;

        // Only markers are direct children; InitialPovNode and ImageFileNode
        // are no longer shown in the tree (their data is in the scene Properties).
        scene.Markers.CollectionChanged += OnMarkersChanged;

        foreach (var m in scene.Markers)
            Children.Add(new MarkerItemNode(m, scene, list));

        RenameCommand      = new AsyncRelayCommand(() => list.RenameSceneAsync(scene));
        ChangeImageCommand = new AsyncRelayCommand(() => list.ChangeSceneImageAsync(scene));
        RemoveCommand      = new RelayCommand(() => list.RemoveSceneFor(scene));
    }

    /// <summary>
    /// Unsubscribes from the model.  Call when the node leaves the tree for good (its
    /// scene was removed); a fresh node is built if the scene comes back via undo.
    /// </summary>
    public void Detach()
    {
        _defaults.PropertyChanged       -= OnDefaultsChanged;
        Scene.PropertyChanged           -= OnScenePropertyChanged;
        Scene.Markers.CollectionChanged -= OnMarkersChanged;
        foreach (var mn in Children.OfType<MarkerItemNode>())
            mn.Detach();
    }

    /// Called by SceneListViewModel after a rename to keep the label current.
    public void RefreshLabel()
    {
        _label = Scene.Id;
        OnPropertyChanged(nameof(Label));
    }

    private void OnDefaultsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TourDefaults.FirstScene))
            OnPropertyChanged(nameof(IsDefaultScene));
    }

    private void OnScenePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // When the scene's image changes, clear the stale thumbnail immediately.
        // SceneListViewModel will push a new one after importing the replacement.
        if (e.PropertyName == nameof(Scene.Image))
            Thumbnail = null;
    }

    private void OnMarkersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewItems != null:
            {
                // Honour the insert position so a marker restored by undo returns to its
                // old place in the list (children are markers only, so indices line up).
                var index = e.NewStartingIndex >= 0 ? e.NewStartingIndex : Children.Count;
                foreach (MarkerBase m in e.NewItems)
                    Children.Insert(Math.Min(index++, Children.Count), new MarkerItemNode(m, Scene, _list));
                break;
            }

            case NotifyCollectionChangedAction.Remove when e.OldItems != null:
                foreach (MarkerBase m in e.OldItems)
                {
                    var node = Children.OfType<MarkerItemNode>()
                        .FirstOrDefault(n => n.Marker == m);
                    if (node != null)
                    {
                        Children.Remove(node);
                        node.Detach();
                    }
                }
                break;

            default:
                // Replace (marker type switch), Reset, Move — full rebuild.
                foreach (var mn in Children.OfType<MarkerItemNode>().ToList())
                {
                    Children.Remove(mn);
                    mn.Detach();
                }
                foreach (var m in Scene.Markers)
                    Children.Add(new MarkerItemNode(m, Scene, _list));
                break;
        }
    }
}

// ── Initial POV synthetic node ─────────────────────────────────────────────────

/// <summary>
/// Synthetic leaf representing the scene's initial viewpoint.
/// Selecting it shows only Yaw/Pitch via InitialViewSubject.
/// Not serialised as a YAML marker.
/// </summary>
public sealed class InitialPovNode : SceneTreeNode
{
    private readonly Scene _scene;
    public override string Icon  => "◎";
    public override string Label => "Initial POV";
    public override Scene? RelatedScene => _scene;
    public InitialPovNode(Scene scene) => _scene = scene;
}

// ── Image file item ────────────────────────────────────────────────────────────

/// <summary>Leaf node showing the scene's image filename.</summary>
public sealed class ImageFileNode : SceneTreeNode
{
    private readonly Scene _scene;
    private string _label;

    public override string Icon => "▣";
    public override string Label => _label;
    public override Scene? RelatedScene => _scene;

    // ── Context-menu command ──────────────────────────────────────────────────
    public IRelayCommand ChangeImageCommand { get; }

    public ImageFileNode(Scene scene, SceneListViewModel list)
    {
        _scene = scene;
        _label = GetFilename();
        ChangeImageCommand = new AsyncRelayCommand(() => list.ChangeSceneImageAsync(scene));
    }

    public void RefreshLabel()
    {
        _label = GetFilename();
        OnPropertyChanged(nameof(Label));
    }

    private string GetFilename() =>
        string.IsNullOrEmpty(_scene.Image) ? "(no image)" : Path.GetFileName(_scene.Image);
}

// ── Marker item ────────────────────────────────────────────────────────────────

/// <summary>Leaf node for one marker; icon and colour reflect the marker type.</summary>
public sealed class MarkerItemNode : SceneTreeNode
{
    public  MarkerBase Marker { get; }
    private readonly Scene _scene;

    public override string Icon => Marker switch
    {
        InfoMarker  => "ⓘ",
        SceneMarker => "⇒",
        LinkMarker  => "↗",
        _            => "●"
    };

    // Static brushes — avoids allocation per render pass.
    private static readonly IBrush InfoBrush  = new SolidColorBrush(Color.Parse("#9E9E9E"));
    private static readonly IBrush SceneBrush = new SolidColorBrush(Color.Parse("#66BB6A"));
    private static readonly IBrush LinkBrush  = new SolidColorBrush(Color.Parse("#42A5F5"));

    public IBrush IconBrush => Marker switch
    {
        InfoMarker  => InfoBrush,
        SceneMarker => SceneBrush,
        LinkMarker  => LinkBrush,
        _            => InfoBrush
    };

    public override string Label => Marker switch
    {
        InfoMarker  im => Trunc(im.Text  ?? "", 40),
        SceneMarker sm => $"→ {sm.TargetScene}",
        LinkMarker  lm => $"↗ {TruncUrl(lm.Url ?? "")}",
        _              => "Marker"
    };

    public override Scene?      RelatedScene  => _scene;
    public override MarkerBase? RelatedMarker => Marker;

    // ── Context-menu command ──────────────────────────────────────────────────
    public IRelayCommand DeleteCommand { get; }

    public MarkerItemNode(MarkerBase marker, Scene scene, SceneListViewModel list)
    {
        Marker = marker;
        _scene = scene;
        DeleteCommand = new RelayCommand(() => list.DeleteMarker(marker, scene));
        // The label is derived from the marker's text / target / URL: follow edits
        // (including undo/redo) so the tree never shows a stale description.
        marker.PropertyChanged += OnMarkerPropertyChanged;
    }

    /// Unsubscribes from the marker; call when the node is removed from the tree.
    public void Detach() => Marker.PropertyChanged -= OnMarkerPropertyChanged;

    private void OnMarkerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Position changes fire on every drag frame and do not affect the label.
        if (e.PropertyName is nameof(MarkerBase.Coords) or nameof(MarkerBase.Position)) return;
        OnPropertyChanged(nameof(Label));
    }

    private static string Trunc(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "…";

    private static string TruncUrl(string url)
    {
        try { return new Uri(url).Host; }
        catch { return Trunc(url, 40); }
    }
}
