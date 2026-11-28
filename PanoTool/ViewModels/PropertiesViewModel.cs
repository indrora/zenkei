using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Storage;

namespace Zenkei.ViewModels;

/// <summary>
/// Unified Properties tool: holds a single <see cref="Subject"/> that drives the
/// <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/> in PropertiesView.
///
/// Selection pipeline:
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
        Title    = T(S.Properties);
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

    // ── Tour defaults (used by the grid's cells for settings with a default) ──

    /// <summary>
    /// What an unset property of <paramref name="target"/> falls back to: for a scene,
    /// the tour default of the same name, and if the tour does not set one either, the
    /// viewer's built-in value (null when there is none to show).
    /// </summary>
    public object? InheritedValue(object target, string propertyName)
    {
        if (target is not Scene || string.IsNullOrEmpty(propertyName)) return null;
        // Scene overrides and tour defaults share their property names.
        var property = typeof(TourDefaults).GetProperty(propertyName);
        if (property is not { CanRead: true }) return null;
        return property.GetValue(_main.Document.Default) ?? ViewerBuiltIns.Get(propertyName);
    }

    /// <summary>
    /// What visitors can see around a yaw/pitch property, for its mini-map: a scene's
    /// opening view gets the limits and the field of view, a marker's position the
    /// limits of the scene it is in.  Null when there is nothing to show.
    /// </summary>
    public ViewFrame? ViewFrameFor(object target, string propertyName)
    {
        var defaults = _main.Document.Default;
        ViewFrame frame;
        if (target is Scene scene && propertyName == nameof(Scene.InitialPosition))
            frame = ViewFrame.For(scene, defaults, withFieldOfView: true);
        else if (target is MarkerBase && _scene != null)
            frame = ViewFrame.For(_scene, defaults, withFieldOfView: false);
        else
            return null;
        return frame.IsEmpty ? null : frame;
    }

    /// <summary>
    /// What is wrong with a scene's view setting as things stand — a limit above its
    /// partner, an opening view the limits do not allow — or null when it is fine.
    /// Only scenes have such combinations.
    /// </summary>
    public string? ProblemFor(object target, string propertyName)
    {
        if (target is not Scene scene || string.IsNullOrEmpty(propertyName)) return null;
        return ViewLimitCheck.ForScene(scene, _main.Document.Default).GetValueOrDefault(propertyName);
    }

    /// <summary>
    /// Rebuilds the grid for the current subject.  Called when a tour default changed,
    /// so placeholders and mini-maps that show inherited values catch up.
    /// </summary>
    public void RefreshInherited()
    {
        var subject = Subject;
        if (subject is not (Scene or MarkerBase)) return;
        Subject = null;
        Subject = subject;
    }

    // ── Scene previews (used by the grid's scene picker) ──────────────────────

    /// <summary>
    /// The editor's picture of the scene called <paramref name="sceneId"/> — the same cached
    /// bitmap the Explorer thumbnail uses — or null if there is no such scene or image.
    /// </summary>
    public Avalonia.Media.IImage? SceneThumbnail(string sceneId)
    {
        var doc = _main.Document;
        if (string.IsNullOrEmpty(sceneId) || !doc.Scenes.TryGetValue(sceneId, out var scene)) return null;
        var store = doc.Store;
        if (store == null || string.IsNullOrEmpty(scene.Image)) return null;
        return Zenkei.Controls.BitmapCache.Get(
            store.CacheKeyFor(scene.Image), () => store.GetImageStream(scene.Image));
    }

    // ── Custom marker icons (used by the grid's icon picker) ──────────────────

    /// <summary>Names of the custom icons imported into the open project.</summary>
    public IEnumerable<string> CustomIconNames => _main.Document.Icons.Keys.ToList();

    /// <summary>Lets the user pick an image, adds it to the project as an icon and gives it to <paramref name="marker"/>.</summary>
    public Task ImportMarkerIconAsync(MarkerBase marker) => _main.ImportMarkerIconAsync(marker);

    /// <summary>Lets the user pick an icon from the bundled icon sets, adds it to the project and gives it to <paramref name="marker"/>.</summary>
    public Task PickMarkerIconFromSetAsync(MarkerBase marker) =>
        marker == null ? Task.CompletedTask : _main.AddIconFromSetAsync(marker);

    // ── Attachments (used by the grid's attachment cell) ──────────────────────

    /// <summary>"brochure.pdf · 1.2 MB" for the marker's file, or null when nothing is attached.</summary>
    public string? DescribeAttachment(AttachmentMarker marker)
    {
        if (marker == null || string.IsNullOrEmpty(marker.File)) return null;
        var name  = string.IsNullOrWhiteSpace(marker.FileName) ? Path.GetFileName(marker.File) : marker.FileName;
        var bytes = _main.Document.Store?.GetImageBytes(marker.File);
        if (bytes == null) return T(S.MissingFromTheProject, name);
        return bytes.Length >= 1024 * 1024
            ? T(S.NameAndMegabytes, name, Fmt(bytes.Length / (1024.0 * 1024.0), "F1"))
            : T(S.NameAndKilobytes, name, Math.Max(1, bytes.Length / 1024));
    }

    /// <summary>
    /// Lets the user choose a file and attaches it to <paramref name="marker"/>, copying
    /// it into the project archive.  One undo step; a previous file stays in memory so
    /// undo can restore it, and is dropped from the project file on the next save.
    /// </summary>
    public async Task PickAttachmentAsync(AttachmentMarker marker)
    {
        if (marker == null) return;
        var store = _main.Document.Store;
        if (store == null) return;

        var path = (await _main.PickFilesAsync(T(S.ChooseAFileToAttach), ["*"])).FirstOrDefault();
        if (string.IsNullOrEmpty(path)) return;

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(path);
        }
        catch (Exception ex)
        {
            await _main.ShowErrorAsync(T(S.CouldNotAttachFile), T(S.NameColonDetail, Path.GetFileName(path), ex.Message));
            return;
        }

        var name = Path.GetFileName(path);
        var key  = ZipProjectStore.NewAttachmentKey(name);
        store.PutImageBytes(key, bytes);

        using (_main.UndoStack.BeginGroup(T(S.Undo_ChangeAttachment)))
        {
            // Name first: the grid refreshes its file cell when File changes, and
            // should then already see the new name.
            marker.FileName = name;
            marker.File     = key;
        }
    }

    // ── Public subject API ────────────────────────────────────────────────────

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
