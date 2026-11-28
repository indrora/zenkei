using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Storage;

namespace Zenkei.ViewModels;

/// <summary>A zoom step the editor asks its canvas to perform.</summary>
public enum ZoomRequest
{
    /// One step closer, keeping the centre of the view fixed.
    In,
    /// One step further out, keeping the centre of the view fixed.
    Out,
    /// Half of native resolution.
    Half,
    /// One screen pixel per image pixel.
    Actual,
}

/// <summary>
/// ViewModel for one panorama editor tab in the center DocumentDock.
/// Owns the scene being edited and the currently selected marker.
///
/// Marker edits made here change the model directly; the document's change tracker
/// turns them into undo steps and keeps the modified flag, so nothing in this class
/// needs to record them.
/// </summary>
public partial class PanoramaEditorViewModel : Document
{
    private readonly MainWindowViewModel _main;

    /// <summary>
    /// The scene's internal dictionary key.  Settable so <see cref="MainWindowViewModel.TryRenameScene"/>
    /// can keep it in sync after a rename without recreating the editor VM.
    /// </summary>
    public string SceneId { get; set; }

    public Scene Scene { get; }

    /// <summary>
    /// The ZIP store for the current project, or null for legacy .yml projects.
    /// The canvas uses this to load images from the archive.
    /// </summary>
    public ZipProjectStore? Store => _main.Document.Store;

    // ── Pan/zoom state ────────────────────────────────────────────────────────
    // Null scale = "fit to window" mode; the canvas recalculates on every resize.
    // Set by the canvas on first user pan/zoom; observable so the HUD can bind.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomLabel))]
    [NotifyCanExecuteChangedFor(nameof(ResetZoomCommand))]
    private float? _panZoomScale;

    [ObservableProperty] private float _panZoomOffX;
    [ObservableProperty] private float _panZoomOffY;

    /// <summary>"Fit" when in fit-to-window mode; "×N.NN" while zoomed.</summary>
    public string ZoomLabel => PanZoomScale.HasValue ? T(S.ZoomFactor, Fmt(PanZoomScale.Value, "F2")) : T(S.ZoomFit);

    /// Fit to window.  Clearing the saved scale puts the canvas back in fit mode.
    [RelayCommand(CanExecute = nameof(IsZoomed))]
    private void ResetZoom() => PanZoomScale = null;

    private bool IsZoomed => PanZoomScale.HasValue;

    /// <summary>
    /// Raised by the zoom commands.  Zooming needs the canvas size and image size, so
    /// the view forwards these to its canvas; with no view attached nothing happens.
    /// </summary>
    public event Action<ZoomRequest>? ZoomRequested;

    [RelayCommand] private void ZoomIn()     => ZoomRequested?.Invoke(ZoomRequest.In);
    [RelayCommand] private void ZoomOut()    => ZoomRequested?.Invoke(ZoomRequest.Out);
    [RelayCommand] private void ZoomHalf()   => ZoomRequested?.Invoke(ZoomRequest.Half);
    [RelayCommand] private void ZoomActual() => ZoomRequested?.Invoke(ZoomRequest.Actual);

    /// <summary>
    /// Panorama direction at the middle of the visible canvas (radians), kept current
    /// by the canvas.  New markers added from the toolbar/menu land here, so they
    /// appear in view even when the user is zoomed into one corner of the image.
    /// </summary>
    public YawPitch ViewCenter { get; set; } = new(0.0, Math.PI / 2.0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteMarker))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedMarkerCommand))]
    private MarkerBase? _selectedMarker;

    partial void OnSelectedMarkerChanged(MarkerBase? value)
    {
        _main.Properties.SetMarker(value, Scene);
    }

    public bool CanDeleteMarker => SelectedMarker != null;

    [RelayCommand(CanExecute = nameof(CanDeleteMarker))]
    private void DeleteSelectedMarker()
    {
        var marker = SelectedMarker;
        if (marker == null) return;
        // OnMarkersChanged clears the selection once the marker has left the list.
        Scene.Markers.Remove(marker);
    }

    [RelayCommand]
    private void AddInfoMarker() => AddMarker(new InfoMarker(), ViewCenter);

    [RelayCommand]
    private void AddSceneMarker() => AddMarker(new SceneMarker(), ViewCenter);

    [RelayCommand]
    private void AddLinkMarker() => AddMarker(new LinkMarker(), ViewCenter);

    [RelayCommand]
    private void AddAttachmentMarker() => AddMarker(new AttachmentMarker(), ViewCenter);

    /// <summary>
    /// Adds a marker of the given serialised type ("info", "scene", "link", "attachment") at an exact
    /// panorama position — used by the canvas context menu.
    /// </summary>
    public void AddMarker(string type, double yaw, double pitch)
    {
        MarkerBase marker = type switch
        {
            "link"       => new LinkMarker(),
            "scene"      => new SceneMarker(),
            "attachment" => new AttachmentMarker(),
            _            => new InfoMarker()
        };
        AddMarker(marker, new YawPitch(yaw, pitch), avoidOverlap: false);
    }

    private void AddMarker(MarkerBase marker, YawPitch at, bool avoidOverlap = true)
    {
        // Position first, then add: the marker enters the document complete, so the
        // whole thing is a single "Add Marker" undo step.
        marker.Coords = avoidOverlap ? FreeSpotNear(at) : at;
        Scene.Markers.Add(marker);
        SelectedMarker = marker;
    }

    /// <summary>
    /// Returns <paramref name="at"/>, stepped diagonally until no existing marker sits
    /// on the same spot — repeated "add" clicks would otherwise stack markers invisibly.
    /// </summary>
    private YawPitch FreeSpotNear(YawPitch at)
    {
        const double step = 0.2; // radians ≈ 11.5°: about one marker width at fit zoom
        var spot = at;
        for (var attempt = 0; attempt < 32; attempt++)
        {
            var candidate = spot;
            var occupied = Scene.Markers.Any(m => m.Coords is { } c
                && Math.Abs(c.Yaw   - candidate.Yaw)   < step / 2
                && Math.Abs(c.Pitch - candidate.Pitch) < step / 2);
            if (!occupied) break;

            spot = new YawPitch(
                Math.Clamp(spot.Yaw   + step,       -Math.PI, Math.PI),
                Math.Clamp(spot.Pitch + step * 0.5,  0.0,     Math.PI));
        }
        return spot;
    }

    /// <summary>
    /// First few words of the scene title for the tab subtitle, blank when the title
    /// matches the ID (redundant) or is empty.
    /// </summary>
    public string TabSubTitle
    {
        get
        {
            var t = Scene.Title;
            if (string.IsNullOrEmpty(t) || t == SceneId) return "";
            var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var sub = string.Join(' ', words.Take(4));
            return sub.Length > 30 ? sub[..27] + "…" : sub;
        }
    }

    /// <summary>
    /// True while the background pre-cache is warming the bitmap cache.
    /// Forwarded from <see cref="MainWindowViewModel.IsPreCaching"/> so the canvas can bind.
    /// </summary>
    public bool IsPreCaching => _main.IsPreCaching;

    public PanoramaEditorViewModel(Scene scene, MainWindowViewModel main)
    {
        Scene = scene;
        SceneId = scene.Id;
        _main = main;
        Id = $"PanoEditor_{scene.Id}";
        Title = scene.Id;    // tab shows the internal name, not the human title
        CanClose = true;
        CanPin = false;
        CanFloat = false;

        _main.PropertyChanged           += OnMainPropertyChanged;
        Scene.PropertyChanged           += OnScenePropertyChanged;
        Scene.Markers.CollectionChanged += OnMarkersChanged;
    }

    /// <summary>
    /// Unsubscribes from the main view-model and the scene.  Called when the editor is
    /// discarded (scene removed, document replaced) so it does not outlive its tab.
    /// </summary>
    public void Detach()
    {
        _main.PropertyChanged           -= OnMainPropertyChanged;
        Scene.PropertyChanged           -= OnScenePropertyChanged;
        Scene.Markers.CollectionChanged -= OnMarkersChanged;
    }

    // Forward IsPreCaching notifications to any canvas that subscribes to this VM.
    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.IsPreCaching))
            OnPropertyChanged(nameof(IsPreCaching));
    }

    // The tab subtitle shows the scene title; follow edits from anywhere (grid, undo).
    private void OnScenePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Scene.Title))
            RefreshTitle();
        else if (Zenkei.Models.ViewFrame.DependsOn(e.PropertyName))
            NotifyViewFrameChanged();
        else if (PanoramaCoverage.DependsOn(e.PropertyName))
            NotifyCoverageChanged();
        else if (e.PropertyName == nameof(Scene.Image))
        {
            _imageSizeKnown = false; // a different picture, possibly of a different shape
            NotifyCoverageChanged();
        }
    }

    // ── Partial panoramas ─────────────────────────────────────────────────────

    /// <summary>
    /// How much of the sphere this scene's image covers (its own settings, else the
    /// tour's, else everything).  The canvas places markers by it.
    /// </summary>
    public PanoramaCoverage Coverage => PanoramaCoverage.For(Scene, _main.Document.Default);

    // Pixel size of the scene's image, read from its header once per image.
    private bool _imageSizeKnown;
    private (int Width, int Height)? _imageSize;

    private (int Width, int Height)? ImageSize
    {
        get
        {
            if (_imageSizeKnown) return _imageSize;
            _imageSizeKnown = true;
            _imageSize = null;
            try
            {
                var store = _main.Document.Store;
                if (store != null && !string.IsNullOrEmpty(Scene.Image))
                {
                    using var stream = store.GetImageStream(Scene.Image);
                    if (stream != null) _imageSize = Zenkei.Controls.ImageInfo.ReadDimensions(stream);
                }
            }
            catch
            {
                // Unreadable header: size unknown, so no banner rather than a wrong one.
            }
            return _imageSize;
        }
    }

    /// <summary>
    /// Text for the banner above the canvas when the image is not a full 360° × 180°
    /// panorama; null for an ordinary 2:1 image (or one whose size cannot be read).
    /// </summary>
    public string? CoverageBanner
    {
        get
        {
            if (ImageSize is not { } size || PanoramaCoverage.LooksFull(size.Width, size.Height)) return null;
            var cover = Coverage;
            // Width × height in pixels: a measurement, the same in every language.
            var shape = $"{size.Width} × {size.Height}";

            if (!PanoramaCoverage.IsSetFor(Scene, _main.Document.Default))
            {
                var guess = PanoramaCoverage.Suggest(size.Width, size.Height);
                return T(S.PartialPanoramaBanner,
                         shape, Fmt(guess.Haov, "0.#"), Fmt(guess.Vaov, "0.#"));
            }
            if (!cover.Fits(size.Width, size.Height))
            {
                return T(S.ThisImageIsButItsCoverageIs,
                         shape, Fmt(cover.Haov, "0.#"), Fmt(cover.Vaov, "0.#"));
            }
            // Three whole sentences rather than one with an optional clause glued in, so
            // each can be translated as a sentence.
            if (Math.Abs(cover.VOffset) < 0.05)
                return T(S.PartialPanoramaWideByTall, Fmt(cover.Haov, "0.#"), Fmt(cover.Vaov, "0.#"));
            return cover.VOffset > 0
                ? T(S.PartialPanoramaWideByTallCentredAbove,
                    Fmt(cover.Haov, "0.#"), Fmt(cover.Vaov, "0.#"), Fmt(Math.Abs(cover.VOffset), "0.#"))
                : T(S.PartialPanoramaWideByTallCentredBelow,
                    Fmt(cover.Haov, "0.#"), Fmt(cover.Vaov, "0.#"), Fmt(Math.Abs(cover.VOffset), "0.#"));
        }
    }

    /// <summary>
    /// True when <see cref="CoverageBanner"/> describes a problem (coverage missing, or
    /// not matching the image) rather than just stating what the image covers.
    /// </summary>
    public bool CoverageBannerIsWarning
    {
        get
        {
            if (ImageSize is not { } size || PanoramaCoverage.LooksFull(size.Width, size.Height)) return false;
            return !PanoramaCoverage.IsSetFor(Scene, _main.Document.Default)
                || !Coverage.Fits(size.Width, size.Height);
        }
    }

    /// <summary>Tells the canvas and the banner that the image or its coverage changed.</summary>
    public void NotifyCoverageChanged()
    {
        OnPropertyChanged(nameof(Coverage));
        OnPropertyChanged(nameof(CoverageBanner));
        OnPropertyChanged(nameof(CoverageBannerIsWarning));
    }

    /// <summary>
    /// What visitors can see of this scene — its view limits and opening field of view,
    /// with the tour's defaults filled in — for the canvas to draw over the panorama.
    /// </summary>
    public ViewFrame ViewFrame => ViewFrame.For(Scene, _main.Document.Default, withFieldOfView: true);

    /// <summary>Whether the canvas should draw <see cref="ViewFrame"/> at all (View ▸ Show Visible Area).</summary>
    public bool ShowViewFrame => _main.ShowViewFrame;

    /// <summary>Tells the canvas the frame changed (a scene setting, a tour default, or the toggle).</summary>
    public void NotifyViewFrameChanged() => OnPropertyChanged(nameof(ViewFrame));

    // A marker can leave the scene through several doors (canvas, tree, Properties,
    // undo of an add).  Whatever the route, never keep a deleted marker selected.
    private void OnMarkersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (SelectedMarker != null && !Scene.Markers.Contains(SelectedMarker))
            SelectedMarker = null;
    }

    /// <summary>
    /// Called when Scene.Title changes; refreshes the tab subtitle.
    /// Title (= SceneId) is unchanged — tab labels are the internal ID.
    /// </summary>
    public void RefreshTitle() => OnPropertyChanged(nameof(TabSubTitle));

    /// <summary>
    /// Ends the current undo step.  The canvas calls this at the start and end of a
    /// drag so each drag is its own step instead of merging with neighbouring edits.
    /// </summary>
    public void SealUndoStep() => _main.UndoStack.Seal();

    /// <summary>Relay from canvas InitialViewChanged — brings the scene into the Properties panel.</summary>
    public void OnInitialViewChanged(double yaw, double pitch)
    {
        // Scene.Initial is already updated by the canvas before this event fires.
        _main.Properties.SyncInitialView(Scene);
    }
}
