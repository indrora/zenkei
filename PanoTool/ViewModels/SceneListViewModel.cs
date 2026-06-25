using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Zenkei.Controls;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Services;
using Zenkei.Storage;

namespace Zenkei.ViewModels;

/// <summary>
/// Left dock tool — shows the VS-style scene explorer tree with add / remove.
/// Selection changes are observable so PropertiesViewModel can follow them.
/// </summary>
public partial class SceneListViewModel : Tool
{
    private readonly MainWindowViewModel _main;
    private Scene? _subscribedScene;
    private ScenesFolderNode? _scenesFolder;
    private TourSubject? _tourSubject;
    // Guard against SelectedScene ↔ SelectedTreeNode sync loops.
    private bool _syncingTreeScene;

    public ObservableCollection<Scene> Scenes { get; } = [];

    /// Single-element list containing the TourRootNode; bound to TreeView.ItemsSource.
    public ObservableCollection<SceneTreeNode> TreeNodes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedScene))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSceneCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveSceneUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveSceneDownCommand))]
    private Scene? _selectedScene;

    [ObservableProperty]
    private SceneTreeNode? _selectedTreeNode;

    public bool HasSelectedScene => SelectedScene != null;

    /// The store for the currently open document; used for thumbnail loading.
    internal ZipProjectStore? ProjectStore { get; private set; }

    public SceneListViewModel(MainWindowViewModel main)
    {
        _main = main;
        Id = "SceneList";
        Title = "Explorer";
        CanClose = false;
        CanPin = true;
        CanFloat = true;
    }

    // ── Selection ─────────────────────────────────────────────────────────────

    partial void OnSelectedSceneChanged(Scene? value)
    {
        if (_subscribedScene != null)
            _subscribedScene.PropertyChanged -= OnScenePropertyChanged;
        _subscribedScene = value;

        if (value == null) return;
        value.PropertyChanged += OnScenePropertyChanged;
        _main.OpenScene(value);

        // Push scene to the unified Properties panel.
        _main.Properties.SetScene(value);

        // Sync tree highlight when SelectedScene is set programmatically (add/remove).
        if (!_syncingTreeScene)
        {
            _syncingTreeScene = true;
            try
            {
                var node = _scenesFolder?.Find(value);
                if (node != null && SelectedTreeNode != node)
                    SelectedTreeNode = node;
            }
            finally { _syncingTreeScene = false; }
        }
    }

    partial void OnSelectedTreeNodeChanged(SceneTreeNode? value)
    {
        if (_syncingTreeScene) return;
        _syncingTreeScene = true;
        try
        {
            switch (value)
            {
                case TourRootNode:
                    _tourSubject ??= new TourSubject(_main.Document);
                    _main.Properties.SetTourSubject(_tourSubject);
                    break;

                case ScenesFolderNode:
                    _main.Properties.SetScene(null);
                    break;

                case SceneItemNode sn:
                    SelectedScene = sn.Scene;
                    // Directly update Properties in case SelectedScene didn't change
                    // (OnSelectedSceneChanged is skipped when the value is the same).
                    _main.Properties.SetScene(sn.Scene);
                    break;

                case InitialPovNode ipn:
                    SelectedScene = ipn.RelatedScene;
                    _main.Properties.SetScene(ipn.RelatedScene);
                    break;

                case ImageFileNode ifn:
                    SelectedScene = ifn.RelatedScene;
                    break;

                case MarkerItemNode mn:
                    SelectedScene = mn.RelatedScene;
                    if (mn.RelatedScene != null)
                    {
                        var editor = _main.GetOrCreateEditor(mn.RelatedScene);
                        editor.SelectedMarker = mn.Marker;
                    }
                    break;
            }
        }
        finally { _syncingTreeScene = false; }
    }

    private void OnScenePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        _main.MarkDirty();
        if (e.PropertyName == nameof(Scene.Title) && SelectedScene != null)
            _main.GetOrCreateEditor(SelectedScene).RefreshTitle();
    }

    // ── Commands ──────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task AddImageAsync()
    {
        var files = await _main.PickFilesAsync(
            "Select panorama image(s)",
            ["*.jpg", "*.jpeg", "*.png", "*.webp"]);

        var store = _main.Document.Store;
        if (store == null) return; // defensive: NewDocument and Open* always set a store

        foreach (var path in files)
        {
            var rawId = Path.GetFileNameWithoutExtension(path);
            var id    = new string(rawId.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
            if (string.IsNullOrEmpty(id)) id = "Scene";
            id = UniqueId(id, _main.Document.Scenes.Keys);

            var origExt = Path.GetExtension(path).ToLowerInvariant();
            if (string.IsNullOrEmpty(origExt)) origExt = ".jpg";

            string imageKey;
            var (imgStream, finalExt) = PrepareImageForStore(path, origExt);
            using (imgStream) imageKey = store.PutImage(id, finalExt, imgStream);

            var scene = new Scene { Id = id, Image = imageKey, Title = id };
            scene.RuntimeStore = store;
            scene.RequestImageReplace = () => ChangeSceneImageAsync(scene);
            _main.Document.Scenes[id] = scene;
            Scenes.Add(scene);
            var node = new SceneItemNode(scene, this, _main.Document.Default);
            _scenesFolder?.AddScene(node);
            _main.MarkDirty();
            // Seed thumbnail immediately so the tree row doesn't stay blank.
            RefreshThumbnailFor(scene);
            SelectedScene = scene;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedScene))]
    private void RemoveScene()
    {
        if (SelectedScene != null)
            DoRemoveScene(SelectedScene);
    }

    [RelayCommand(CanExecute = nameof(CanMoveSceneUp))]
    private void MoveSceneUp() => MoveSelectedScene(-1);

    [RelayCommand(CanExecute = nameof(CanMoveSceneDown))]
    private void MoveSceneDown() => MoveSelectedScene(1);

    private bool CanMoveSceneUp   => SelectedScene != null && Scenes.IndexOf(SelectedScene) > 0;
    private bool CanMoveSceneDown => SelectedScene != null && Scenes.IndexOf(SelectedScene) < Scenes.Count - 1;

    private void MoveSelectedScene(int direction)
    {
        if (SelectedScene == null) return;
        var idx = Scenes.IndexOf(SelectedScene);
        var newIdx = idx + direction;
        if (newIdx < 0 || newIdx >= Scenes.Count) return;

        Scenes.Move(idx, newIdx);

        if (_scenesFolder != null)
        {
            var node = _scenesFolder.Find(SelectedScene);
            if (node != null)
            {
                var children = _scenesFolder.Children;
                var nodeIdx = children.IndexOf(node);
                var newNodeIdx = nodeIdx + direction;
                if (newNodeIdx >= 0 && newNodeIdx < children.Count)
                    children.Move(nodeIdx, newNodeIdx);
            }
        }

        _main.Document.Scenes = Scenes.ToDictionary(s => s.Id, s => s);
        _main.MarkDirty();

        MoveSceneUpCommand.NotifyCanExecuteChanged();
        MoveSceneDownCommand.NotifyCanExecuteChanged();
    }

    // ── Node action methods (called by tree node commands) ────────────────────

    /// <summary>Prompts for a new ID and renames the scene if valid.</summary>
    internal async Task RenameSceneAsync(Scene scene)
    {
        var newId = await _main.InputDialogAsync("Rename Scene", "New scene ID:", scene.Id);
        if (newId == null) return;
        var err = _main.TryRenameScene(scene, newId);
        if (err != null)
            await _main.ShowErrorAsync("Rename failed", err);
    }

    /// <summary>Opens a file picker and replaces the scene's image.</summary>
    internal async Task ChangeSceneImageAsync(Scene scene)
    {
        var files = await _main.PickFilesAsync(
            "Select panorama image",
            ["*.jpg", "*.jpeg", "*.png", "*.webp"]);
        var path = files.FirstOrDefault();
        if (string.IsNullOrEmpty(path)) return;

        var store = _main.Document.Store;
        if (store == null) return;

        var oldKey = scene.Image;
        if (!string.IsNullOrEmpty(oldKey))
            BitmapCache.Invalidate(store.CacheKeyFor(oldKey));

        var origExt = Path.GetExtension(path).ToLowerInvariant();
        if (string.IsNullOrEmpty(origExt)) origExt = ".jpg";

        string newKey;
        var (imgStream, finalExt) = PrepareImageForStore(path, origExt);
        using (imgStream) newKey = store.PutImage(scene.Id, finalExt, imgStream);

        scene.Image = newKey;
        _main.MarkDirty();
        RefreshThumbnailFor(scene);
    }

    /// <summary>Removes a marker from its scene and resets Properties to the scene.</summary>
    internal void DeleteMarker(MarkerBase marker, Scene scene)
    {
        scene.Markers.Remove(marker);
        _main.Properties.SetScene(scene);
        _main.MarkDirty();
    }

    /// <summary>Called from SceneItemNode.RemoveCommand — removes a specific scene.</summary>
    internal void RemoveSceneFor(Scene scene) => DoRemoveScene(scene);

    private void DoRemoveScene(Scene scene)
    {
        if (_subscribedScene == scene)
        {
            scene.PropertyChanged -= OnScenePropertyChanged;
            _subscribedScene = null;
        }

        var treeNode = _scenesFolder?.Find(scene);
        var id = scene.Id;

        _main.Document.Scenes.Remove(id);
        Scenes.Remove(scene);
        if (treeNode != null) _scenesFolder?.RemoveScene(treeNode);

        _main.DockFactory?.CloseDocument(id);
        _main.MarkDirty();
        SelectedScene = Scenes.FirstOrDefault();
    }

    // ── Population ────────────────────────────────────────────────────────────

    public void LoadFromDocument(TourDocument doc)
    {
        if (_subscribedScene != null)
        {
            _subscribedScene.PropertyChanged -= OnScenePropertyChanged;
            _subscribedScene = null;
        }

        _tourSubject = null;
        ProjectStore = doc.Store;

        Scenes.Clear();
        foreach (var scene in doc.Scenes.Values)
            Scenes.Add(scene);

        // Inject runtime-only state so the PropertyGrid cell factory and image picker work.
        foreach (var scene in doc.Scenes.Values)
        {
            scene.RuntimeStore = doc.Store;
            scene.RequestImageReplace = () => ChangeSceneImageAsync(scene);
        }

        _scenesFolder = new ScenesFolderNode();
        foreach (var scene in doc.Scenes.Values)
            _scenesFolder.AddScene(new SceneItemNode(scene, this, doc.Default));

        var root = new TourRootNode(doc);
        root.Children.Add(_scenesFolder);

        TreeNodes.Clear();
        TreeNodes.Add(root);

        // Open the scene designated as default; fall back to first.
        var defaultId = doc.Default.FirstScene;
        SelectedScene = (!string.IsNullOrEmpty(defaultId) && doc.Scenes.TryGetValue(defaultId, out var defScene))
            ? defScene
            : Scenes.FirstOrDefault();
    }

    // ── Thumbnail helpers ─────────────────────────────────────────────────────

    /// <summary>
    /// Loads thumbnails for all visible scene nodes from BitmapCache.
    /// Called after PreCacheAsync warms the cache.
    /// </summary>
    internal void RefreshThumbnails()
    {
        if (_scenesFolder == null || ProjectStore == null) return;
        foreach (var node in _scenesFolder.Children.OfType<SceneItemNode>())
            LoadNodeThumbnail(node);
    }

    /// <summary>
    /// Refreshes the thumbnail for one specific scene's tree node.
    /// Called immediately after an image import or change.
    /// </summary>
    internal void RefreshThumbnailFor(Scene scene)
    {
        if (_scenesFolder == null || ProjectStore == null) return;
        var node = _scenesFolder.Find(scene);
        if (node != null) LoadNodeThumbnail(node);
    }

    private void LoadNodeThumbnail(SceneItemNode node)
    {
        if (ProjectStore == null || string.IsNullOrEmpty(node.Scene.Image)) return;
        var key = ProjectStore.CacheKeyFor(node.Scene.Image);
        var bmp = BitmapCache.Get(key, () => ProjectStore.GetImageStream(node.Scene.Image));
        node.SetThumbnail(bmp);
    }

    // ── Tree helpers ──────────────────────────────────────────────────────────

    public void RefreshSceneNodeLabel(Scene scene) =>
        _scenesFolder?.Find(scene)?.RefreshLabel();

    // ── Static helpers ────────────────────────────────────────────────────────

    public static string UniqueId(string baseId, ICollection<string> existingIds)
    {
        if (!existingIds.Contains(baseId)) return baseId;
        for (var i = 2; ; i++)
        {
            var candidate = $"{baseId}_{i}";
            if (!existingIds.Contains(candidate)) return candidate;
        }
    }

    /// <summary>
    /// Imports a pre-selected list of images using caller-supplied scene IDs.
    /// Called by <see cref="MainWindowViewModel.NewDocument"/> after the dialog collects
    /// the initial scene list, so the new project arrives pre-populated.
    /// </summary>
    internal void AddImagesFromPaths(IEnumerable<SceneImageSpec> specs)
    {
        var store = _main.Document.Store;
        if (store == null) return;

        Scene? firstAdded = null;
        foreach (var spec in specs)
        {
            var origExt = Path.GetExtension(spec.FilePath).ToLowerInvariant();
            if (string.IsNullOrEmpty(origExt)) origExt = ".jpg";

            string imageKey;
            var (imgStream, finalExt) = PrepareImageForStore(spec.FilePath, origExt);
            using (imgStream) imageKey = store.PutImage(spec.Id, finalExt, imgStream);

            var scene = new Scene { Id = spec.Id, Image = imageKey, Title = spec.Id };
            scene.RuntimeStore        = store;
            scene.RequestImageReplace = () => ChangeSceneImageAsync(scene);
            _main.Document.Scenes[spec.Id] = scene;
            Scenes.Add(scene);
            _scenesFolder?.AddScene(new SceneItemNode(scene, this, _main.Document.Default));
            _main.MarkDirty();
            RefreshThumbnailFor(scene);
            firstAdded ??= scene;
        }

        if (firstAdded != null)
            SelectedScene = firstAdded;
    }

    /// <summary>
    /// Opens an image file for ingestion into the store.  If the Transcode to JPEG
    /// setting is on and the file is not already a JPEG, transcodes via Skia first.
    /// Returns a stream (owned by caller) and the effective extension (".jpg" or original).
    /// </summary>
    internal static (Stream stream, string ext) PrepareImageForStore(string sourcePath, string origExt)
    {
        var s       = SettingsService.Current;
        var isJpeg  = origExt is ".jpg" or ".jpeg";

        if (s.TranscodeToJpeg && !isJpeg)
        {
            using var fs = File.OpenRead(sourcePath);
            return (JpegTranscoder.Transcode(fs, s.JpegQuality), ".jpg");
        }

        return (File.OpenRead(sourcePath), origExt);
    }
}
