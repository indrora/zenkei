using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Zenkei.Controls;
using Zenkei.Editing;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Services;
using Zenkei.Storage;

namespace Zenkei.ViewModels;

/// <summary>
/// Left dock tool — the Explorer.  Its header is the tour (title, scene count; click
/// to edit tour properties) and below it is a two-level tree: scenes, each expandable
/// to its markers.  Selection changes are pushed to PropertiesViewModel.
///
/// This class owns the scene list: every structural edit (add, remove, reorder,
/// replace image) is expressed with the primitives in the "Scene primitives" region
/// and run through <see cref="MainWindowViewModel.UndoStack"/>, so each is one undo step.
/// </summary>
public partial class SceneListViewModel : Tool
{
    private static readonly string[] ImagePatterns = ["*.jpg", "*.jpeg", "*.png", "*.webp"];

    private readonly MainWindowViewModel _main;
    // Document whose title the header is currently following.
    private TourDocument? _headerDoc;
    // Guard against SelectedScene ↔ SelectedTreeNode sync loops.
    private bool _syncingTreeScene;

    /// Scenes in document order.  <see cref="TourDocument.Scenes"/> is rebuilt from this
    /// list after every structural change (see <see cref="SyncSceneDictionary"/>).
    public ObservableCollection<Scene> Scenes { get; } = [];

    /// One <see cref="SceneItemNode"/> per scene, index-aligned with <see cref="Scenes"/>;
    /// bound to TreeView.ItemsSource.
    public ObservableCollection<SceneTreeNode> TreeNodes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedScene))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSceneCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveSceneUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveSceneDownCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameSceneCommand))]
    [NotifyCanExecuteChangedFor(nameof(ChangeSceneImageCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShiftSceneHalfTurnCommand))]
    [NotifyCanExecuteChangedFor(nameof(SetAsFirstSceneCommand))]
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
        Title = T(S.Explorer);
        CanClose = false;
        CanPin = true;
        CanFloat = true;

        Scenes.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(SceneSummary));
            OnPropertyChanged(nameof(HasScenes));
        };
    }

    // ── Header: the tour ──────────────────────────────────────────────────────

    /// Tour title for the panel header.
    public string TourTitle =>
        _main.Document.Information.Title is { Length: > 0 } title ? title : T(S.UntitledTour);

    /// "3 scenes" caption under the title.
    public string SceneSummary => Scenes.Count switch
    {
        0 => T(S.NoScenes),
        var n => T(S.SceneCount, n),
    };

    public bool HasScenes => Scenes.Count > 0;

    /// <summary>
    /// Opens Project Settings (the header's settings button).  The tour's settings live
    /// in that dialog only; the header text itself is not clickable.
    /// </summary>
    public System.Windows.Input.ICommand ProjectSettingsCommand => _main.ProjectSettingsCommand;

    private void OnTourInfoChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TourInfo.Title))
            OnPropertyChanged(nameof(TourTitle));
    }

    // ── Selection ─────────────────────────────────────────────────────────────

    partial void OnSelectedSceneChanged(Scene? value)
    {
        if (value == null)
        {
            // Last scene removed (or document replaced): don't leave Properties showing
            // an object that is no longer part of the tour.
            _main.Properties.SetScene(null);
            return;
        }

        _main.OpenScene(value);

        // Push scene to the unified Properties panel.
        _main.Properties.SetScene(value);

        // Sync tree highlight when SelectedScene is set programmatically (add/remove).
        if (!_syncingTreeScene)
        {
            _syncingTreeScene = true;
            try
            {
                // Keep a marker row of this scene selected (canvas ↔ tree agree on the
                // scene already); otherwise highlight the scene row.
                var onThisScene = SelectedTreeNode is MarkerItemNode mn && ReferenceEquals(mn.Scene, value);
                var node = FindNode(value);
                if (node != null && !onThisScene && SelectedTreeNode != node)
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
                case SceneItemNode sn:
                    SelectedScene = sn.Scene;
                    // Directly update Properties in case SelectedScene didn't change
                    // (OnSelectedSceneChanged is skipped when the value is the same).
                    _main.GetOrCreateEditor(sn.Scene).SelectedMarker = null;
                    _main.Properties.SetScene(sn.Scene);
                    break;

                case MarkerItemNode mn:
                    SelectedScene = mn.Scene;
                    // Selecting in the editor also moves Properties to the marker.
                    var editor = _main.GetOrCreateEditor(mn.Scene);
                    if (ReferenceEquals(editor.SelectedMarker, mn.Marker))
                        _main.Properties.SetMarker(mn.Marker, mn.Scene);
                    else
                        editor.SelectedMarker = mn.Marker;
                    break;
            }
        }
        finally { _syncingTreeScene = false; }
    }

    // ── Commands ──────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task AddImageAsync()
    {
        var files = (await _main.PickFilesAsync(T(S.SelectPanoramaImageS), ImagePatterns)).ToList();
        if (files.Count == 0) return;
        if (_main.Document.Store == null) return; // defensive: NewDocument and Open* always set a store

        var errors  = new List<string>();
        var partial = new List<string>(); // images that are not full panoramas

        // Several files picked at once are one undo step.
        using (files.Count > 1 ? _main.UndoStack.BeginGroup(T(S.AddSceneCount, files.Count)) : null)
        {
            foreach (var path in files)
            {
                var rawId = Path.GetFileNameWithoutExtension(path);
                var id    = new string(rawId.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
                if (string.IsNullOrEmpty(id)) id = "Scene";
                // Scenes added earlier in this loop are already in the document, so
                // their IDs take part in the uniqueness check.
                id = UniqueId(id, _main.Document.Scenes.Keys);

                if (!TryReadImage(path, out var bytes, out var ext, out var error))
                {
                    errors.Add(T(S.NameColonDetail, Path.GetFileName(path), error));
                    continue;
                }

                if (PartialPanoramaNote(Path.GetFileName(path), bytes, _main.Document.Default) is { } note)
                    partial.Add(note);

                var scene = new Scene
                {
                    Id    = id,
                    Image = ZipProjectStore.ImageKeyFor(id, ext),
                    Title = id,
                };
                var index = Scenes.Count;

                _main.UndoStack.Execute(new DelegateAction(T(S.Undo_AddScene),
                    redo: () => { InsertScene(scene, index, bytes); SelectedScene = scene; },
                    undo: () => DetachScene(scene),
                    scene));
            }
        }

        if (errors.Count > 0)
            await _main.ShowErrorAsync(T(S.SomeImagesCouldNotBeAdded), string.Join(Environment.NewLine, errors));
        await WarnAboutPartialPanoramasAsync(partial);
    }

    // ── Partial panoramas ─────────────────────────────────────────────────────

    /// <summary>
    /// One line for the import warning — "name — 4000 × 1000 (perhaps 360° × 90°)" —
    /// when <paramref name="bytes"/> is an image that is not a full 2:1 panorama; null
    /// when it is, when its size cannot be read, or when the tour's default coverage
    /// already fits it (a tour made of such images needs no warning for each one).
    /// </summary>
    internal static string? PartialPanoramaNote(string fileName, byte[] bytes, TourDefaults? defaults)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            if (ImageInfo.ReadDimensions(stream) is not { } size) return null;
            if (PanoramaCoverage.LooksFull(size.width, size.height)) return null;

            if (defaults != null && (defaults.Haov != null || defaults.Vaov != null))
            {
                var tourWide = new PanoramaCoverage(defaults.Haov ?? 360, defaults.Vaov ?? 180, defaults.VOffset ?? 0);
                if (tourWide.Fits(size.width, size.height)) return null;
            }

            var guess = PanoramaCoverage.Suggest(size.width, size.height);
            return T(S.Perhaps, fileName, size.width, size.height, Fmt(guess.Haov, "0.#"), Fmt(guess.Vaov, "0.#"));
        }
        catch
        {
            return null; // an unreadable header is not worth a warning
        }
    }

    /// <summary>
    /// Tells the user which of the images just added are not full panoramas, and what
    /// to do about it.  The images are in the project regardless; this only warns.
    /// </summary>
    private Task WarnAboutPartialPanoramasAsync(IReadOnlyList<string> notes)
    {
        if (notes == null || notes.Count == 0) return Task.CompletedTask;

        // {0} is the list of images, one per line.  Whole messages for one and for
        // several, so neither is assembled from fragments.
        var list = string.Join(Environment.NewLine, notes);
        var gap  = Environment.NewLine + Environment.NewLine;
        var message = notes.Count == 1
            ? T(S.PartialPanoramaImportWarning, list, gap)
            : T(S.PartialPanoramasImportWarning, list, gap);
        return _main.ShowWarningAsync(T(S.NotAFullPanorama, notes.Count), message);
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
        if (SelectedScene != null)
            MoveSceneBy(SelectedScene, direction);
    }

    /// <summary>Moves a scene one place up (-1) or down (+1) in the tour order; one undo step.</summary>
    internal void MoveSceneBy(Scene scene, int direction)
    {
        var from = Scenes.IndexOf(scene);
        var to   = from + direction;
        if (from < 0 || to < 0 || to >= Scenes.Count) return;

        _main.UndoStack.Execute(new DelegateAction(T(S.Undo_MoveScene),
            redo: () => MoveScene(scene, to),
            undo: () => MoveScene(scene, from),
            scene));
    }

    [RelayCommand(CanExecute = nameof(HasSelectedScene))]
    private Task RenameSceneAsync() =>
        SelectedScene != null ? RenameSceneAsync(SelectedScene) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasSelectedScene))]
    private Task ChangeSceneImageAsync() =>
        SelectedScene != null ? ChangeSceneImageAsync(SelectedScene) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasSelectedScene))]
    private Task ShiftSceneHalfTurnAsync() =>
        SelectedScene != null ? ShiftSceneHalfTurnAsync(SelectedScene) : Task.CompletedTask;

    /// <summary>Makes the selected scene the one the exported tour opens on.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedScene))]
    private void SetAsFirstScene()
    {
        if (SelectedScene != null)
            SetFirstScene(SelectedScene);
    }

    /// <summary>Makes <paramref name="scene"/> the one the exported tour opens on.</summary>
    internal void SetFirstScene(Scene scene)
    {
        // TourDefaults.FirstScene is [Undoable]; the tracker records this assignment.
        _main.Document.Default.FirstScene = scene.Id;
    }

    // ── Node action methods (called by tree node commands) ────────────────────

    /// <summary>Prompts for a new ID and renames the scene if valid.</summary>
    internal async Task RenameSceneAsync(Scene scene)
    {
        var newId = await _main.InputDialogAsync(T(S.RenameScene), T(S.NewSceneID), scene.Id);
        if (newId == null) return;
        var err = _main.TryRenameScene(scene, newId);
        if (err != null)
            await _main.ShowErrorAsync(T(S.RenameFailed), err);
    }

    /// <summary>Opens a file picker and replaces the scene's image.</summary>
    internal async Task ChangeSceneImageAsync(Scene scene)
    {
        var files = await _main.PickFilesAsync(T(S.SelectPanoramaImage), ImagePatterns);
        var path = files.FirstOrDefault();
        if (string.IsNullOrEmpty(path)) return;

        var store = _main.Document.Store;
        if (store == null) return;

        if (!TryReadImage(path, out var newBytes, out var ext, out var error))
        {
            await _main.ShowErrorAsync(T(S.CouldNotReplaceImage), T(S.NameColonDetail, Path.GetFileName(path), error));
            return;
        }

        // Keep the old image alive in the undo step so the replacement can be reverted.
        var oldKey   = scene.Image;
        var oldBytes = string.IsNullOrEmpty(oldKey) ? null : store.GetImageBytes(oldKey);
        var newKey   = ZipProjectStore.ImageKeyFor(scene.Id, ext);

        _main.UndoStack.Execute(new DelegateAction(T(S.Undo_ReplaceSceneImage),
            redo: () => SetSceneImage(scene, newKey, newBytes, replacesKey: oldKey),
            undo: () => SetSceneImage(scene, oldKey, oldBytes, replacesKey: newKey),
            scene));

        // A scene that already says what it covers has been dealt with; otherwise warn
        // as for a newly added image.
        if (scene.Haov == null && scene.Vaov == null
            && PartialPanoramaNote(Path.GetFileName(path), newBytes, _main.Document.Default) is { } note)
            await WarnAboutPartialPanoramasAsync([note]);
    }

    /// <summary>
    /// Swaps the left and right halves of the scene's panorama (a 180° turn of the view)
    /// and turns the scene's markers, opening view and compass with it, as one undo step.
    /// Fixes an export that cut the subject in two at the image edges.
    /// </summary>
    internal async Task ShiftSceneHalfTurnAsync(Scene scene)
    {
        var store = _main.Document.Store;
        if (store == null || string.IsNullOrEmpty(scene.Image)) return;

        // Only an image that wraps all the way round has edges that meet; shifting a
        // partial one would just put a hole in the middle of it.
        var coverage = PanoramaCoverage.For(scene, _main.Document.Default);
        if (coverage.Haov < 360)
        {
            await _main.ShowErrorAsync(T(S.CouldNotShiftImage), T(S.ShiftNeedsFullWidth, Fmt(coverage.Haov, "0.##")));
            return;
        }

        var key      = scene.Image;
        var oldBytes = store.GetImageBytes(key);
        var newBytes = oldBytes == null ? null : PanoramaShifter.ShiftHalfTurn(oldBytes);
        if (newBytes == null)
        {
            await _main.ShowErrorAsync(T(S.CouldNotShiftImage), T(S.ShiftCannotWriteImage));
            return;
        }

        // Taken before anything moves so undo can put every angle back exactly.
        var angles = new PanoramaShifter.HalfTurnAngles(scene);

        _main.UndoStack.Execute(new DelegateAction(T(S.Undo_ShiftSceneHalfTurn),
            redo: () => { SetSceneImage(scene, key, newBytes, replacesKey: key); angles.Apply(); },
            undo: () => { SetSceneImage(scene, key, oldBytes, replacesKey: key); angles.Restore(); },
            scene));
    }

    /// <summary>Removes a marker from its scene (recorded for undo by the change tracker).</summary>
    internal void DeleteMarker(MarkerBase marker, Scene scene)
    {
        // The scene's editor clears its selection when the marker leaves the list,
        // which also moves Properties back to the scene.
        scene.Markers.Remove(marker);
    }

    /// <summary>Called from SceneItemNode.RemoveCommand — removes a specific scene.</summary>
    internal void RemoveSceneFor(Scene scene) => DoRemoveScene(scene);

    private void DoRemoveScene(Scene scene)
    {
        var index = Scenes.IndexOf(scene);
        if (index < 0) return;

        // Hold the image bytes in the undo step: DetachScene drops them from the store.
        var store = _main.Document.Store;
        var bytes = store != null && !string.IsNullOrEmpty(scene.Image)
            ? store.GetImageBytes(scene.Image)
            : null;

        _main.UndoStack.Execute(new DelegateAction(T(S.Undo_RemoveScene),
            redo: () => DetachScene(scene),
            undo: () => { InsertScene(scene, index, bytes); SelectedScene = scene; },
            scene));
    }

    // ── Scene primitives (shared by the commands above and their undo steps) ──

    /// <summary>
    /// Adds <paramref name="scene"/> to the document at <paramref name="index"/>: store,
    /// scene list, tree and change tracking.  <paramref name="imageBytes"/> is written to
    /// the store under <c>scene.Image</c> when given.
    /// </summary>
    private void InsertScene(Scene scene, int index, byte[]? imageBytes)
    {
        if (Scenes.Contains(scene)) return; // defensive: never list a scene twice

        var doc   = _main.Document;
        var store = doc.Store;
        if (store != null && imageBytes != null && !string.IsNullOrEmpty(scene.Image))
        {
            store.PutImageBytes(scene.Image, imageBytes);
            BitmapCache.Invalidate(store.CacheKeyFor(scene.Image));
        }

        // Runtime-only state used by the PropertyGrid image cell.
        scene.RuntimeStore        = store;
        scene.RequestImageReplace = () => ChangeSceneImageAsync(scene);

        index = Math.Clamp(index, 0, Scenes.Count);
        Scenes.Insert(index, scene);
        SyncSceneDictionary();
        TreeNodes.Insert(Math.Min(index, TreeNodes.Count), new SceneItemNode(scene, this, doc.Default));
        _main.TrackScene(scene);

        // Seed the thumbnail immediately so the tree row doesn't stay blank.
        RefreshThumbnailFor(scene);
        NotifyMoveCommands();
    }

    /// <summary>
    /// Removes <paramref name="scene"/> from the document: scene list, tree, editor tab
    /// and its image in the store.  The inverse of <see cref="InsertScene"/>.
    /// </summary>
    private void DetachScene(Scene scene)
    {
        var index = Scenes.IndexOf(scene);
        if (index < 0) return;

        var store = _main.Document.Store;
        if (store != null && !string.IsNullOrEmpty(scene.Image))
        {
            store.DeleteImage(scene.Image);
            BitmapCache.Invalidate(store.CacheKeyFor(scene.Image));
        }

        // Decide before any tab closes: closing can shuffle which tab is in front.
        var wasSelected = SelectedScene == null || ReferenceEquals(SelectedScene, scene);

        var node = FindNode(scene);
        Scenes.RemoveAt(index);
        SyncSceneDictionary();
        if (node != null)
        {
            TreeNodes.Remove(node);
            node.Detach();
        }

        _main.CloseEditor(scene);

        // Keep the user's selection unless it was the scene that just went away;
        // then fall to the neighbour that took its place (and bring its tab forward).
        if (wasSelected)
            SelectedScene = Scenes.Count > 0 ? Scenes[Math.Min(index, Scenes.Count - 1)] : null;
        NotifyMoveCommands();
    }

    private void MoveScene(Scene scene, int newIndex)
    {
        var index = Scenes.IndexOf(scene);
        if (index < 0 || newIndex < 0 || newIndex >= Scenes.Count || index == newIndex) return;

        Scenes.Move(index, newIndex);
        SyncSceneDictionary();

        var nodeIndex = FindNode(scene) is { } node ? TreeNodes.IndexOf(node) : -1;
        if (nodeIndex >= 0 && newIndex < TreeNodes.Count && nodeIndex != newIndex)
        {
            // Moving a row can drop the TreeView's selection; put it back afterwards.
            var selected = SelectedTreeNode;
            TreeNodes.Move(nodeIndex, newIndex);
            if (selected != null && !ReferenceEquals(SelectedTreeNode, selected))
                SelectedTreeNode = selected;
        }
        NotifyMoveCommands();
    }

    /// <summary>
    /// Points <paramref name="scene"/> at image <paramref name="key"/>, writing
    /// <paramref name="bytes"/> there when given and dropping the entry it replaces.
    /// </summary>
    private void SetSceneImage(Scene scene, string key, byte[]? bytes, string? replacesKey)
    {
        var store = _main.Document.Store;
        if (store == null) return;

        if (!string.IsNullOrEmpty(replacesKey)
            && !string.Equals(replacesKey, key, StringComparison.OrdinalIgnoreCase))
        {
            store.DeleteImage(replacesKey);
            BitmapCache.Invalidate(store.CacheKeyFor(replacesKey));
        }

        if (!string.IsNullOrEmpty(key))
        {
            if (bytes != null) store.PutImageBytes(key, bytes);
            // The key is often unchanged (same scene ID + extension) while the bytes
            // differ, so the decoded bitmap must be dropped explicitly.
            BitmapCache.Invalidate(store.CacheKeyFor(key));
        }

        // Scene.Image always notifies, so the canvas reloads even for an identical key.
        scene.Image = key ?? "";
        RefreshThumbnailFor(scene);
    }

    /// <summary>
    /// Rebuilds <see cref="TourDocument.Scenes"/> from <see cref="Scenes"/> so the saved
    /// order always matches the tree.  (A Dictionary only keeps insertion order until
    /// the first removal, so it cannot be edited in place.)
    /// </summary>
    internal void SyncSceneDictionary()
    {
        var map = new Dictionary<string, Scene>(Scenes.Count);
        foreach (var scene in Scenes)
            map[scene.Id] = scene; // indexer: a duplicate ID must not throw mid-edit
        _main.Document.Scenes = map;
    }

    private void NotifyMoveCommands()
    {
        MoveSceneUpCommand.NotifyCanExecuteChanged();
        MoveSceneDownCommand.NotifyCanExecuteChanged();
    }

    // ── Population ────────────────────────────────────────────────────────────

    public void LoadFromDocument(TourDocument doc)
    {
        // Nodes of the previous document must stop listening to its model objects.
        foreach (var old in TreeNodes.OfType<SceneItemNode>())
            old.Detach();
        TreeNodes.Clear();

        // Follow the new document's title in the header.
        if (_headerDoc != null)
            _headerDoc.Information.PropertyChanged -= OnTourInfoChanged;
        _headerDoc = doc;
        doc.Information.PropertyChanged += OnTourInfoChanged;
        OnPropertyChanged(nameof(TourTitle));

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

        foreach (var scene in doc.Scenes.Values)
            TreeNodes.Add(new SceneItemNode(scene, this, doc.Default));

        // Open the scene designated as default; fall back to first.
        var defaultId = doc.Default.FirstScene;
        var initial = (!string.IsNullOrEmpty(defaultId) && doc.Scenes.TryGetValue(defaultId, out var defScene))
            ? defScene
            : Scenes.FirstOrDefault();

        // Force the change handler even when the value is "the same" (null → null on an
        // empty project) so Properties never keeps a subject from the previous document.
        if (ReferenceEquals(SelectedScene, initial))
            OnSelectedSceneChanged(initial);
        else
            SelectedScene = initial;
    }

    // ── Thumbnail helpers ─────────────────────────────────────────────────────

    /// <summary>
    /// Loads thumbnails for all visible scene nodes from BitmapCache.
    /// Called after PreCacheAsync warms the cache.
    /// </summary>
    internal void RefreshThumbnails()
    {
        if (ProjectStore == null) return;
        foreach (var node in TreeNodes.OfType<SceneItemNode>())
            LoadNodeThumbnail(node);
    }

    /// <summary>
    /// Refreshes the thumbnail for one specific scene's tree node.
    /// Called immediately after an image import or change.
    /// </summary>
    internal void RefreshThumbnailFor(Scene scene)
    {
        if (ProjectStore == null) return;
        var node = FindNode(scene);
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

    public void RefreshSceneNodeLabel(Scene scene) => FindNode(scene)?.RefreshLabel();

    /// The tree row for <paramref name="scene"/>, or null if it is not in the tour.
    private SceneItemNode? FindNode(Scene scene) =>
        TreeNodes.OfType<SceneItemNode>().FirstOrDefault(n => ReferenceEquals(n.Scene, scene));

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
    /// These scenes are the project's starting content, not edits: they are not undoable.
    /// </summary>
    internal void AddImagesFromPaths(IEnumerable<SceneImageSpec> specs)
    {
        if (_main.Document.Store == null) return;

        Scene? firstAdded = null;
        var errors  = new List<string>();
        var partial = new List<string>(); // images that are not full panoramas

        using (_main.UndoStack.SuppressRecording())
        {
            foreach (var spec in specs)
            {
                if (!TryReadImage(spec.FilePath, out var bytes, out var ext, out var error))
                {
                    errors.Add(T(S.NameColonDetail, Path.GetFileName(spec.FilePath), error));
                    continue;
                }

                var scene = new Scene
                {
                    Id    = spec.Id,
                    Image = ZipProjectStore.ImageKeyFor(spec.Id, ext),
                    Title = spec.Id,
                };
                InsertScene(scene, Scenes.Count, bytes);
                firstAdded ??= scene;
                if (PartialPanoramaNote(Path.GetFileName(spec.FilePath), bytes, _main.Document.Default) is { } note)
                    partial.Add(note);
            }
        }

        if (firstAdded != null)
        {
            _main.MarkDirty(); // a new project with content has something worth saving
            SelectedScene = firstAdded;
        }

        if (errors.Count > 0)
            _ = _main.ShowErrorAsync(T(S.SomeImagesCouldNotBeAdded), string.Join(Environment.NewLine, errors));
        _ = WarnAboutPartialPanoramasAsync(partial);
    }

    /// <summary>
    /// Reads an image file fully into memory, ready for the project store.  Never
    /// throws: a missing or unreadable file is reported through <paramref name="error"/>.
    /// </summary>
    private static bool TryReadImage(string sourcePath, out byte[] bytes, out string ext, out string error)
    {
        bytes = [];
        ext   = "";
        error = "";
        try
        {
            var origExt = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (string.IsNullOrEmpty(origExt)) origExt = ".jpg";

            var (stream, finalExt) = PrepareImageForStore(sourcePath, origExt);
            using (stream)
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                bytes = buffer.ToArray();
            }

            if (bytes.Length == 0)
            {
                error = T(S.TheFileIsEmpty);
                return false;
            }

            ext = finalExt;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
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
