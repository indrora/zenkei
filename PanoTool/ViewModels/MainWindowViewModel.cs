using System.Collections.Generic;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Zenkei.Controls;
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isDirty;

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

    // Maps sceneId → open editor (so we reuse tabs instead of duplicating)
    private readonly Dictionary<string, PanoramaEditorViewModel> _editors = new();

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
        SceneList  = new SceneListViewModel(this);
        Properties = new PropertiesViewModel(this);

        // Start with a fresh in-memory ZIP project so images can be added immediately
        // without choosing a save location first.
        Document = new TourDocument { Store = ZipProjectStore.CreateEmpty() };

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

        CancelPreCache(); // stop any in-flight pre-cache before disposing the old store
        BitmapCache.Clear();
        DockFactory?.CloseAllDocuments(); // discard stale tabs before building the new layout
        var old   = Document;
        var store = ZipProjectStore.CreateEmpty();
        var doc   = new TourDocument { Store = store };

        if (opts != null)
        {
            doc.Information.Title  = opts.Title;
            doc.Information.Author = opts.Author;
            doc.Default.HFov       = opts.HFov;
        }

        _editors.Clear();
        Document = doc;
        IsDirty  = false;
        SceneList.LoadFromDocument(Document);
        old.Store?.Dispose();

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

            CancelPreCache(); // stop any in-flight pre-cache before disposing the old store
            BitmapCache.Clear();
            DockFactory?.CloseAllDocuments(); // discard stale tabs before building the new layout
            var old = Document;
            _editors.Clear();
            Document = doc;
            SceneList.LoadFromDocument(doc);
            IsDirty = legacyMigrated; // dirty so user knows to save as .zkp

            if (legacyMigrated)
                AppLog.Info($"Imported legacy .yml: {Path.GetFileName(path)} — save as .zkp to preserve.");
            else
                AppLog.Info($"Opened: {Path.GetFileName(path)}");

            old.Store?.Dispose();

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
        var applied = await ProjectSettingsDialogDelegate(Document, Document.Scenes.Keys);
        if (applied)
        {
            MarkDirty();
            OnPropertyChanged(nameof(WindowTitle));
        }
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

        // Capture document ref before leaving the UI thread.
        var doc = Document;
        int total = doc.Scenes.Count(kv => !string.IsNullOrEmpty(kv.Value.Image));

        BeginProgress($"Exporting 0/{total} scenes…");

        // Progress callback marshals back to the UI thread.
        var uiProgress = new Progress<(int current, int total2, string msg)>(p =>
        {
            UpdateProgress(p.current, p.total2, $"Exporting {p.current}/{p.total2} scenes…");
            AppLog.Info(p.msg);
        });

        try
        {
            AppLog.Info($"Exporting to: {outDir}");
            await Task.Run(() =>
                PannellumExporter.Export(doc, outDir,
                    log: msg => ((IProgress<(int,int,string)>)uiProgress).Report((0, 0, msg)),
                    onProgress: (cur, tot) =>
                        ((IProgress<(int,int,string)>)uiProgress).Report((cur, tot, $"Scene {cur}/{tot}"))));
            AppLog.Info("Export complete.");
        }
        catch (Exception ex)
        {
            await ShowError("Export failed", ex.Message);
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
            if (string.IsNullOrEmpty(Document.Default.FirstScene) && Document.Scenes.Count > 0)
                Document.Default.FirstScene = Document.Scenes.Keys.First();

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
            IsDirty = false;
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

    public void OpenDocumentFromPath(string path)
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

            CancelPreCache(); // stop any in-flight pre-cache before disposing the old store
            BitmapCache.Clear();
            DockFactory?.CloseAllDocuments(); // discard stale tabs before building the new layout
            var old = Document;
            _editors.Clear();
            Document = doc;
            SceneList.LoadFromDocument(doc);
            IsDirty = legacyMigrated;
            old.Store?.Dispose();

            if (SettingsService.Current.PreCacheOnOpen)
                _ = PreCacheAsync(doc);
        }
        catch { /* silently ignore bad files on startup */ }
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
        if (_editors.TryGetValue(scene.Id, out var existing)) return existing;
        var editor = new PanoramaEditorViewModel(scene, this);
        _editors[scene.Id] = editor;
        return editor;
    }

    public void MarkDirty() => IsDirty = true;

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
        Document.Scenes.Remove(oldId);
        scene.Id = newId;
        Document.Scenes[newId] = scene;

        // Update all scene-link markers that pointed to the old ID.
        foreach (var s in Document.Scenes.Values)
            foreach (var m in s.Markers.OfType<SceneMarker>())
                if (m.TargetScene == oldId)
                    m.TargetScene = newId;

        // Rename the image entry so it stays in sync with the scene ID.
        if (Document.Store != null && !string.IsNullOrEmpty(scene.Image))
        {
            var ext    = Path.GetExtension(scene.Image);
            var newKey = $"scenes/{newId}{ext}";
            var oldKey = scene.Image;
            var data   = Document.Store.GetImageStream(oldKey);
            if (data != null)
            {
                using (data) Document.Store.PutImage(newId, ext, data);
                Document.Store.DeleteImage(oldKey);
                BitmapCache.Invalidate(Document.Store.CacheKeyFor(oldKey));
                scene.Image = newKey;
            }
        }

        if (_editors.TryGetValue(oldId, out var editor))
        {
            _editors.Remove(oldId);
            editor.SceneId = newId;
            editor.Title   = newId;
            editor.Id      = $"PanoEditor_{newId}";
            _editors[newId] = editor;
        }

        SceneList.RefreshSceneNodeLabel(scene);
        MarkDirty();
        return null;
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
