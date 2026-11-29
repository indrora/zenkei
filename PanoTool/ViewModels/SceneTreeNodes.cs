using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.ViewModels;

/// <summary>
/// Base for the rows of the Explorer tree: scenes at the top level, each scene's
/// markers beneath it.  (The tour itself is the panel header, not a tree row.)
/// </summary>
public abstract class SceneTreeNode : ObservableObject
{
    public abstract string Label { get; }

    /// Non-null for expandable nodes; null for leaves (TreeView omits the expand arrow).
    public virtual ObservableCollection<SceneTreeNode>? Children => null;
}

// ── Scene item ─────────────────────────────────────────────────────────────────

/// <summary>One scene row: thumbnail, ID and title; expandable to its markers.</summary>
public sealed class SceneItemNode : SceneTreeNode
{
    public Scene Scene { get; }

    private readonly SceneListViewModel _list;
    private readonly TourDefaults _defaults;

    /// The scene ID — what links and the editor tab refer to.
    public override string Label => Scene.Id;

    /// The human title, or "" when it would only repeat the ID (the default for a
    /// freshly imported image) — the row then shows the ID alone.
    public string Title =>
        string.IsNullOrWhiteSpace(Scene.Title) || Scene.Title == Scene.Id ? "" : Scene.Title;

    public bool HasTitle => Title.Length > 0;

    /// Full row text for the tooltip: the row itself trims a long title.
    public string ToolTip
    {
        get
        {
            var text = HasTitle ? $"{Scene.Id} — {Title}" : Scene.Id;
            return IsDefaultScene ? text + "\n" + T(S.TheTourOpensOnThisScene) : text;
        }
    }

    /// Scene thumbnail decoded from BitmapCache; null until RefreshThumbnails() is called.
    private Bitmap? _thumbnail;
    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        private set { _thumbnail = value; OnPropertyChanged(); }
    }

    /// Called by SceneListViewModel to push a freshly-decoded bitmap.
    internal void SetThumbnail(Bitmap? bmp) => Thumbnail = bmp;

    /// True for the scene the exported tour opens on.
    public bool IsDefaultScene => _defaults.FirstScene == Scene.Id;

    /// The scene's markers, in document order.
    public override ObservableCollection<SceneTreeNode> Children { get; } = [];

    // ── Context-menu commands ─────────────────────────────────────────────────
    public IRelayCommand RenameCommand        { get; }
    public IRelayCommand ChangeImageCommand   { get; }
    public IRelayCommand ShiftHalfTurnCommand { get; }
    public IRelayCommand SetAsFirstCommand    { get; }
    public IRelayCommand MoveUpCommand       { get; }
    public IRelayCommand MoveDownCommand      { get; }
    public IRelayCommand RemoveCommand        { get; }

    public SceneItemNode(Scene scene, SceneListViewModel list, TourDefaults defaults)
    {
        Scene     = scene;
        _list     = list;
        _defaults = defaults;
        defaults.PropertyChanged        += OnDefaultsChanged;
        scene.PropertyChanged           += OnScenePropertyChanged;
        scene.Markers.CollectionChanged += OnMarkersChanged;

        foreach (var m in scene.Markers)
            Children.Add(new MarkerItemNode(m, scene, list));

        RenameCommand      = new AsyncRelayCommand(() => list.RenameSceneAsync(scene));
        ChangeImageCommand = new AsyncRelayCommand(() => list.ChangeSceneImageAsync(scene));
        ShiftHalfTurnCommand = new AsyncRelayCommand(() => list.ShiftSceneHalfTurnAsync(scene));
        SetAsFirstCommand  = new RelayCommand(() => list.SetFirstScene(scene), () => !IsDefaultScene);
        MoveUpCommand      = new RelayCommand(() => list.MoveSceneBy(scene, -1));
        MoveDownCommand    = new RelayCommand(() => list.MoveSceneBy(scene, +1));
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

    /// Called by SceneListViewModel after a rename to keep the row current.
    public void RefreshLabel() => RefreshIdentity();

    // ID, title and "first scene" all depend on the scene ID.
    private void RefreshIdentity()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(HasTitle));
        OnPropertyChanged(nameof(IsDefaultScene));
        OnPropertyChanged(nameof(ToolTip));
        SetAsFirstCommand.NotifyCanExecuteChanged();
    }

    private void OnDefaultsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TourDefaults.FirstScene)) return;
        OnPropertyChanged(nameof(IsDefaultScene));
        OnPropertyChanged(nameof(ToolTip));
        SetAsFirstCommand.NotifyCanExecuteChanged();
    }

    private void OnScenePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Scene.Image):
                // The old thumbnail is stale; SceneListViewModel pushes a new one after
                // importing the replacement.
                Thumbnail = null;
                break;
            case nameof(Scene.Id):
            case nameof(Scene.Title):
                RefreshIdentity();
                break;
        }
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
                // Replace, Reset, Move — full rebuild.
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

// ── Marker item ────────────────────────────────────────────────────────────────

/// <summary>
/// Leaf row for one marker.  The badge (drawn by MarkerIconView from
/// <see cref="MarkerType"/> / <see cref="IconName"/>) says what kind of marker it is,
/// so the label carries only what the badge cannot: the text, target or address.
/// </summary>
public sealed class MarkerItemNode : SceneTreeNode
{
    public MarkerBase Marker { get; }

    /// The scene this marker belongs to.
    public Scene Scene { get; }

    /// Serialised marker type ("info", "scene", "link") — colours the badge.
    public string MarkerType => Marker.Type;

    /// The marker's icon override; null/empty lets the badge use the type's default.
    public string? IconName => Marker.Marker;

    /// True when the marker is listed in the tour's Scenes panel.
    public bool IsBookmark => Marker.Bookmark;

    public override string Label => Marker switch
    {
        InfoMarker  im => OrPlaceholder(Trunc(FirstLine(im.Text), 48), T(S.NoText)),
        SceneMarker sm => OrPlaceholder(sm.TargetScene,                T(S.NoTargetScene)),
        // A label, when given, says more than the host name.
        LinkMarker  lm => OrPlaceholder(
            string.IsNullOrWhiteSpace(lm.Text) ? HostOf(lm.Url) : Trunc(FirstLine(lm.Text), 48),
            T(S.NoAddress)),
        AttachmentMarker am => OrPlaceholder(
            string.IsNullOrWhiteSpace(am.Text) ? am.FileName : Trunc(FirstLine(am.Text), 48),
            T(S.NoFile)),
        _              => T(S.Marker)
    };

    /// True while the label is a "(nothing set yet)" placeholder, shown dimmed.
    public bool IsPlaceholder => Marker switch
    {
        InfoMarker  im => string.IsNullOrWhiteSpace(im.Text),
        SceneMarker sm => string.IsNullOrWhiteSpace(sm.TargetScene),
        LinkMarker  lm => string.IsNullOrWhiteSpace(lm.Url) && string.IsNullOrWhiteSpace(lm.Text),
        AttachmentMarker am => string.IsNullOrWhiteSpace(am.File) && string.IsNullOrWhiteSpace(am.Text),
        _              => false
    };

    /// Full, untruncated detail for the row's tooltip.
    public string Detail => Marker switch
    {
        // Lines of a tooltip: each line is a whole phrase, joined with line breaks only.
        InfoMarker  im => OrPlaceholder(im.Text, T(S.InfoMarker)),
        SceneMarker sm => string.IsNullOrWhiteSpace(sm.Text)
            ? T(S.LinkToScene, OrPlaceholder(sm.TargetScene, T(S.NoneInParentheses)))
            : T(S.LinkToScene, OrPlaceholder(sm.TargetScene, T(S.NoneInParentheses))) + "\n" + sm.Text,
        LinkMarker  lm => (string.IsNullOrWhiteSpace(lm.Text) ? "" : lm.Text + "\n")
                          + OrPlaceholder(lm.Url, T(S.WebLinkPlaceholder))
                          + (lm.Embed ? "\n" + T(S.OpensInAnEmbeddedWindow) : ""),
        AttachmentMarker am => (string.IsNullOrWhiteSpace(am.Text) ? "" : am.Text + "\n")
                          + (string.IsNullOrWhiteSpace(am.File) ? T(S.NoFileAttached) : T(S.File, am.FileName ?? am.File)),
        _              => T(S.Marker)
    };

    // ── Context-menu command ──────────────────────────────────────────────────
    public IRelayCommand DeleteCommand { get; }

    public MarkerItemNode(MarkerBase marker, Scene scene, SceneListViewModel list)
    {
        Marker = marker;
        Scene  = scene;
        DeleteCommand = new RelayCommand(() => list.DeleteMarker(marker, scene));
        // The row is derived from the marker's text / target / URL / icon: follow edits
        // (including undo/redo) so the tree never shows a stale description.
        marker.PropertyChanged += OnMarkerPropertyChanged;
    }

    /// Unsubscribes from the marker; call when the node is removed from the tree.
    public void Detach() => Marker.PropertyChanged -= OnMarkerPropertyChanged;

    private void OnMarkerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Position changes fire on every drag frame and do not affect the row.
        if (e.PropertyName is nameof(MarkerBase.Coords) or nameof(MarkerBase.Position)) return;
        if (e.PropertyName == nameof(MarkerBase.Marker))
            OnPropertyChanged(nameof(IconName));
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(IsPlaceholder));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsBookmark));
    }

    private static string OrPlaceholder(string? value, string placeholder) =>
        string.IsNullOrWhiteSpace(value) ? placeholder : value;

    private static string FirstLine(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var end = s.IndexOfAny(['\r', '\n']);
        return (end < 0 ? s : s[..end]).Trim();
    }

    private static string Trunc(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "…";

    /// The host of a URL (what a reader recognises), or the raw text if it is not one.
    private static string HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
            ? uri.Host
            : Trunc(url.Trim(), 48);
    }
}
