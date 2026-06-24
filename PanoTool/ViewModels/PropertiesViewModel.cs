using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Zenkei.Controls;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.ViewModels;

/// <summary>
/// Unified Properties tool: holds a single <see cref="Subject"/> that drives the
/// <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/> in PropertiesView.
///
/// Selection pipeline:
///   TourRootNode      → SetTourSubject(TourSubject)  → Subject = TourSubject
///   ScenesFolderNode  → SetScene(null)               → Subject = null
///   SceneItemNode     → SetScene(scene)              → Subject = scene
///   canvas POV drag   → SyncInitialView              → Subject = scene (no change)
///   MarkerItemNode /
///   canvas click      → SetMarker(marker, scene)     → Subject = marker subclass
///   canvas deselect   → SetMarker(null, scene)       → Subject = scene
/// </summary>
public partial class PropertiesViewModel : Tool
{
    private readonly MainWindowViewModel _main;
    private Scene?       _scene;
    private MarkerBase?  _marker;
    private TourSubject? _tourSubject;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteMarker))]
    [NotifyPropertyChangedFor(nameof(IsSceneSelected))]
    [NotifyCanExecuteChangedFor(nameof(ChangeSceneImageCommand))]
    private object? _subject;

    /// Human-readable image metadata for the selected scene:
    /// e.g. "JPEG, 24.3 MB, 20000×10000" or "(no image)".
    [ObservableProperty]
    private string _sceneImageInfo = "";

    public PropertiesViewModel(MainWindowViewModel main)
    {
        _main    = main;
        Id       = "Properties";
        Title    = "Properties";
        CanClose = false;
        CanPin   = true;
        CanFloat = true;
    }

    /// <summary>
    /// Live scene-ID collection for <see cref="Zenkei.Controls.ZenkeiPropertyGrid.SceneNames"/>.
    /// Returns null when no document is open.
    /// </summary>
    public IEnumerable<string>? DocumentSceneNames => _main.Document?.Scenes.Keys;

    // ── Public subject API ────────────────────────────────────────────────────

    /// <summary>Shows tour-level metadata (title, author, defaults) for the root node.</summary>
    public void SetTourSubject(TourSubject subject)
    {
        DropAll();
        _tourSubject = subject;
        subject.PropertyChanged += OnTourSubjectChanged;
        Subject = subject;
    }

    public void SetScene(Scene? scene)
    {
        DropAll();
        if (scene != null)
            scene.PropertyChanged += OnScenePropertyChanged;
        _scene  = scene;
        Subject = scene;
        RefreshImageInfo();
    }

    public void SetMarker(MarkerBase? marker, Scene? scene)
    {
        DropAll();
        _scene = scene;

        if (marker == null) { Subject = scene; RefreshImageInfo(); return; }

        _marker = marker;
        marker.PropertyChanged += OnMarkerChanged;
        Subject = marker;
        RefreshImageInfo();
    }

    public bool CanDeleteMarker  => _marker != null;
    public bool IsSceneSelected  => Subject is Scene;

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(IsSceneSelected))]
    private async Task ChangeSceneImage()
    {
        if (_scene != null)
            await _main.SceneList.ChangeSceneImageAsync(_scene);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void DeleteSelectedMarker()
    {
        if (_marker == null || _scene == null) return;
        _scene.Markers.Remove(_marker);
        SetScene(_scene);
        _main.MarkDirty();
    }

    /// <summary>
    /// Called on every frame of a canvas initial-view drag.
    /// Scene.Initial.set already notifies InitialPosition, so the PropertyGrid
    /// refreshes automatically — we only need to ensure the scene is showing.
    /// </summary>
    public void SyncInitialView(double yaw, double pitch)
    {
        if (Subject != _scene && _scene != null)
            SetScene(_scene);
    }

    /// <summary>
    /// Called during canvas marker drag.  Coords are already updated by the
    /// canvas; this fires PropertyChanged(Position) so the grid refreshes.
    /// </summary>
    public void UpdateMarkerCoords(double yaw, double pitch)
        => _marker?.NotifyCoordsChanged();

    // ── Image info ────────────────────────────────────────────────────────────

    private void RefreshImageInfo()
    {
        if (_scene == null || string.IsNullOrEmpty(_scene.Image))
        {
            SceneImageInfo = "(no image)";
            return;
        }

        var store = _main.Document.Store;
        if (store == null) { SceneImageInfo = Path.GetFileName(_scene.Image); return; }

        var ext    = Path.GetExtension(_scene.Image);
        var format = ImageInfo.GetFormatName(ext);

        // File size from the uncompressed ZIP entry (images are stored without compression).
        var sizeBytes = store.GetImageEntrySize(_scene.Image);
        var sizeText  = sizeBytes.HasValue ? ImageInfo.FormatSize(sizeBytes.Value) : "?";

        // Pixel dimensions from the raw image header — no full decode needed.
        string dimText;
        using (var imgStream = store.GetImageStream(_scene.Image))
        {
            var dims = imgStream != null ? ImageInfo.ReadDimensions(imgStream) : null;
            dimText = dims.HasValue ? $"{dims.Value.width}×{dims.Value.height}" : "? × ?";
        }

        SceneImageInfo = $"{format}, {sizeText}, {dimText}";
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    private void DropAll()
    {
        if (_marker != null)
        {
            _marker.PropertyChanged -= OnMarkerChanged;
            _marker = null;
        }

        if (_scene != null)
        {
            _scene.PropertyChanged -= OnScenePropertyChanged;
            // Do NOT null _scene here — callers re-assign immediately after DropAll.
        }

        if (_tourSubject != null)
        {
            _tourSubject.PropertyChanged -= OnTourSubjectChanged;
            _tourSubject = null;
        }
    }

    private void OnScenePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        _main.MarkDirty();
        if (e.PropertyName == nameof(Scene.Image))
            RefreshImageInfo();
    }

    private void OnMarkerChanged(object? sender, PropertyChangedEventArgs e)
        => _main.MarkDirty();

    private void OnTourSubjectChanged(object? sender, PropertyChangedEventArgs e)
        => _main.MarkDirty();
}
