using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Zenkei.Controls;
using Zenkei.Models;
using Zenkei.Models.Markers;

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
                    // (OnSelectedSceneChanged is skipped when the value is the same,
                    // e.g. user was viewing a marker and then re-selects the scene node).
                    _main.Properties.SetScene(sn.Scene);
                    break;

                case InitialPovNode ipn:
                    SelectedScene = ipn.RelatedScene;
                    _main.Properties.SetScene(ipn.RelatedScene);
                    break;

                case ImageFileNode ifn:
                    // Show the scene properties (Image path now editable there).
                    SelectedScene = ifn.RelatedScene;
                    break;

                case MarkerItemNode mn:
                    SelectedScene = mn.RelatedScene;
                    // Setting SelectedMarker on the editor triggers Properties.SetMarker via
                    // PanoramaEditorViewModel.OnSelectedMarkerChanged.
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

        if (store != null)
        {
            // ZIP mode: import images into the archive
            foreach (var path in files)
            {
                var rawId = Path.GetFileNameWithoutExtension(path);
                var id    = new string(rawId.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
                if (string.IsNullOrEmpty(id)) id = "Scene";
                id = UniqueId(id, _main.Document.Scenes.Keys);

                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (string.IsNullOrEmpty(ext)) ext = ".jpg";

                string imageKey;
                using (var fs = File.OpenRead(path))
                    imageKey = store.PutImage(id, ext, fs);

                var scene = new Scene { Id = id, Image = imageKey, Title = id };
                _main.Document.Scenes[id] = scene;
                Scenes.Add(scene);
                _scenesFolder?.AddScene(new SceneItemNode(scene, this, _main.Document.Default));
                _main.MarkDirty();
                SelectedScene = scene;
            }
        }
        else
        {
            // Legacy .yml mode: require images to live inside the project directory
            var projectBaseDir = _main.Document.FilePath != null
                ? Path.GetDirectoryName(Path.GetFullPath(_main.Document.FilePath))
                : null;

            foreach (var path in files)
            {
                string imagePath;
                try { imagePath = _main.RelativizeImagePath(path); }
                catch (ArgumentException ex)
                {
                    await _main.ShowErrorAsync("Image rejected", ex.Message);
                    continue;
                }

                if (IsDuplicateImage(path, projectBaseDir))
                {
                    await _main.ShowErrorAsync("Duplicate image",
                        $"Another scene already uses this image:\n{Path.GetFileName(path)}");
                    continue;
                }

                var scene = CreateSceneFromImagePath(imagePath);
                scene.BaseDirectory = projectBaseDir;
                _main.Document.Scenes[scene.Id] = scene;
                Scenes.Add(scene);
                _scenesFolder?.AddScene(new SceneItemNode(scene, this, _main.Document.Default));
                _main.MarkDirty();
                SelectedScene = scene;
            }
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

        // Mirror the reorder in the tree folder children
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

        // Rebuild dict in new order so the serialiser emits scenes in the right sequence
        _main.Document.Scenes = Scenes.ToDictionary(s => s.Id, s => s);
        _main.MarkDirty();

        // Re-evaluate can-execute for both commands after the move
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

        if (store != null)
        {
            // ZIP mode: replace entry in the archive
            var oldKey = scene.Image;
            if (!string.IsNullOrEmpty(oldKey))
                BitmapCache.Invalidate(store.CacheKeyFor(oldKey));

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = ".jpg";

            string newKey;
            using (var fs = File.OpenRead(path))
                newKey = store.PutImage(scene.Id, ext, fs);

            scene.Image = newKey;
            _main.MarkDirty();
        }
        else
        {
            // Legacy .yml mode: validate path is inside the project directory
            string imagePath;
            try { imagePath = _main.RelativizeImagePath(path); }
            catch (ArgumentException ex)
            {
                await _main.ShowErrorAsync("Image rejected", ex.Message);
                return;
            }

            var baseDir = _main.Document.FilePath != null
                ? Path.GetDirectoryName(Path.GetFullPath(_main.Document.FilePath))
                : null;
            if (IsDuplicateImage(path, baseDir, excludeScene: scene))
            {
                await _main.ShowErrorAsync("Duplicate image",
                    $"Another scene already uses this image:\n{Path.GetFileName(path)}");
                return;
            }

            var oldResolved = scene.ResolvedImagePath;
            if (!string.IsNullOrEmpty(oldResolved))
                BitmapCache.Invalidate(oldResolved);

            scene.Image = imagePath;
            scene.BaseDirectory = baseDir;
            _main.MarkDirty();
        }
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

        // Invalidate the cached TourSubject so a fresh one wraps the new document.
        _tourSubject = null;

        Scenes.Clear();
        foreach (var scene in doc.Scenes.Values)
            Scenes.Add(scene);

        // Build the project tree.
        _scenesFolder = new ScenesFolderNode();
        foreach (var scene in doc.Scenes.Values)
            _scenesFolder.AddScene(new SceneItemNode(scene, this, doc.Default));

        var root = new TourRootNode(doc);
        root.Children.Add(_scenesFolder);

        TreeNodes.Clear();
        TreeNodes.Add(root);

        SelectedScene = Scenes.FirstOrDefault();
    }

    // ── Tree helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// Refreshes the tree label for a scene node after an ID rename.
    /// Called by <see cref="MainWindowViewModel.TryRenameScene"/> on success.
    /// </summary>
    public void RefreshSceneNodeLabel(Scene scene) =>
        _scenesFolder?.Find(scene)?.RefreshLabel();

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns true if any scene (other than <paramref name="excludeScene"/>) already
    /// references the same resolved absolute image path as <paramref name="candidatePath"/>.
    /// </summary>
    private bool IsDuplicateImage(string candidatePath, string? baseDir, Scene? excludeScene = null)
    {
        var resolved = Path.GetFullPath(candidatePath);
        return _main.Document.Scenes.Values
            .Where(s => s != excludeScene && !string.IsNullOrEmpty(s.Image))
            .Select(s => Path.IsPathRooted(s.Image)
                ? Path.GetFullPath(s.Image)
                : Path.GetFullPath(Path.Combine(baseDir ?? ".", s.Image)))
            .Any(r => string.Equals(r, resolved, StringComparison.OrdinalIgnoreCase));
    }

    // ── Static helpers ────────────────────────────────────────────────────────

    internal static Scene CreateSceneFromImagePath(string imagePath)
    {
        var raw = Path.GetFileNameWithoutExtension(imagePath);
        var id  = new string(raw.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        if (string.IsNullOrEmpty(id)) id = "Scene";
        return new Scene { Id = id, Image = imagePath, Title = id };
    }

    public static string UniqueId(string baseId, ICollection<string> existingIds)
    {
        if (!existingIds.Contains(baseId)) return baseId;
        for (var i = 2; ; i++)
        {
            var candidate = $"{baseId}_{i}";
            if (!existingIds.Contains(candidate)) return candidate;
        }
    }
}
