using System.Collections.Generic;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Zenkei.Controls;
using Zenkei.Editing;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Serialization;
using Zenkei.Services;
using Zenkei.Storage;

namespace Zenkei.ViewModels;

/// <summary>A single scene entry collected by the New Project dialog.</summary>
public record SceneImageSpec(string Id, string FilePath);

/// <summary>Options returned by the New Project dialog.</summary>
public record NewProjectOptions(string Title, string Author, double HFov, IReadOnlyList<SceneImageSpec> Scenes);

public partial class MainWindowViewModel : ViewModelBase
{
    // ── Dock layout ───────────────────────────────────────────────────────────

    public DockFactory? DockFactory { get; private set; }

    [ObservableProperty]
    private IRootDock? _layout;

    // ── Sub-panels ────────────────────────────────────────────────────────────

    public SceneListViewModel  SceneList   { get; private set; }
    public PropertiesViewModel Properties  { get; private set; }

    // ── Document state ────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private TourDocument _document = new();

    /// True when the document differs from what is on disk.  Derived state — set only
    /// by <see cref="RefreshDirty"/> from the undo stack's save point plus
    /// <see cref="_dirtyOutsideUndo"/>.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isDirty;

    // ── Undo / redo ───────────────────────────────────────────────────────────

    /// <summary>Edit history of the open document; cleared whenever a document is loaded.</summary>
    public UndoStack UndoStack { get; } = new();

    // Observes the document model and records its changes on UndoStack.
    private readonly DocumentChangeTracker _tracker;

    // Set by MarkDirty(): a change that did not go through the undo stack, so undoing
    // back to the save point must not report the document as unmodified.
    private bool _dirtyOutsideUndo;

    [ObservableProperty] private string _memoryUsageText   = "";
    [ObservableProperty] private string _processMemoryText = "";
    [ObservableProperty] private string _cacheMemoryText   = "";
    [ObservableProperty] private string _storeMemoryText   = "";

    // ── Progress reporting ────────────────────────────────────────────────────

    /// 0.0–1.0; meaningful only when IsProgressVisible is true.
    [ObservableProperty]
    private double _progressValue;

    /// Short human-readable description of the running operation.
    [ObservableProperty]
    private string _progressText = "";

    /// True while a long-running operation (export, pre-cache) is active.
    [ObservableProperty]
    private bool _isProgressVisible;

    /// True from the moment PreCacheAsync starts decoding until it finishes or is cancelled.
    [ObservableProperty]
    private bool _isPreCaching;

    private CancellationTokenSource? _preCacheCts;

    public string WindowTitle => Document.CurrentPath != null
        ? $"{Path.GetFileName(Document.CurrentPath)}{(IsDirty ? "*" : "")} — Zenkei"
        : $"Untitled{(IsDirty ? "*" : "")} — Zenkei";

    // Maps scene → its editor (so we reuse tabs instead of duplicating).  Keyed by the
    // Scene object rather than its ID: IDs change on rename and can be reused after a
    // scene is removed, the object identity cannot.
    private readonly Dictionary<Scene, PanoramaEditorViewModel> _editors =
        new(ReferenceEqualityComparer.Instance);

    private DispatcherTimer? _memTimer;

    // ── Dialog delegates (set by the View) ───────────────────────────────────

    public Func<string, string[], Task<IEnumerable<string>>>? FilePickerDelegate      { get; set; }
    public Func<string, string[], Task<string?>>?             SaveFilePickerDelegate  { get; set; }
    public Func<string, string[], Task<string?>>?             OpenFilePickerDelegate  { get; set; }
    /// Returns the chosen directory path, or null if the user cancelled.
    public Func<string, Task<string?>>?                       FolderPickerDelegate    { get; set; }
    public Func<string, string, Task>?                        ShowErrorDelegate       { get; set; }
    /// title, prompt, defaultValue → user string or null on cancel
    public Func<string, string, string, Task<string?>>?       InputDialogDelegate     { get; set; }
    public Func<Task>?                                        OpenSettingsDelegate    { get; set; }
    /// title, message → true if user chose to discard
    public Func<string, string, Task<bool>>?                  ConfirmDialogDelegate   { get; set; }
    /// Returns NewProjectOptions, or null if the user cancelled
    public Func<Task<NewProjectOptions?>>?                    NewProjectDialogDelegate { get; set; }
    /// doc, sceneIds → true if user clicked OK (changes applied to doc)
    public Func<TourDocument, IEnumerable<string>, Task<bool>>? ProjectSettingsDialogDelegate { get; set; }

    public MainWindowViewModel()
    {
        // Order matters: the Explorer subscribes to the Properties panel's subject.
        Properties = new PropertiesViewModel(this);
        SceneList  = new SceneListViewModel(this);

        _tracker = new DocumentChangeTracker(UndoStack, MarkDirty);
        UndoStack.Changed += (_, _) => OnUndoStackChanged();
        UndoStack.Applied += (action, _) => RevealChange(action);
        UndoStack.Failed  += OnUndoFailed;

        // Start with a fresh in-memory ZIP project so images can be added immediately
        // without choosing a save location first.
        Document = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        _tracker.Attach(Document);

        DockFactory = new DockFactory(SceneList, Properties, new OutputViewModel());
        Layout = DockFactory.CreateLayout();
        DockFactory.InitLayout(Layout);

        SceneList.LoadFromDocument(Document);

        _memTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _memTimer.Tick += (_, _) => UpdateMemoryUsage();
        _memTimer.Start();
        UpdateMemoryUsage();
    }

    private void UpdateMemoryUsage()
    {
        var rss   = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
        var rssMb = rss / (1024 * 1024);
        MemoryUsageText = $"{rssMb} MB";

        ProcessMemoryText = $"Process working set: {rssMb} MB";

        var (live, dead, cacheBytes) = BitmapCache.GetStats();
        var cacheMb = cacheBytes / (1024.0 * 1024.0);
        CacheMemoryText = dead == 0
            ? $"Decoded bitmaps: {live} · {cacheMb:F1} MB"
            : $"Decoded bitmaps: {live} live · {dead} evicted · {cacheMb:F1} MB";

        var store = Document.Store;
        if (store != null)
        {
            var (images, storeBytes) = store.GetStats();
            var storeMb = storeBytes / (1024.0 * 1024.0);
            StoreMemoryText = $"Project archive: {images} image{(images == 1 ? "" : "s")} · {storeMb:F1} MB";
        }
        else
        {
            StoreMemoryText = "Project archive: —";
        }
    }

    /// <summary>Forwards to SceneListViewModel.AddImageCommand for toolbar binding.</summary>
    public ICommand AddSceneCommand    => SceneList.AddImageCommand;
    public ICommand RemoveSceneCommand => SceneList.RemoveSceneCommand;

    public ICommand ZoomFitCommand => new RelayCommand(() => { });

    private void BeginProgress(string text)
    {
        ProgressText    = text;
        ProgressValue   = 0;
        IsProgressVisible = true;
    }

    private void UpdateProgress(int current, int total, string? text = null)
    {
        ProgressValue = total > 0 ? (double)current / total : 0;
        if (text != null) ProgressText = text;
    }

    private void EndProgress()
    {
        IsProgressVisible = false;
        ProgressValue     = 0;
        ProgressText      = "";
    }

    /// <summary>
    /// Cancels any in-flight pre-cache operation.  Call before disposing the old store
    /// to guarantee the pre-cache loop can't access a disposed ZipProjectStore.
    /// </summary>
    private void CancelPreCache()
    {
        _preCacheCts?.Cancel();
        _preCacheCts = null;
        IsPreCaching = false;
    }

    [RelayCommand]
    private async Task OpenSettings() =>
        await (OpenSettingsDelegate?.Invoke() ?? Task.CompletedTask);

    // ── Document operations ───────────────────────────────────────────────────

    [RelayCommand]
    private async Task NewDocument()
    {
        if (!await ConfirmDiscardAsync()) return;

        NewProjectOptions? opts = null;
        if (NewProjectDialogDelegate != null)
        {
            opts = await NewProjectDialogDelegate();
            if (opts == null) return; // user cancelled the dialog
        }

        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };

        if (opts != null)
        {
            doc.Information.Title  = opts.Title;
            doc.Information.Author = opts.Author;
            doc.Default.HFov       = opts.HFov;
        }

        ReplaceDocument(doc, dirty: false);

        // Import scene images that were queued in the dialog.
        if (opts?.Scenes is { Count: > 0 } scenes)
        {
            SceneList.AddImagesFromPaths(scenes);
            if (SettingsService.Current.PreCacheOnOpen)
                _ = PreCacheAsync(Document);
        }
    }

    [RelayCommand]
    private async Task OpenDocumentAsync()
    {
        if (!await ConfirmDiscardAsync()) return;

        var path = await OpenFilePicker("Open Tour File", ["*.zkp", "*.yml", "*.yaml"]);
        if (path == null) return;

        try
        {
            bool legacyMigrated = false;
            TourDocument doc;
            if (path.EndsWith(".zkp", StringComparison.OrdinalIgnoreCase))
            {
                var store = ZipProjectStore.OpenFromFile(path);
                doc = TourYamlSerializer.LoadFromStore(store);
            }
            else
            {
                // Legacy .yml — load then immediately migrate into an in-memory store.
                doc = TourYamlSerializer.Load(path);
                MigrateDocumentToStore(doc);
                legacyMigrated = true;
            }

            // A migrated legacy project is dirty so the user knows to save it as .zkp.
            ReplaceDocument(doc, dirty: legacyMigrated);

            if (legacyMigrated)
                AppLog.Info($"Imported legacy .yml: {Path.GetFileName(path)} — save as .zkp to preserve.");
            else
                AppLog.Info($"Opened: {Path.GetFileName(path)}");

            if (SettingsService.Current.PreCacheOnOpen)
                _ = PreCacheAsync(doc);
        }
        catch (Exception ex)
        {
            await ShowError("Open failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveDocumentAsync()
    {
        if (Document.CurrentPath == null)
        {
            await SaveDocumentAsAsync();
            return;
        }
        await DoSaveAsync(Document.CurrentPath);
    }

    [RelayCommand]
    private async Task SaveDocumentAsAsync()
    {
        // .zkp is the only save format; legacy .yml projects are migrated automatically.
        var path = await SaveFilePicker("Save Tour File As…", ["*.zkp"]);
        if (path == null) return;
        if (!path.EndsWith(".zkp", StringComparison.OrdinalIgnoreCase)) path += ".zkp";

        if (Document.Store == null)
            MigrateDocumentToStore(Document);

        await DoSaveAsync(path);
    }

    [RelayCommand]
    private async Task ProjectSettings()
    {
        if (ProjectSettingsDialogDelegate == null) return;

        // The dialog writes straight to the document on OK.  Group whatever it changes
        // into one undo step; if nothing changed (or it was cancelled) no step is added.
        using (UndoStack.BeginGroup("Edit Project Settings"))
            await ProjectSettingsDialogDelegate(Document, Document.Scenes.Keys);
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        var outDir = FolderPickerDelegate != null
            ? await FolderPickerDelegate("Choose export folder")
            : await SaveFilePicker("Export — choose a file inside the target folder", []);
        if (outDir == null) return;
        // SaveFilePicker fallback gives a file path; take the directory.
        if (!Directory.Exists(outDir))
            outDir = Path.GetDirectoryName(outDir) ?? outDir;

        var error = await ExportToAsync(outDir);
        if (error != null)
            await ShowError("Export failed", error);
    }

    /// <summary>
    /// Exports the open document as a Pannellum tour into <paramref name="outDir"/>.
    /// Shows no dialogs, so it also serves the <c>--export</c> command-line switch:
    /// returns null on success, otherwise the error message.
    /// Must be called on the UI thread; the file work runs on a worker thread.
    /// </summary>
    public async Task<string?> ExportToAsync(string outDir)
    {
        if (string.IsNullOrWhiteSpace(outDir)) return "No export folder was given.";

        // Capture document ref before leaving the UI thread.
        var doc = Document;
        int total = doc.Scenes.Count(kv => !string.IsNullOrEmpty(kv.Value.Image));

        BeginProgress($"Exporting 0/{total} scenes…");

        // Progress callback marshals back to the UI thread.
        var uiProgress = new Progress<(int current, int total2, string msg)>(p =>
        {
            if (p.total2 > 0)
                UpdateProgress(p.current, p.total2, $"Exporting {p.current}/{p.total2} scenes…");
            AppLog.Info(p.msg);
        });

        try
        {
            AppLog.Info($"Exporting to: {outDir}");

            // Marker icon glyphs are Avalonia objects, so they are rendered here on the
            // UI thread; the exporter only writes the resulting PNG bytes.
            var iconPngs = MarkerIconRenderer.RenderGlyphPngs(PannellumExporter.UsedBuiltInIconNames(doc));

            await Task.Run(() =>
                PannellumExporter.Export(doc, outDir,
                    log: msg => ((IProgress<(int,int,string)>)uiProgress).Report((0, 0, msg)),
                    onProgress: (cur, tot) =>
                        ((IProgress<(int,int,string)>)uiProgress).Report((cur, tot, $"Scene {cur}/{tot}")),
                    markerIconPngs: iconPngs));
            AppLog.Info("Export complete.");
            return null;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Export failed: {ex.Message}");
            return ex.Message;
        }
        finally
        {
            EndProgress();
        }
    }

    private async Task DoSaveAsync(string path)
    {
        try
        {
            // Ensure there's always a default scene so the viewer knows where to start.
            // A save-time fix-up, not a user edit: keep it out of the undo history.
            if (string.IsNullOrEmpty(Document.Default.FirstScene) && Document.Scenes.Count > 0)
            {
                using (UndoStack.SuppressRecording())
                    Document.Default.FirstScene = Document.Scenes.Keys.First();
            }

            if (Document.Store != null)
            {
                TourYamlSerializer.SaveManifestToStore(Document);
                Document.Store.SaveToFile(path);
            }
            else
            {
                Document.FilePath = path;
                TourYamlSerializer.Save(Document, path);
            }
            // The current history position is now what is on disk.
            _dirtyOutsideUndo = false;
            UndoStack.MarkSaved();
            RefreshDirty();
            // CurrentPath may have just been set for the first time; force a title refresh.
            OnPropertyChanged(nameof(WindowTitle));
            AppLog.Info($"Saved: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            await ShowError("Save failed", ex.Message);
        }
    }

    // ── Startup file open (command-line arg) ─────────────────────────────────

    /// <summary>
    /// Opens a project without any dialogs (command-line argument, tests).
    /// Returns false — after logging the reason — if the file could not be loaded;
    /// the current document is left untouched in that case.
    /// </summary>
    /// <param name="preCache">False skips background image decoding (batch export).</param>
    public bool OpenDocumentFromPath(string path, bool preCache = true)
    {
        try
        {
            bool legacyMigrated = false;
            TourDocument doc;
            if (path.EndsWith(".zkp", StringComparison.OrdinalIgnoreCase))
            {
                var store = ZipProjectStore.OpenFromFile(path);
                doc = TourYamlSerializer.LoadFromStore(store);
            }
            else
            {
                doc = TourYamlSerializer.Load(path);
                MigrateDocumentToStore(doc);
                legacyMigrated = true;
            }

            ReplaceDocument(doc, dirty: legacyMigrated);

            if (preCache && SettingsService.Current.PreCacheOnOpen)
                _ = PreCacheAsync(doc);
            return true;
        }
        catch (Exception ex)
        {
            // Don't block startup with a dialog for a bad command-line file, but do
            // leave a trace in the Output panel.
            AppLog.Error($"Could not open '{path}': {ex.Message}");
            return false;
        }
    }

    // ── Pre-caching ───────────────────────────────────────────────────────────

    /// <summary>
    /// Decodes all scene images into BitmapCache in the background so the first
    /// canvas render per scene is instant.  Runs at DispatcherPriority.Background
    /// to stay out of the way of normal UI interaction.
    /// </summary>
    private async Task PreCacheAsync(TourDocument doc)
    {
        var cts = new CancellationTokenSource();
        _preCacheCts = cts;

        await Task.Delay(300); // let the window paint first
        if (cts.IsCancellationRequested) return;

        var store = doc.Store;
        if (store == null) return;

        var scenes = doc.Scenes.Values
            .Where(s => !string.IsNullOrEmpty(s.Image))
            .ToList();
        if (scenes.Count == 0) return;

        IsPreCaching = true;
        BeginProgress($"Pre-caching 0/{scenes.Count} scenes…");

        for (int i = 0; i < scenes.Count; i++)
        {
            if (cts.IsCancellationRequested) { EndProgress(); IsPreCaching = false; return; }
            var scene = scenes[i];
            var key   = store.CacheKeyFor(scene.Image!);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (cts.IsCancellationRequested) return;
                UpdateProgress(i, scenes.Count, $"Pre-caching {i + 1}/{scenes.Count} scenes…");
                BitmapCache.Get(key, () => store.GetImageStream(scene.Image!));
            }, DispatcherPriority.Background);
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (cts.IsCancellationRequested) return;
            SceneList.RefreshThumbnails();
            EndProgress();
            IsPreCaching = false;
        }, DispatcherPriority.Background);

        if (!cts.IsCancellationRequested)
            AppLog.Info($"Pre-cached {scenes.Count} scene image(s).");
    }

    // ── Scene / tab management ────────────────────────────────────────────────

    public void OpenScene(Scene scene)
    {
        var editor = GetOrCreateEditor(scene);
        DockFactory?.OpenDocument(editor);
    }

    public PanoramaEditorViewModel GetOrCreateEditor(Scene scene)
    {
        if (_editors.TryGetValue(scene, out var existing)) return existing;
        var editor = new PanoramaEditorViewModel(scene, this);
        _editors[scene] = editor;
        return editor;
    }

    /// <summary>Closes the editor tab for a scene that is leaving the document and discards its editor.</summary>
    internal void CloseEditor(Scene scene)
    {
        if (!_editors.Remove(scene, out var editor)) return;
        DockFactory?.CloseDocument(editor);
        editor.Detach();
    }

    private void DiscardEditors()
    {
        foreach (var editor in _editors.Values)
            editor.Detach();
        _editors.Clear();
    }

    /// <summary>Starts undo tracking for a scene that has just joined the document.</summary>
    internal void TrackScene(Scene scene) => _tracker.TrackScene(scene);

    /// <summary>
    /// Makes <paramref name="doc"/> the open document: tears down everything tied to
    /// the previous one (tabs, editors, caches, undo history) and rebuilds the UI state.
    /// </summary>
    private void ReplaceDocument(TourDocument doc, bool dirty)
    {
        CancelPreCache(); // stop any in-flight pre-cache before disposing the old store
        BitmapCache.Clear();
        DockFactory?.CloseAllDocuments(); // discard stale tabs before building the new layout
        DiscardEditors();

        var old = Document;
        Document = doc;

        // History never spans documents.
        _tracker.Attach(doc);
        UndoStack.Clear();
        _dirtyOutsideUndo = dirty;
        RefreshDirty();

        SceneList.LoadFromDocument(doc);

        if (!ReferenceEquals(old, doc))
            old.Store?.Dispose();
    }

    // ── Modified state ────────────────────────────────────────────────────────

    /// <summary>
    /// Flags the document as modified by a change the undo stack did not record.
    /// Edits that are recorded must not call this — the stack's save point tracks them.
    /// </summary>
    public void MarkDirty()
    {
        _dirtyOutsideUndo = true;
        RefreshDirty();
    }

    private void RefreshDirty() => IsDirty = _dirtyOutsideUndo || !UndoStack.IsAtSavePoint;

    // ── Undo / redo ───────────────────────────────────────────────────────────

    /// Menu captions that name the step, e.g. "Undo Move Marker".
    public string UndoMenuHeader => UndoStack.UndoDescription is { } d ? $"_Undo {d}" : "_Undo";
    public string RedoMenuHeader => UndoStack.RedoDescription is { } d ? $"_Redo {d}" : "_Redo";

    private bool CanUndo => UndoStack.CanUndo;
    private bool CanRedo => UndoStack.CanRedo;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => UndoStack.Undo();

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => UndoStack.Redo();

    private void OnUndoStackChanged()
    {
        RefreshDirty();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(UndoMenuHeader));
        OnPropertyChanged(nameof(RedoMenuHeader));
    }

    /// <summary>
    /// After an undo/redo, brings the scene (and marker) it touched into view, so a
    /// change is never applied somewhere the user cannot see.
    /// </summary>
    private void RevealChange(IUndoableAction action)
    {
        var scene = action.Scene;
        if (scene == null || !SceneList.Scenes.Contains(scene)) return;

        if (!ReferenceEquals(SceneList.SelectedScene, scene))
            SceneList.SelectedScene = scene;   // opens / activates its tab
        else
            OpenScene(scene);                  // already selected: make sure its tab is in front

        var editor = GetOrCreateEditor(scene);
        var marker = action.Marker;
        if (marker != null && scene.Markers.Contains(marker))
        {
            if (ReferenceEquals(editor.SelectedMarker, marker))
                Properties.SetMarker(marker, scene);
            else
                editor.SelectedMarker = marker;
        }
        else if (marker == null)
        {
            // A scene-level change: show the scene itself rather than whatever marker
            // happened to be selected in it.
            editor.SelectedMarker = null;
            Properties.SetScene(scene);
        }
    }

    private void OnUndoFailed(Exception ex)
    {
        // The stack has already dropped its history; make sure the user can still save.
        MarkDirty();
        _ = ShowError("Undo failed",
            $"The change could not be reverted and the undo history was cleared.{Environment.NewLine}{Environment.NewLine}{ex.Message}");
    }

    // ── Dirty-check ───────────────────────────────────────────────────────────

    public async Task<bool> ConfirmDiscardAsync()
    {
        if (!IsDirty) return true;
        if (ConfirmDialogDelegate != null)
            return await ConfirmDialogDelegate(
                "Unsaved changes",
                "The project has unsaved changes. Discard them?");
        return true; // no delegate (tests / headless) → allow
    }

    // ── Scene rename ──────────────────────────────────────────────────────────

    public string? TryRenameScene(Scene scene, string newId)
    {
        newId = newId.Trim();
        if (string.IsNullOrEmpty(newId))                           return "ID cannot be empty.";
        if (!newId.All(c => char.IsLetterOrDigit(c) || c == '_')) return "ID may only contain letters, digits, and underscores.";
        if (newId == scene.Id)                                     return null;
        if (Document.Scenes.ContainsKey(newId))                   return $"A scene with ID '{newId}' already exists.";

        var oldId = scene.Id;

        // Decide up front what else follows the rename, so undo reverts exactly these
        // references and nothing that merely happens to share the name later.
        var retargeted = Document.Scenes.Values
            .SelectMany(s => s.Markers.OfType<SceneMarker>())
            .Where(m => m.TargetScene == oldId)
            .ToList();
        var wasFirstScene = Document.Default.FirstScene == oldId;

        UndoStack.Execute(new DelegateAction("Rename Scene",
            redo: () => ApplySceneRename(scene, newId, retargeted, wasFirstScene),
            undo: () => ApplySceneRename(scene, oldId, retargeted, wasFirstScene),
            scene));
        return null;
    }

    /// <summary>
    /// Changes a scene's ID to <paramref name="toId"/> and carries everything keyed by
    /// it along: the scene dictionary, links from other scenes, the first-scene setting,
    /// the image entry in the store and the editor tab.  Symmetric, so undo is the same
    /// call with the previous ID.
    /// </summary>
    private void ApplySceneRename(Scene scene, string toId,
        IReadOnlyList<SceneMarker> retargeted, bool updateFirstScene)
    {
        scene.Id = toId;
        SceneList.SyncSceneDictionary(); // re-keys the dictionary and keeps scene order

        foreach (var marker in retargeted)
            marker.TargetScene = toId;

        if (updateFirstScene)
            Document.Default.FirstScene = toId;

        // Rename the image entry so it stays in sync with the scene ID.
        var store = Document.Store;
        if (store != null && !string.IsNullOrEmpty(scene.Image))
        {
            var oldKey = scene.Image;
            var newKey = ZipProjectStore.ImageKeyFor(toId, Path.GetExtension(oldKey));
            var bytes  = store.GetImageBytes(oldKey);
            if (bytes != null && !string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase))
            {
                store.PutImageBytes(newKey, bytes);
                store.DeleteImage(oldKey);
                BitmapCache.Invalidate(store.CacheKeyFor(oldKey));
                scene.Image = newKey;
            }
        }

        if (_editors.TryGetValue(scene, out var editor))
        {
            editor.SceneId = toId;
            editor.Title   = toId;
            editor.Id      = $"PanoEditor_{toId}";
            editor.RefreshTitle();
        }

        SceneList.RefreshSceneNodeLabel(scene);
        // Scene.Image changed above, which blanks the tree thumbnail; reload it.
        SceneList.RefreshThumbnailFor(scene);
    }

    // ── Legacy .yml migration ─────────────────────────────────────────────────

    /// <summary>
    /// Creates a new <see cref="ZipProjectStore"/> for <paramref name="doc"/>,
    /// imports all scene images from the filesystem into the archive, and attaches
    /// the store to <paramref name="doc"/>.
    ///
    /// Called when opening a legacy .yml file or when Save As is triggered on a
    /// document that somehow has no store.
    /// </summary>
    private static void MigrateDocumentToStore(TourDocument doc)
    {
        var store   = ZipProjectStore.CreateEmpty();
        var baseDir = doc.FilePath != null
            ? Path.GetDirectoryName(Path.GetFullPath(doc.FilePath))
            : null;

        foreach (var (id, scene) in doc.Scenes)
        {
            if (string.IsNullOrEmpty(scene.Image)) continue;

            var srcPath = Path.IsPathRooted(scene.Image)
                ? scene.Image
                : (baseDir != null ? Path.Combine(baseDir, scene.Image) : scene.Image);

            if (!File.Exists(srcPath)) continue;

            var ext = Path.GetExtension(srcPath).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = ".jpg";

            if (!string.IsNullOrEmpty(scene.ResolvedImagePath))
                BitmapCache.Invalidate(scene.ResolvedImagePath);

            string newKey;
            using (var fs = File.OpenRead(srcPath))
                newKey = store.PutImage(id, ext, fs);

            scene.Image         = newKey;
            scene.BaseDirectory = null;
        }

        doc.Store    = store;
        doc.FilePath = null;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    public Task ShowErrorAsync(string title, string message) => ShowError(title, message);

    public Task<string?> InputDialogAsync(string title, string prompt, string defaultValue = "")
        => InputDialogDelegate != null
            ? InputDialogDelegate(title, prompt, defaultValue)
            : Task.FromResult<string?>(null);

    public async Task<IEnumerable<string>> PickFilesAsync(string title, string[] filters)
        => FilePickerDelegate != null ? await FilePickerDelegate(title, filters) : [];

    private async Task<string?> OpenFilePicker(string title, string[] filters)
        => OpenFilePickerDelegate != null ? await OpenFilePickerDelegate(title, filters) : null;

    private async Task<string?> SaveFilePicker(string title, string[] filters)
        => SaveFilePickerDelegate != null ? await SaveFilePickerDelegate(title, filters) : null;

    private async Task ShowError(string title, string message)
    {
        AppLog.Error($"{title}: {message}");
        if (ShowErrorDelegate != null)
            await ShowErrorDelegate(title, message);
    }
}
