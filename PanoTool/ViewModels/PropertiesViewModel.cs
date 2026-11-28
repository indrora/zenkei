using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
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
///
/// Edits made through the grid write straight to the model; the document's change
/// tracker records them for undo and maintains the modified flag.
/// </summary>
public partial class PropertiesViewModel : Tool
{
    private readonly MainWindowViewModel _main;
    private Scene?       _scene;
    private MarkerBase?  _marker;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteMarker))]
    [NotifyPropertyChangedFor(nameof(IsSceneSelected))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedMarkerCommand))]
    private object? _subject;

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

    // Moving to another object ends the current undo step: edits to different
    // subjects must never merge, however quickly they follow each other.
    partial void OnSubjectChanged(object? value) => _main.UndoStack.Seal();

    // ── Public subject API ────────────────────────────────────────────────────

    /// <summary>Shows tour-level metadata (title, author, defaults) for the root node.</summary>
    public void SetTourSubject(TourSubject subject)
    {
        _marker = null;
        _scene  = null;
        Subject = subject;
    }

    public void SetScene(Scene? scene)
    {
        _marker = null;
        _scene  = scene;
        Subject = scene;
    }

    public void SetMarker(MarkerBase? marker, Scene? scene)
    {
        _marker = marker;
        _scene  = scene;
        Subject = (object?)marker ?? scene;
    }

    /// <summary>The marker currently shown, or null when the subject is not a marker.</summary>
    public MarkerBase? SelectedMarker => _marker;

    public bool CanDeleteMarker  => _marker != null;
    public bool IsSceneSelected  => Subject is Scene;

    [RelayCommand(CanExecute = nameof(CanDeleteMarker))]
    private void DeleteSelectedMarker()
    {
        var marker = _marker;
        var scene  = _scene;
        if (marker == null || scene == null) return;

        scene.Markers.Remove(marker);
        // The scene's editor normally resets the subject when its selection is
        // removed; do it here as well in case no editor is tracking this marker.
        if (ReferenceEquals(_marker, marker))
            SetScene(scene);
    }

    /// <summary>
    /// Called on every frame of a canvas initial-view drag in <paramref name="scene"/>.
    /// Scene.Initial.set already notifies InitialPosition, so the PropertyGrid
    /// refreshes automatically — we only need to ensure that scene is showing.
    /// </summary>
    public void SyncInitialView(Scene scene)
    {
        if (scene != null && !ReferenceEquals(Subject, scene))
            SetScene(scene);
    }
}
