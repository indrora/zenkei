using System.Collections.Generic;
using System.Windows.Input;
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

    public string WindowTitle => Document.CurrentPath != null
        ? $"{Path.GetFileName(Document.CurrentPath)}{(IsDirty ? "*" : "")} — Zenkei"
        : $"Untitled{(IsDirty ? "*" : "")} — Zenkei";

    // Maps sceneId → open editor (so we reuse tabs instead of duplicating)
    private readonly Dictionary<string, PanoramaEditorViewModel> _editors = new();

    // ── Dialog delegates (set by the View) ───────────────────────────────────

    public Func<string, string[], Task<IEnumerable<string>>>? FilePickerDelegate      { get; set; }
    public Func<string, string[], Task<string?>>? SaveFilePickerDelegate              { get; set; }
    public Func<string, string[], Task<string?>>? OpenFilePickerDelegate              { get; set; }
    public Func<string, string, Task>? ShowErrorDelegate                              { get; set; }
    /// title, prompt, defaultValue → user-entered string or null on cancel
    public Func<string, string, string, Task<string?>>? InputDialogDelegate           { get; set; }
    public Func<Task>? OpenSettingsDelegate                                           { get; set; }
    /// title, message → true if the user chose to discard
    public Func<string, string, Task<bool>>? ConfirmDialogDelegate                   { get; set; }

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
    }

    /// <summary>Forwards to SceneListViewModel.AddImageCommand for toolbar binding.</summary>
    public ICommand AddSceneCommand    => SceneList.AddImageCommand;
    public ICommand RemoveSceneCommand => SceneList.RemoveSceneCommand;

    public ICommand ZoomFitCommand => new RelayCommand(() => { });

    [RelayCommand]
    private async Task OpenSettings() =>
        await (OpenSettingsDelegate?.Invoke() ?? Task.CompletedTask);

    // ── Document operations ───────────────────────────────────────────────────

    [RelayCommand]
    private async Task NewDocument()
    {
        if (!await ConfirmDiscardAsync()) return;

        var old = Document;
        Document = new TourDocument { Store = ZipProjectStore.CreateEmpty() };
        IsDirty  = false;
        _editors.Clear();
        SceneList.LoadFromDocument(Document);
        old.Store?.Dispose();
    }

    [RelayCommand]
    private async Task OpenDocumentAsync()
    {
        if (!await ConfirmDiscardAsync()) return;

        var path = await OpenFilePicker(
            "Open Tour File",
            ["*.zkp", "*.yml", "*.yaml"]);
        if (path == null) return;

        try
        {
            TourDocument doc;
            if (path.EndsWith(".zkp", StringComparison.OrdinalIgnoreCase))
            {
                var store = ZipProjectStore.OpenFromFile(path);
                doc = TourYamlSerializer.LoadFromStore(store);
            }
            else
            {
                doc = TourYamlSerializer.Load(path);
            }

            var old = Document;
            _editors.Clear();
            Document = doc;
            IsDirty  = false;
            SceneList.LoadFromDocument(doc);
            old.Store?.Dispose();
            AppLog.Info($"Opened: {Path.GetFileName(path)}");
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
        // .zkp is always the preferred format; legacy .yml projects are migrated on save.
        var path = await SaveFilePicker("Save Tour File As…", ["*.zkp"]);
        if (path == null) return;
        if (!path.EndsWith(".zkp", StringComparison.OrdinalIgnoreCase)) path += ".zkp";

        // Legacy .yml project — migrate loose image files into a new in-memory store.
        if (Document.Store == null)
            MigrateToStore();

        await DoSaveAsync(path);
    }

    /// <summary>
    /// Creates a new <see cref="ZipProjectStore"/>, imports all scene images from the
    /// filesystem into it, and attaches it to <see cref="Document"/>.
    /// Called when the user does Save As on a legacy .yml project.
    /// </summary>
    private void MigrateToStore()
    {
        var store   = ZipProjectStore.CreateEmpty();
        var baseDir = Document.FilePath != null
            ? Path.GetDirectoryName(Path.GetFullPath(Document.FilePath))
            : null;

        foreach (var (id, scene) in Document.Scenes)
        {
            if (string.IsNullOrEmpty(scene.Image)) continue;

            var srcPath = Path.IsPathRooted(scene.Image)
                ? scene.Image
                : (baseDir != null ? Path.Combine(baseDir, scene.Image) : scene.Image);

            if (!File.Exists(srcPath)) continue;

            var ext = Path.GetExtension(srcPath).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = ".jpg";

            // Drop the old file-path cache entry so the canvas re-decodes from the store.
            if (!string.IsNullOrEmpty(scene.ResolvedImagePath))
                BitmapCache.Invalidate(scene.ResolvedImagePath);

            string newKey;
            using (var fs = File.OpenRead(srcPath))
                newKey = store.PutImage(id, ext, fs);

            scene.Image         = newKey;
            scene.BaseDirectory = null;
        }

        Document.Store    = store;
        Document.FilePath = null; // path now lives in Store.FilePath after SaveToFile
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        var outDir = await SaveFilePicker("Export to folder (choose any file in target folder)", []);
        if (outDir == null) return;
        outDir = Path.GetDirectoryName(outDir) ?? outDir;
        try
        {
            AppLog.Info($"Exporting to: {outDir}");
            PannellumExporter.Export(Document, outDir, log: msg => AppLog.Info(msg));
            AppLog.Info("Export complete.");
        }
        catch (Exception ex)
        {
            await ShowError("Export failed", ex.Message);
        }
    }

    private async Task DoSaveAsync(string path)
    {
        try
        {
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
            // IsDirty setter fires WindowTitle notification, but CurrentPath may have changed
            // (first save of a new document).  Notify explicitly to pick up the new filename.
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
            TourDocument doc;
            if (path.EndsWith(".zkp", StringComparison.OrdinalIgnoreCase))
            {
                var store = ZipProjectStore.OpenFromFile(path);
                doc = TourYamlSerializer.LoadFromStore(store);
            }
            else
            {
                doc = TourYamlSerializer.Load(path);
            }
            var old = Document;
            _editors.Clear();
            Document = doc;
            IsDirty  = false;
            SceneList.LoadFromDocument(doc);
            old.Store?.Dispose();
        }
        catch { /* silently ignore bad files on startup */ }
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

    /// <summary>
    /// Returns true immediately if the document is clean.
    /// If dirty, shows a confirmation dialog and returns true only if the user
    /// chose to discard changes.
    /// </summary>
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
        if (string.IsNullOrEmpty(newId))                          return "ID cannot be empty.";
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

        // Rename the image entry in the store so it stays in sync with the scene ID.
        if (Document.Store != null && !string.IsNullOrEmpty(scene.Image))
        {
            var ext     = Path.GetExtension(scene.Image);
            var newKey  = $"scenes/{newId}{ext}";
            var oldKey  = scene.Image;
            var imgData = Document.Store.GetImageStream(oldKey);
            if (imgData != null)
            {
                using (imgData)
                    Document.Store.PutImage(newId, ext, imgData);
                Document.Store.DeleteImage(oldKey);
                BitmapCache.Invalidate(Document.Store.CacheKeyFor(oldKey));
                scene.Image = newKey;
            }
        }

        // Keep the open editor tab in sync without requiring a re-open.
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

    // ── Image path safety (legacy .yml mode only) ─────────────────────────────

    /// <summary>
    /// Returns a project-relative path for <paramref name="absoluteImagePath"/>.
    /// Only used for legacy .yml projects; ZIP projects import images into the store.
    /// Throws <see cref="ArgumentException"/> when the path escapes the project directory.
    /// </summary>
    public string RelativizeImagePath(string absoluteImagePath)
    {
        if (Document.FilePath == null) return absoluteImagePath;

        var projectDir = Path.GetDirectoryName(Path.GetFullPath(Document.FilePath))!;
        var fullImage  = Path.GetFullPath(absoluteImagePath);
        var boundary   = projectDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                         + Path.DirectorySeparatorChar;

        if (!fullImage.StartsWith(boundary, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Image must be inside the project folder:\n{projectDir}");

        return Path.GetRelativePath(projectDir, fullImage);
    }

    public Task ShowErrorAsync(string title, string message) => ShowError(title, message);

    public Task<string?> InputDialogAsync(string title, string prompt, string defaultValue = "")
    {
        if (InputDialogDelegate != null)
            return InputDialogDelegate(title, prompt, defaultValue);
        return Task.FromResult<string?>(null);
    }

    // ── File dialog helpers ───────────────────────────────────────────────────

    public async Task<IEnumerable<string>> PickFilesAsync(string title, string[] filters)
    {
        if (FilePickerDelegate != null)
            return await FilePickerDelegate(title, filters);
        return [];
    }

    private async Task<string?> OpenFilePicker(string title, string[] filters)
    {
        if (OpenFilePickerDelegate != null)
            return await OpenFilePickerDelegate(title, filters);
        return null;
    }

    private async Task<string?> SaveFilePicker(string title, string[] filters)
    {
        if (SaveFilePickerDelegate != null)
            return await SaveFilePickerDelegate(title, filters);
        return null;
    }

    private async Task ShowError(string title, string message)
    {
        AppLog.Error($"{title}: {message}");
        if (ShowErrorDelegate != null)
            await ShowErrorDelegate(title, message);
    }
}
