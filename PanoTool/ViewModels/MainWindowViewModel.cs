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

/// <summary>A custom marker icon in the project, as listed by the Marker Icons dialog.</summary>
/// <param name="UsageCount">Number of markers currently using it.</param>
/// <summary>
/// An icon picked in the icon-set browser: which set, its name there, and how to colour it.
/// </summary>
/// <param name="IconColor">"#RRGGBB" the glyph is drawn in.</param>
/// <param name="BadgeColor">
/// "#RRGGBB" for a disc of the icon's own; null to put the glyph on the marker type's
/// coloured disc, like a built-in icon.
/// </param>
public record IconSetChoice(MarkerIconTheme Theme, string IconName, string IconColor = "#FFFFFF", string? BadgeColor = null);

public record CustomIconInfo(string Name, int UsageCount)
{
    public string UsageText => UsageCount switch
    {
        0 => "Not used",
        1 => "Used by 1 marker",
        _ => $"Used by {UsageCount} markers",
    };
}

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
    [ObservableProperty] private string _managedMemoryText = "";
    [ObservableProperty] private string _historyMemoryText = "";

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
    public Func<Task>?                                        AboutDialogDelegate     { get; set; }
    /// suggested request, scene count → confirmed request, or null if the user cancelled
    public Func<ExportRequest, int, Task<ExportRequest?>>?    ExportDialogDelegate    { get; set; }
    /// Opens the Marker Icons dialog.
    public Func<Task>?                                        MarkerIconsDialogDelegate { get; set; }
    /// Lets the user pick an icon from the bundled icon sets; null if they cancelled.
    public Func<Task<IconSetChoice?>>?                        IconSetPickerDelegate   { get; set; }
    /// Shows a folder in the system file manager.
    public Action<string>?                                    RevealFolderDelegate    { get; set; }
    /// Asks the window to close (it confirms unsaved changes itself).
    public Action?                                            CloseWindowDelegate     { get; set; }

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
        AttachMarkerAppearance(Document);

        DockFactory = new DockFactory(SceneList, Properties, new OutputViewModel());
        Layout = DockFactory.CreateLayout();
        DockFactory.InitLayout(Layout);

        SceneList.LoadFromDocument(Document);

        // Menu / toolbar commands depend on what is selected.
        SceneList.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SceneListViewModel.SelectedScene))
                NotifySceneCommands();
        };
        SceneList.Scenes.CollectionChanged += (_, _) =>
        {
            NotifySceneCommands();
            OnPropertyChanged(nameof(StatusText));
        };
        Properties.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertiesViewModel.Subject))
                DeleteMarkerCommand.NotifyCanExecuteChanged();
        };
        // Clicking an editor tab makes that scene the current one everywhere.
        DockFactory.ActiveDockableChanged += (_, e) =>
        {
            if (e.Dockable is PanoramaEditorViewModel editor)
                OnEditorActivated(editor);
        };

        SettingsService.RecentFilesChanged += RefreshRecentFiles;
        RefreshRecentFiles();

        _memTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _memTimer.Tick += (_, _) => UpdateMemoryUsage();
        _memTimer.Start();
        UpdateMemoryUsage();
    }

    /// <summary>
    /// Refreshes the memory read-outs.  The status bar shows the total and the two parts
    /// the user controls (decoded bitmaps, project data); the flyout adds the rest.
    /// </summary>
    internal void UpdateMemoryUsage()
    {
        const double Mb = 1024.0 * 1024.0;

        long rss;
        using (var process = System.Diagnostics.Process.GetCurrentProcess())
            rss = process.WorkingSet64;

        var (live, dead, cacheBytes) = BitmapCache.GetStats();
        var stats = Document.Store?.GetStats();

        // Status bar: total, then what it is mostly made of.
        MemoryUsageText = stats is { } s
            ? $"{rss / Mb:F0} MB  ·  bitmaps {cacheBytes / Mb:F0} MB  ·  project {s.TotalBytes / Mb:F0} MB"
            : $"{rss / Mb:F0} MB  ·  bitmaps {cacheBytes / Mb:F0} MB";

        ProcessMemoryText = $"Process working set: {rss / Mb:F0} MB";
        ManagedMemoryText = $".NET managed heap: {GC.GetTotalMemory(forceFullCollection: false) / Mb:F0} MB";

        CacheMemoryText = dead == 0
            ? $"Decoded bitmaps: {live} · {cacheBytes / Mb:F1} MB"
            : $"Decoded bitmaps: {live} live · {dead} evicted · {cacheBytes / Mb:F1} MB";

        if (stats is { } st)
        {
            StoreMemoryText =
                $"Project images: {st.ImageCount} · {st.ImageBytes / Mb:F1} MB" + Environment.NewLine +
                $"Other project data: {st.OtherCount} file{(st.OtherCount == 1 ? "" : "s")} · {st.OtherBytes / Mb:F1} MB";
        }
        else
        {
            StoreMemoryText = "Project archive: —";
        }

        // Undo steps keep removed or replaced images alive until the history is cleared.
        HistoryMemoryText = $"Undo history: {UndoStack.UndoCount} step{(UndoStack.UndoCount == 1 ? "" : "s")}"
                            + (UndoStack.RedoCount > 0 ? $" · {UndoStack.RedoCount} to redo" : "");
    }

    // ── Commands on the current scene's editor (menus, toolbar, shortcuts) ────
    // Scene-list commands (add / remove / move / rename …) are bound straight to
    // SceneList.*Command; the ones below need the editor of the selected scene.

    private bool HasCurrentScene   => SceneList.SelectedScene != null;
    private bool HasSeveralScenes  => SceneList.Scenes.Count > 1;
    private bool CanDeleteMarker   => Properties.CanDeleteMarker;

    /// <summary>
    /// Runs <paramref name="action"/> on the selected scene's editor, bringing its tab
    /// to the front first so the result is visible (the tab may have been closed).
    /// </summary>
    private void WithCurrentEditor(Action<PanoramaEditorViewModel> action)
    {
        var scene = SceneList.SelectedScene;
        if (scene == null) return;
        OpenScene(scene);
        action(GetOrCreateEditor(scene));
    }

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void AddInfoMarker() => WithCurrentEditor(e => e.AddInfoMarkerCommand.Execute(null));

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void AddSceneMarker() => WithCurrentEditor(e => e.AddSceneMarkerCommand.Execute(null));

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void AddLinkMarker() => WithCurrentEditor(e => e.AddLinkMarkerCommand.Execute(null));

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void AddAttachmentMarker() => WithCurrentEditor(e => e.AddAttachmentMarkerCommand.Execute(null));

    /// Deletes the marker shown in Properties (the selected one).
    [RelayCommand(CanExecute = nameof(CanDeleteMarker))]
    private void DeleteMarker() => Properties.DeleteSelectedMarkerCommand.Execute(null);

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void ZoomIn() => WithCurrentEditor(e => e.ZoomInCommand.Execute(null));

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void ZoomOut() => WithCurrentEditor(e => e.ZoomOutCommand.Execute(null));

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void ZoomActual() => WithCurrentEditor(e => e.ZoomActualCommand.Execute(null));

    [RelayCommand(CanExecute = nameof(HasCurrentScene))]
    private void ZoomFit() => WithCurrentEditor(e => e.PanZoomScale = null);

    /// <summary>
    /// Whether the canvases draw what visitors can see (view limits, opening field of
    /// view) over the panorama.  An editor preference, remembered between sessions; the
    /// yaw/pitch map in Properties shows the same thing regardless.
    /// </summary>
    [ObservableProperty]
    private bool _showViewFrame = SettingsService.Current.ShowViewFrameOnCanvas;

    partial void OnShowViewFrameChanged(bool value)
    {
        SettingsService.Current.ShowViewFrameOnCanvas = value;
        SettingsService.TrySave();
        foreach (var editor in _editors.Values)
            editor.NotifyViewFrameChanged(); // redraw with or without it
    }

    [RelayCommand]
    private void ToggleViewFrame() => ShowViewFrame = !ShowViewFrame;

    [RelayCommand(CanExecute = nameof(HasSeveralScenes))]
    private void NextScene() => StepScene(+1);

    [RelayCommand(CanExecute = nameof(HasSeveralScenes))]
    private void PreviousScene() => StepScene(-1);

    /// Selects the next/previous scene in tour order, wrapping at the ends.
    private void StepScene(int direction)
    {
        var scenes = SceneList.Scenes;
        if (scenes.Count == 0) return;
        var current = SceneList.SelectedScene != null ? scenes.IndexOf(SceneList.SelectedScene) : -1;
        var next = current < 0
            ? 0
            : ((current + direction) % scenes.Count + scenes.Count) % scenes.Count;
        SceneList.SelectedScene = scenes[next];
    }

    private void NotifySceneCommands()
    {
        AddInfoMarkerCommand.NotifyCanExecuteChanged();
        AddSceneMarkerCommand.NotifyCanExecuteChanged();
        AddLinkMarkerCommand.NotifyCanExecuteChanged();
        AddAttachmentMarkerCommand.NotifyCanExecuteChanged();
        ZoomInCommand.NotifyCanExecuteChanged();
        ZoomOutCommand.NotifyCanExecuteChanged();
        ZoomActualCommand.NotifyCanExecuteChanged();
        ZoomFitCommand.NotifyCanExecuteChanged();
        NextSceneCommand.NotifyCanExecuteChanged();
        PreviousSceneCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// An editor tab came to the front (the user clicked it): make its scene the
    /// selected one so the Explorer, Properties and scene commands all follow.
    /// </summary>
    private void OnEditorActivated(PanoramaEditorViewModel editor)
    {
        // Closing a tab makes Dock activate a neighbour.  When *we* are closing tabs
        // (scene removed, document replaced) the caller decides what is selected next.
        if (_closingEditors > 0) return;
        if (!SceneList.Scenes.Contains(editor.Scene)) return;
        if (ReferenceEquals(SceneList.SelectedScene, editor.Scene)) return;

        SceneList.SelectedScene = editor.Scene;
        // Selecting a scene shows the scene; if this tab had a marker selected, that
        // is what the user was looking at there.
        if (editor.SelectedMarker != null)
            Properties.SetMarker(editor.SelectedMarker, editor.Scene);
    }

    // ── Application-level commands ────────────────────────────────────────────

    [RelayCommand]
    private void Exit() => CloseWindowDelegate?.Invoke();

    [RelayCommand]
    private async Task About() =>
        await (AboutDialogDelegate?.Invoke() ?? Task.CompletedTask);

    // ── Status bar ────────────────────────────────────────────────────────────

    /// <summary>
    /// Idle status-bar text: where the project lives and how big it is.  (The window
    /// title already carries the file name and the modified marker.)
    /// </summary>
    public string StatusText
    {
        get
        {
            var scenes  = Document.Scenes.Count;
            var markers = Document.Scenes.Values.Sum(s => s.Markers.Count);
            var where   = Document.CurrentPath ?? "Not saved yet";
            return $"{where}  ·  {Count(scenes, "scene")}, {Count(markers, "marker")}";

            static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
        }
    }

    // ── Recent files ──────────────────────────────────────────────────────────

    /// <summary>Recently opened/saved project paths, most recent first (File ▸ Open Recent).</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> RecentFiles { get; } = [];

    public bool HasRecentFiles => RecentFiles.Count > 0;

    private void RefreshRecentFiles()
    {
        RecentFiles.Clear();
        foreach (var path in SettingsService.Current.RecentFiles ?? [])
            RecentFiles.Add(path);
        OnPropertyChanged(nameof(HasRecentFiles));
        ClearRecentFilesCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task OpenRecentAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        if (!File.Exists(path))
        {
            // Moved or deleted since it was listed: say so and stop offering it.
            SettingsService.RemoveRecentFile(path);
            await ShowError("File not found", $"{path}{Environment.NewLine}It has been removed from the recent files list.");
            return;
        }

        if (!await ConfirmDiscardAsync()) return;
        await OpenPathAsync(path);
    }

    [RelayCommand(CanExecute = nameof(HasRecentFiles))]
    private void ClearRecentFiles() => SettingsService.ClearRecentFiles();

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

        await OpenPathAsync(path);
    }

    /// <summary>
    /// Opens <paramref name="path"/> as the current document, reporting failure in a
    /// dialog.  The caller has already dealt with unsaved changes.
    /// </summary>
    private async Task OpenPathAsync(string path)
    {
        try
        {
            var doc = LoadDocument(path, out var legacyMigrated);

            // A migrated legacy project is dirty so the user knows to save it as .zkp.
            ReplaceDocument(doc, dirty: legacyMigrated);

            if (legacyMigrated)
                AppLog.Info($"Imported legacy .yml: {Path.GetFileName(path)} — save as .zkp to preserve.");
            else
                AppLog.Info($"Opened: {Path.GetFileName(path)}");
            SettingsService.AddRecentFile(path);

            if (SettingsService.Current.PreCacheOnOpen)
                _ = PreCacheAsync(doc);
        }
        catch (Exception ex)
        {
            await ShowError("Open failed", ex.Message);
        }
    }

    /// <summary>
    /// Reads a project from disk: a .zkp archive, or a legacy loose-file .yml that is
    /// migrated into an in-memory archive (<paramref name="legacyMigrated"/> = true).
    /// Throws if the file cannot be read.
    /// </summary>
    private static TourDocument LoadDocument(string path, out bool legacyMigrated)
    {
        legacyMigrated = false;
        if (path.EndsWith(".zkp", StringComparison.OrdinalIgnoreCase))
            return TourYamlSerializer.LoadFromStore(ZipProjectStore.OpenFromFile(path));

        var doc = TourYamlSerializer.Load(path);
        MigrateDocumentToStore(doc);
        legacyMigrated = true;
        return doc;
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
        var settings = SettingsService.Current;
        var suggested = new ExportRequest(
            SuggestedExportDirectory(),
            new ExportOptions
            {
                MaxImageWidth = settings.ExportMaxImageWidth,
                JpegQuality   = settings.ExportJpegQuality,
                AutoLoad      = settings.ExportAutoLoad,
                SceneList     = settings.ExportSceneList,
                Tiles         = settings.ExportTiles,
                ScenePreviews = settings.ExportScenePreviews,
            }.Normalized(),
            settings.ExportOpenFolderWhenDone);

        ExportRequest? request;
        if (ExportDialogDelegate != null)
        {
            request = await ExportDialogDelegate(suggested, Document.Scenes.Count);
        }
        else
        {
            // No dialog available (headless use): just ask for a folder.
            var folder = FolderPickerDelegate != null
                ? await FolderPickerDelegate("Choose export folder")
                : null;
            request = folder != null ? suggested with { OutputDirectory = folder, OpenFolderWhenDone = false } : null;
        }
        if (request == null || string.IsNullOrWhiteSpace(request.OutputDirectory)) return;

        // Remember the choices for next time (not the folder: it belongs to this project).
        settings.ExportMaxImageWidth      = request.Options.MaxImageWidth;
        settings.ExportJpegQuality        = request.Options.JpegQuality;
        settings.ExportAutoLoad           = request.Options.AutoLoad;
        settings.ExportSceneList          = request.Options.SceneList;
        settings.ExportTiles              = request.Options.Tiles;
        settings.ExportScenePreviews      = request.Options.ScenePreviews;
        settings.ExportOpenFolderWhenDone = request.OpenFolderWhenDone;
        SettingsService.TrySave();

        var error = await ExportToAsync(request.OutputDirectory, request.Options);
        if (error != null)
        {
            await ShowError("Export failed", error);
            return;
        }

        _lastExportDirectory = request.OutputDirectory;
        if (request.OpenFolderWhenDone)
            RevealFolderDelegate?.Invoke(request.OutputDirectory);
    }

    // Where this document was last exported in this session; offered again next time.
    private string? _lastExportDirectory;

    /// <summary>
    /// Folder to offer in the export dialog: the one used last for this document,
    /// else "&lt;project name&gt;-web" beside the project file, else nothing (an
    /// unsaved project has no obvious home, so the user has to choose).
    /// </summary>
    private string SuggestedExportDirectory()
    {
        if (!string.IsNullOrEmpty(_lastExportDirectory)) return _lastExportDirectory;

        var path = Document.CurrentPath;
        if (string.IsNullOrEmpty(path)) return "";
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        return string.IsNullOrEmpty(folder)
            ? ""
            : Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + "-web");
    }

    /// <summary>
    /// Exports the open document as a Pannellum tour into <paramref name="outDir"/>.
    /// Shows no dialogs, so it also serves the <c>--export</c> command-line switch:
    /// returns null on success, otherwise the error message.
    /// Must be called on the UI thread; the file work runs on a worker thread.
    /// </summary>
    /// <param name="options">Null uses <see cref="ExportOptions.Default"/>.</param>
    public async Task<string?> ExportToAsync(string outDir, ExportOptions? options = null)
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
                    markerIconPngs: iconPngs,
                    options: options));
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
                // Attachments that no marker points at any more (replaced, or their
                // marker was deleted) are kept in memory for undo but not written.
                var attached = Document.Scenes.Values
                    .SelectMany(s => s.Markers.OfType<AttachmentMarker>())
                    .Select(m => m.File)
                    .Where(f => !string.IsNullOrEmpty(f))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                // Same for custom icons whose import was undone.
                var icons = Document.Icons.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
                Document.Store.SaveToFile(path, key =>
                    key.StartsWith(ZipProjectStore.AttachmentPrefix, StringComparison.OrdinalIgnoreCase) ? attached.Contains(key)
                    : key.StartsWith(CustomIconPrefix, StringComparison.OrdinalIgnoreCase)               ? icons.Contains(key)
                    : true);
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
            if (Document.Store != null)
                SettingsService.AddRecentFile(path);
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
            var doc = LoadDocument(path, out var legacyMigrated);
            ReplaceDocument(doc, dirty: legacyMigrated);
            SettingsService.AddRecentFile(path);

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
    /// <summary>
    /// Scenes whose image has at least <paramref name="minMegapixels"/> megapixels
    /// (all scenes with an image when the threshold is 0 or less).  Dimensions come
    /// from the image header, so this does not decode anything.  An image whose size
    /// cannot be read is included: better to warm one too many than to stall on it later.
    /// </summary>
    internal static List<Scene> ScenesWorthPreCaching(TourDocument doc, double minMegapixels)
    {
        var withImage = doc.Scenes.Values.Where(s => !string.IsNullOrEmpty(s.Image)).ToList();
        var store = doc.Store;
        if (minMegapixels <= 0 || store == null) return withImage;

        return withImage.Where(scene =>
        {
            try
            {
                using var stream = store.GetImageStream(scene.Image);
                if (stream == null) return false; // no data: nothing to pre-cache
                var size = ImageInfo.ReadDimensions(stream);
                if (size == null) return true;
                return size.Value.width * (double)size.Value.height / 1_000_000.0 >= minMegapixels;
            }
            catch
            {
                return true;
            }
        }).ToList();
    }

    private async Task PreCacheAsync(TourDocument doc)
    {
        var cts = new CancellationTokenSource();
        _preCacheCts = cts;

        await Task.Delay(300); // let the window paint first
        if (cts.IsCancellationRequested) return;

        var store = doc.Store;
        if (store == null) return;

        var scenes = ScenesWorthPreCaching(doc, SettingsService.Current.PreCacheMinMegapixels);
        if (scenes.Count == 0)
        {
            // Nothing big enough to warm up; thumbnails still need loading.
            SceneList.RefreshThumbnails();
            return;
        }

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
        _closingEditors++;
        try { DockFactory?.CloseDocument(editor); }
        finally { _closingEditors--; }
        editor.Detach();
    }

    // > 0 while this class is closing editor tabs itself; see OnEditorActivated.
    private int _closingEditors;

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
        _closingEditors++;
        try { DockFactory?.CloseAllDocuments(); } // discard stale tabs before building the new layout
        finally { _closingEditors--; }
        DiscardEditors();

        var old = Document;
        Document = doc;

        // History never spans documents; nor does the export folder.
        _lastExportDirectory = null;
        _tracker.Attach(doc);
        AttachMarkerAppearance(doc);
        UndoStack.Clear();
        _dirtyOutsideUndo = dirty;
        RefreshDirty();

        SceneList.LoadFromDocument(doc);

        if (!ReferenceEquals(old, doc))
            old.Store?.Dispose();
    }

    // ── Marker appearance: icon theme and custom icons ────────────────────────
    // Badges are drawn in many places (canvas, tree, picker, toolbar).  They all go
    // through MarkerIconRenderer, which this section keeps in step with the document.

    private const string CustomIconPrefix = "icons/";

    // Decoded custom icons by archive key: a bitmap for an imported picture, an
    // IconDrawing for an icon taken from an icon set (stored as SVG).  A null entry
    // remembers a file that would not decode, so it is not retried on every repaint.
    private readonly Dictionary<string, Avalonia.Media.IImage?> _customIconCache =
        new(StringComparer.OrdinalIgnoreCase);

    // Icons taken from an icon set are stored as SVG; that extension is what tells the
    // renderer and the exporter to treat them as a glyph on the marker's disc.
    private const string GlyphIconExtension = ".svg";

    // Defaults object whose MarkerTheme the renderer currently follows.
    private TourDefaults? _themeSource;

    private void AttachMarkerAppearance(TourDocument doc)
    {
        if (_themeSource != null) _themeSource.PropertyChanged -= OnThemeSourceChanged;
        _themeSource = doc.Default;
        _themeSource.PropertyChanged += OnThemeSourceChanged;

        _customIconCache.Clear();
        MarkerIconRenderer.CustomIconProvider = GetCustomIcon;
        MarkerIconRenderer.Theme = doc.Default.MarkerTheme;
        // The theme setter only notifies on change; the custom icons changed regardless.
        MarkerIconRenderer.NotifyAppearanceChanged();
    }

    private void OnThemeSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, Document.Default)) return;

        if (e.PropertyName == nameof(TourDefaults.MarkerTheme))
        {
            MarkerIconRenderer.Theme = Document.Default.MarkerTheme;
        }
        else if (e.PropertyName != nameof(TourDefaults.FirstScene))
        {
            // A viewer default changed (Project Settings, or undo of it): whatever shows
            // inherited values — placeholders, mini-maps, the canvases — must catch up.
            Properties.RefreshInherited();
            foreach (var editor in _editors.Values)
            {
                editor.NotifyViewFrameChanged();
                editor.NotifyCoverageChanged();
            }
        }
    }

    /// <summary>The image of the project's custom icon called <paramref name="name"/>, or null.</summary>
    private Avalonia.Media.IImage? GetCustomIcon(string name)
    {
        if (!Document.Icons.TryGetValue(name, out var key) || string.IsNullOrEmpty(key)) return null;
        if (_customIconCache.TryGetValue(key, out var cached)) return cached;

        Avalonia.Media.IImage? image = null;
        try
        {
            if (Document.Store?.GetImageBytes(key) is { } bytes)
            {
                if (key.EndsWith(GlyphIconExtension, StringComparison.OrdinalIgnoreCase))
                {
                    image = IconDrawing.FromDocument(System.Text.Encoding.UTF8.GetString(bytes), Avalonia.Media.Colors.White);
                }
                else
                {
                    using var stream = new MemoryStream(bytes);
                    image = new Avalonia.Media.Imaging.Bitmap(stream);
                }
            }
        }
        catch
        {
            image = null; // unreadable: the marker falls back to a built-in icon
        }
        _customIconCache[key] = image;
        return image;
    }

    /// <summary>
    /// Lets the user pick an image, stores it in the project as a custom marker icon
    /// and assigns it to <paramref name="marker"/>.  One undo step.
    /// </summary>
    internal Task ImportMarkerIconAsync(MarkerBase marker) =>
        marker == null ? Task.CompletedTask : ImportIconAsync(marker);

    /// <summary>
    /// Lets the user pick an image and adds it to the project's custom icons without
    /// assigning it to anything.  Returns the new icon's name, or null if nothing was imported.
    /// </summary>
    public Task<string?> ImportCustomIconAsync() => ImportIconAsync(marker: null);

    private async Task<string?> ImportIconAsync(MarkerBase? marker)
    {
        var store = Document.Store;
        if (store == null) return null;

        var path = (await PickFilesAsync("Choose an icon image",
            ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif", "*.bmp"])).FirstOrDefault();
        if (string.IsNullOrEmpty(path)) return null;

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(path);
            // Decode once up front: better an error now than a blank badge later.
            using var stream = new MemoryStream(bytes);
            using var probe  = new Avalonia.Media.Imaging.Bitmap(stream);
        }
        catch (Exception ex)
        {
            await ShowError("Could not import icon",
                $"{Path.GetFileName(path)} is not an image this program can read.{Environment.NewLine}{ex.Message}");
            return null;
        }

        var name = UniqueIconName(Path.GetFileNameWithoutExtension(path), Document.Icons.Keys);
        return AddCustomIcon(name, Path.GetExtension(path).ToLowerInvariant(), bytes, marker, "Import Marker Icon");
    }

    /// <summary>
    /// Puts an icon file into the project under <paramref name="name"/> and, when a
    /// marker is given, assigns it to that marker.  One undo step.
    /// </summary>
    private string? AddCustomIcon(string name, string extension, byte[] bytes, MarkerBase? marker, string description)
    {
        var store = Document.Store;
        if (store == null || string.IsNullOrEmpty(name) || bytes == null || bytes.Length == 0) return null;

        var doc = Document;
        var key = $"{CustomIconPrefix}{name}{extension}";

        using (UndoStack.BeginGroup(description))
        {
            UndoStack.Execute(new DelegateAction(description,
                redo: () =>
                {
                    store.PutImageBytes(key, bytes);
                    doc.Icons[name] = key;
                    _customIconCache.Remove(key);
                    MarkerIconRenderer.NotifyAppearanceChanged();
                },
                undo: () =>
                {
                    // The bytes stay in memory so redo can use them; save leaves them out.
                    doc.Icons.Remove(name);
                    MarkerIconRenderer.NotifyAppearanceChanged();
                }));
            if (marker != null) marker.Marker = name;
        }
        return name;
    }

    // ── Icons from the bundled icon sets ──────────────────────────────────────

    /// <summary>
    /// Lets the user pick any icon from the bundled icon sets and adds it to the
    /// project as a custom icon, assigning it to <paramref name="marker"/> when one is
    /// given.  Returns the new icon's name, or null if nothing was added.
    /// </summary>
    public async Task<string?> AddIconFromSetAsync(MarkerBase? marker = null)
    {
        if (IconSetPickerDelegate == null) return null;
        var choice = await IconSetPickerDelegate();
        return choice == null
            ? null
            : AddIconFromSet(choice.Theme, choice.IconName, marker, choice.IconColor, choice.BadgeColor);
    }

    /// <summary>
    /// Adds the icon called <paramref name="iconName"/> in <paramref name="theme"/>'s set
    /// to the project as a custom icon named after it ("tabler-anchor").  It is stored as
    /// a small SVG file, so the project does not depend on the set staying the same.
    ///
    /// By default it is drawn like a built-in icon: white, on the marker type's coloured
    /// disc.  <paramref name="iconColor"/> changes the glyph's colour, and
    /// <paramref name="badgeColor"/> gives it a disc of its own in that colour instead
    /// of the marker type's.  Colours that cannot be read fall back to those defaults.
    /// One undo step.  Returns the icon's name, or null if the set has no such icon.
    /// </summary>
    public string? AddIconFromSet(MarkerIconTheme theme, string iconName, MarkerBase? marker = null,
        string? iconColor = null, string? badgeColor = null)
    {
        IconSet set;
        try { set = IconSets.For(theme); }
        catch (Exception ex)
        {
            AppLog.Error($"Could not load the {theme} icon set: {ex.Message}");
            return null;
        }

        if (set.Resolve(iconName) is not { } resolved) return null;
        var svg = set.ProjectSvg(resolved,
            TourViewerOptions.NormalizeColor(iconColor) ?? "#FFFFFF",
            TourViewerOptions.NormalizeColor(badgeColor));
        if (svg == null) return null;

        var name = UniqueIconName($"{set.Id}-{resolved}", Document.Icons.Keys);
        return AddCustomIcon(name, GlyphIconExtension, System.Text.Encoding.UTF8.GetBytes(svg), marker, "Add Marker Icon");
    }

    // ── Managing custom icons (Project ▸ Marker Icons) ────────────────────────

    [RelayCommand]
    private async Task ManageMarkerIcons() =>
        await (MarkerIconsDialogDelegate?.Invoke() ?? Task.CompletedTask);

    /// <summary>The project's custom icons, by name, with how many markers use each.</summary>
    public IReadOnlyList<CustomIconInfo> CustomIcons =>
        Document.Icons.Keys
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new CustomIconInfo(name, MarkersUsingIcon(name).Count))
            .ToList();

    private List<MarkerBase> MarkersUsingIcon(string name) =>
        Document.Scenes.Values
            .SelectMany(s => s.Markers)
            .Where(m => string.Equals(m.Marker, name, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>
    /// Renames a custom icon and every marker that uses it; one undo step.  Returns
    /// null on success (with the tidied <paramref name="newName"/>), else why not.
    /// </summary>
    public string? TryRenameCustomIcon(string oldName, string? requestedName, out string newName)
    {
        newName = NormalizeIconName(requestedName);
        var doc = Document;
        if (string.IsNullOrEmpty(oldName) || !doc.Icons.TryGetValue(oldName, out var key))
            return $"There is no custom icon called '{oldName}'.";
        if (newName.Length == 0)
            return "The name needs at least one letter or digit.";
        if (string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase))
            return null; // nothing to do
        if (doc.Icons.ContainsKey(newName))
            return $"A custom icon called '{newName}' already exists.";
        if (MarkerIconLibrary.TryGet(newName, out _))
            return $"'{newName}' is the name of a built-in icon.";

        var users    = MarkersUsingIcon(oldName);
        var renamed  = newName;
        void Apply(string from, string to)
        {
            doc.Icons.Remove(from);
            doc.Icons[to] = key; // same file in the archive, new name
            foreach (var marker in users) marker.Marker = to;
            MarkerIconRenderer.NotifyAppearanceChanged();
        }

        UndoStack.Execute(new DelegateAction("Rename Marker Icon",
            redo: () => Apply(oldName, renamed),
            undo: () => Apply(renamed, oldName)));
        return null;
    }

    /// <summary>
    /// Removes a custom icon from the project; markers that used it go back to their
    /// type's default icon.  One undo step (the image stays in memory until then; a
    /// save leaves it out of the file).
    /// </summary>
    public void RemoveCustomIcon(string name)
    {
        var doc = Document;
        if (string.IsNullOrEmpty(name) || !doc.Icons.TryGetValue(name, out var key)) return;

        // Remember each marker's exact value so undo restores it as written.
        var users = MarkersUsingIcon(name).Select(m => (Marker: m, Value: m.Marker)).ToList();

        UndoStack.Execute(new DelegateAction("Remove Marker Icon",
            redo: () =>
            {
                doc.Icons.Remove(name);
                foreach (var (marker, _) in users) marker.Marker = null;
                MarkerIconRenderer.NotifyAppearanceChanged();
            },
            undo: () =>
            {
                doc.Icons[name] = key;
                foreach (var (marker, value) in users) marker.Marker = value;
                MarkerIconRenderer.NotifyAppearanceChanged();
            }));
    }

    /// <summary>
    /// A lower-case, hyphenated icon name based on <paramref name="baseName"/> that is
    /// neither a built-in icon nor already used by a custom one.
    /// </summary>
    internal static string UniqueIconName(string? baseName, IEnumerable<string> existing)
    {
        var name = NormalizeIconName(baseName);
        if (name.Length == 0) name = "icon";

        var taken = new HashSet<string>(existing ?? [], StringComparer.OrdinalIgnoreCase);
        bool Free(string candidate) => !taken.Contains(candidate) && !MarkerIconLibrary.TryGet(candidate, out _);

        if (Free(name)) return name;
        for (var i = 2; ; i++)
            if (Free($"{name}-{i}")) return $"{name}-{i}";
    }

    /// <summary>
    /// Reduces free text to an icon name: lower-case letters and digits, words joined
    /// by single hyphens ("My Door!" → "my-door").  Empty if nothing usable is left.
    /// </summary>
    internal static string NormalizeIconName(string? text)
    {
        var chars = (text ?? "").Trim().ToLowerInvariant()
            .Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        return string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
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

    private void RefreshDirty()
    {
        IsDirty = _dirtyOutsideUndo || !UndoStack.IsAtSavePoint;
        // Every edit, load and save comes through here: also refresh the counts/path.
        OnPropertyChanged(nameof(StatusText));
    }

    // ── Undo / redo ───────────────────────────────────────────────────────────

    /// Menu captions that name the step, e.g. "Undo Move Marker".
    public string UndoMenuHeader => UndoStack.UndoDescription is { } d ? $"_Undo {d}" : "_Undo";
    public string RedoMenuHeader => UndoStack.RedoDescription is { } d ? $"_Redo {d}" : "_Redo";

    /// Toolbar tooltips, with the step and the shortcut.
    public string UndoToolTip => UndoStack.UndoDescription is { } d ? $"Undo {d} (Ctrl+Z)" : "Undo (Ctrl+Z)";
    public string RedoToolTip => UndoStack.RedoDescription is { } d ? $"Redo {d} (Ctrl+Y)" : "Redo (Ctrl+Y)";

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
        OnPropertyChanged(nameof(UndoToolTip));
        OnPropertyChanged(nameof(RedoToolTip));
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

        // Files referenced by attachment markers move into the archive as well, so the
        // project no longer depends on anything beside the old .yml.
        foreach (var marker in doc.Scenes.Values.SelectMany(s => s.Markers).OfType<AttachmentMarker>())
        {
            if (string.IsNullOrEmpty(marker.File)) continue;
            var source = Path.IsPathRooted(marker.File)
                ? marker.File
                : (baseDir != null ? Path.Combine(baseDir, marker.File) : marker.File);
            if (!File.Exists(source)) continue; // left as is; export reports it as missing

            var name = Path.GetFileName(source);
            var key  = ZipProjectStore.NewAttachmentKey(name);
            store.PutImageBytes(key, File.ReadAllBytes(source));
            marker.File = key;
            if (string.IsNullOrWhiteSpace(marker.FileName)) marker.FileName = name;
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

    /// <summary>
    /// Tells the user about something that worked but needs their attention.  Same
    /// message box as an error, logged as a warning rather than an error.
    /// </summary>
    public async Task ShowWarningAsync(string title, string message)
    {
        AppLog.Warn($"{title}: {message}");
        if (ShowErrorDelegate != null)
            await ShowErrorDelegate(title, message);
    }
}
