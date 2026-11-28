using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;

namespace Zenkei.Controls;

/// <summary>
/// Renders a 2:1 equirectangular panorama image and allows placing / moving
/// markers interactively.
///
/// Pan/zoom state is persisted in <see cref="PanoramaEditorViewModel.PanZoomScale"/>,
/// <see cref="PanoramaEditorViewModel.PanZoomOffX"/>, and
/// <see cref="PanoramaEditorViewModel.PanZoomOffY"/> so that it survives
/// Dock.Avalonia recreating the view on every tab switch.  A null PanZoomScale
/// means "fit to window" mode; the canvas recalculates on every resize in that
/// mode and does not persist the computed scale back to the ViewModel.
///
/// Coordinate system:
///   Internal: (yaw_rad, pitch_rad) where yaw ∈ [-π, π], pitch ∈ [0, π] top-to-bottom.
///   Pixel:    (px, py) in image space.
///   Canvas:   pixel position after applying the pan/zoom transform.
/// </summary>
public class PanoramaCanvas : Control
{
    // ── Avalonia properties ──────────────────────────────────────────────────

    public static readonly StyledProperty<Scene?> SceneProperty =
        AvaloniaProperty.Register<PanoramaCanvas, Scene?>(nameof(Scene));

    public static readonly StyledProperty<MarkerBase?> SelectedMarkerProperty =
        AvaloniaProperty.Register<PanoramaCanvas, MarkerBase?>(nameof(SelectedMarker));

    public Scene? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public MarkerBase? SelectedMarker
    {
        get => GetValue(SelectedMarkerProperty);
        set => SetValue(SelectedMarkerProperty, value);
    }

    // ── Events ───────────────────────────────────────────────────────────────

    public event Action<MarkerBase?>? MarkerSelected;
    public event Action<double, double>? AddMarkerRequested; // (yaw, pitch)

    /// <summary>Fired on every frame while the initial viewpoint is being dragged.</summary>
    public event Action<double, double>? InitialViewChanged; // (yaw, pitch)

    // ── Private state ─────────────────────────────────────────────────────────

    private Bitmap? _bitmap;
    private int _imgW, _imgH;
    private string? _loadedImagePath;

    // pan+zoom — image pixel (x,y) → canvas (x*_scale + _offX, y*_scale + _offY)
    private float _scale = 1f;
    private float _offX, _offY;

    private bool _isPanning;
    private Point _panStart;
    private float _panOffXStart, _panOffYStart;
    private bool _spaceHeld;

    private MarkerBase? _dragging;
    private bool _dragMoved;
    private Point _dragStart;

    // dragging the initial-viewpoint special marker
    private bool _draggingInitial;

    // Model objects this canvas currently listens to.  Subscriptions exist only while
    // the control is in the visual tree: Dock can rebuild the view on every tab switch,
    // and a discarded canvas must not stay reachable (with its bitmap) through events
    // on the long-lived scene / view-model.
    private bool _attached;
    private Scene? _hookedScene;
    private readonly List<MarkerBase> _hookedMarkers = [];
    private PanoramaEditorViewModel? _hookedVm;

    private const float MarkerRadius = 14f;
    private const float HitRadius = 18f;
    // circle radius of the initial-viewpoint glyph + tick extensions
    private const float InitialCircleR = 12f;
    private const float InitialTickExt = 7f;
    private const float InitialHitRadius = InitialCircleR + InitialTickExt;

    public PanoramaCanvas()
    {
        ClipToBounds = true;
    }

    // ── Property change reactions ─────────────────────────────────────────────

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SceneProperty)
        {
            // Follow the new scene — so image, marker and initial-view changes redraw us.
            if (_attached) HookScene(change.NewValue as Scene);
            LoadSceneImage();
            InvalidateVisual();
        }
        else if (change.Property == SelectedMarkerProperty)
        {
            InvalidateVisual(); // selection ring moved
        }
        else if (change.Property == DataContextProperty)
        {
            // Follow the new VM — so external PanZoomScale=null triggers re-fit.
            if (_attached) HookVm(change.NewValue as PanoramaEditorViewModel);
            if (_bitmap != null)
            {
                // DataContext (re-)bound on every tab switch — restore saved transform.
                RestoreFromDoc();
            }
            else if (Scene != null)
            {
                // DataContext arrived after Scene (can happen in ZIP projects where the
                // store is only accessible through the VM).  Retry the image load now.
                _loadedImagePath = null;
                LoadSceneImage();
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Focusable = true;
        _attached = true;
        HookScene(Scene);
        HookVm(DataContext as PanoramaEditorViewModel);
        MarkerIconRenderer.AppearanceChanged += InvalidateVisual; // icon theme / custom icons
        LoadSceneImage();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        HookScene(null);
        HookVm(null);
        MarkerIconRenderer.AppearanceChanged -= InvalidateVisual;
    }

    // ── Model subscriptions ───────────────────────────────────────────────────

    /// <summary>Moves this canvas's scene subscriptions to <paramref name="scene"/> (null = none).</summary>
    private void HookScene(Scene? scene)
    {
        if (ReferenceEquals(_hookedScene, scene)) return;

        if (_hookedScene != null)
        {
            _hookedScene.PropertyChanged           -= OnScenePropertyChanged;
            _hookedScene.Markers.CollectionChanged -= OnMarkersCollectionChanged;
        }
        UnhookMarkers();

        _hookedScene = scene;
        if (scene == null) return;

        scene.PropertyChanged           += OnScenePropertyChanged;
        scene.Markers.CollectionChanged += OnMarkersCollectionChanged;
        HookMarkers(scene);
    }

    // Every marker is watched, not just the selected one: undo/redo and the tree can
    // change a marker that is not selected, and it still has to be redrawn.
    private void HookMarkers(Scene scene)
    {
        foreach (var marker in scene.Markers)
        {
            marker.PropertyChanged += OnMarkerPropertyChanged;
            _hookedMarkers.Add(marker);
        }
    }

    private void UnhookMarkers()
    {
        foreach (var marker in _hookedMarkers)
            marker.PropertyChanged -= OnMarkerPropertyChanged;
        _hookedMarkers.Clear();
    }

    private void HookVm(PanoramaEditorViewModel? vm)
    {
        if (ReferenceEquals(_hookedVm, vm)) return;
        if (_hookedVm != null) _hookedVm.PropertyChanged -= OnVmPropertyChanged;
        _hookedVm = vm;
        if (vm != null)
        {
            vm.PropertyChanged += OnVmPropertyChanged;
            ReportViewCenter();
        }
    }

    private void OnMarkersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Marker lists are small; re-subscribing wholesale is simpler than diffing.
        UnhookMarkers();
        if (_hookedScene != null) HookMarkers(_hookedScene);

        // A drag must not keep steering a marker that has just been deleted.
        if (_dragging != null && _hookedScene?.Markers.Contains(_dragging) != true)
            _dragging = null;
        InvalidateVisual();
    }

    private void OnMarkerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Position and icon both change what is drawn.
        if (e.PropertyName is nameof(MarkerBase.Coords) or nameof(MarkerBase.Marker))
            InvalidateVisual();
    }

    private void LoadSceneImage()
    {
        var scene = Scene;
        var vm    = DataContext as PanoramaEditorViewModel;
        var store = vm?.Store;

        // For ZIP projects, use a stable "zkp:…" cache key so the bitmap survives
        // tab switches.  For legacy .yml, fall back to the resolved filesystem path.
        string? cacheKey;
        if (store != null && !string.IsNullOrEmpty(scene?.Image))
            cacheKey = store.CacheKeyFor(scene.Image);
        else
            cacheKey = scene?.ResolvedImagePath;

        if (cacheKey == _loadedImagePath) return;
        _loadedImagePath = cacheKey;
        // BitmapCache owns bitmap lifetime; GC + finalizer reclaim native memory.
        _bitmap = null;
        _imgW = _imgH = 0;

        if (!string.IsNullOrEmpty(cacheKey) && scene != null)
        {
            _bitmap = store != null
                ? BitmapCache.Get(cacheKey, () => store.GetImageStream(scene.Image))
                : BitmapCache.Get(cacheKey);

            if (_bitmap != null)
            {
                _imgW = _bitmap.PixelSize.Width;
                _imgH = _bitmap.PixelSize.Height;
                // Restore from doc (may call FitToWindow if PanZoomScale is null).
                // Returns early if the control isn't sized yet; OnSizeChanged handles it.
                RestoreFromDoc();
            }
        }
    }

    // ── Transform helpers ─────────────────────────────────────────────────────

    /// <summary>
    /// Reads pan/zoom state from the document ViewModel. If PanZoomScale is null,
    /// falls back to FitToWindow. Safe to call before layout (guards on Bounds size).
    /// </summary>
    private void RestoreFromDoc()
    {
        if (_bitmap == null || Bounds.Width == 0 || Bounds.Height == 0) return;

        var vm = DataContext as PanoramaEditorViewModel;
        if (vm?.PanZoomScale is float scale)
        {
            _scale = scale;
            _offX  = vm.PanZoomOffX;
            _offY  = vm.PanZoomOffY;
        }
        else
        {
            // No saved state → fit to window (stays in fit mode until user zooms).
            FitToWindow();
        }
        ReportViewCenter();
    }

    /// <summary>
    /// Tells the view-model which panorama direction is in the middle of the canvas,
    /// so "add marker" commands can place new markers where the user is looking.
    /// </summary>
    private void ReportViewCenter()
    {
        if (_bitmap == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        if (DataContext is not PanoramaEditorViewModel vm) return;
        var (yaw, pitch) = CanvasToCoords(new Point(Bounds.Width / 2, Bounds.Height / 2));
        vm.ViewCenter = new YawPitch(yaw, pitch);
    }

    /// <summary>
    /// Scales and centers the image to fill the canvas. Does NOT persist the
    /// computed values back to the ViewModel, so PanZoomScale stays null and the
    /// canvas keeps recalculating on every resize.
    /// </summary>
    private void FitToWindow()
    {
        if (_bitmap == null || Bounds.Width == 0 || Bounds.Height == 0) return;
        var scaleX = (float)(Bounds.Width  / _imgW);
        var scaleY = (float)(Bounds.Height / _imgH);
        _scale = Math.Min(scaleX, scaleY);
        _offX  = (float)((Bounds.Width  - _imgW * _scale) / 2f);
        _offY  = (float)((Bounds.Height - _imgH * _scale) / 2f);
    }

    /// <summary>
    /// Writes the current transform to the ViewModel so it persists across tab
    /// switches.  Calling this marks the document as having a user-set zoom (i.e.
    /// PanZoomScale becomes non-null, disabling fit-to-window mode).
    /// </summary>
    private void SaveToDoc()
    {
        if (DataContext is not PanoramaEditorViewModel vm) return;
        // Offsets must be written before Scale: setting Scale fires OnVmPropertyChanged
        // → RestoreFromDoc(), which reads OffX/OffY. If Scale were written first, the
        // restore would read stale offset values and undo the zoom anchor calculation.
        vm.PanZoomOffX  = _offX;
        vm.PanZoomOffY  = _offY;
        vm.PanZoomScale = _scale;
        ReportViewCenter();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // Always restore on size change: if PanZoomScale is null this recalculates
        // the fit; if it's non-null this re-applies the saved transform (no-op for
        // the common case where _scale/_offX/_offY already match).
        if (_bitmap != null && Bounds.Width > 0 && Bounds.Height > 0)
            RestoreFromDoc();
        InvalidateVisual();
    }

    // ── Rendering ─────────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        // Background
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(40, 40, 40)), new Rect(Bounds.Size));

        if (_bitmap == null)
        {
            var vm = DataContext as PanoramaEditorViewModel;
            var label = vm?.IsPreCaching == true
                ? "Caching images…"
                : "No image loaded — select a scene";
            var msg = new FormattedText(
                label,
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default), 18, Brushes.Gray);
            context.DrawText(msg, new Point(
                (Bounds.Width - msg.Width) / 2, (Bounds.Height - msg.Height) / 2));
            return;
        }

        // Panorama image, scaled+offset by the pan/zoom transform
        var dest = new Rect(_offX, _offY, _imgW * _scale, _imgH * _scale);
        context.DrawImage(_bitmap, new Rect(0, 0, _imgW, _imgH), dest);

        if (Scene != null)
        {
            // What visitors can see: out-of-reach parts dimmed, and the opening view's
            // field of view framed around the initial-view marker.  Under the markers,
            // so they stay easy to grab.  Optional (View ▸ Show Visible Area); the
            // yaw/pitch map in Properties is where this is always shown.
            if (DataContext is PanoramaEditorViewModel { ShowViewFrame: true } frameVm)
            {
                // The painter works on the whole sphere; a partial panorama fills only
                // part of that rectangle, and the drawing is clipped to the picture.
                var cover   = CurrentCoverage();
                var sphereW = dest.Width  * 360.0 / cover.Haov;
                var sphereH = dest.Height * 180.0 / cover.Vaov;
                var sphere  = new Rect(
                    dest.X - (sphereW - dest.Width) / 2.0,
                    dest.Y - (90.0 - (cover.VOffset + cover.Vaov / 2.0)) / 180.0 * sphereH,
                    sphereW, sphereH);
                ViewFramePainter.Draw(context, sphere, frameVm.ViewFrame,
                    Scene.Initial.Yaw * 180.0 / Math.PI,
                    90.0 - Scene.Initial.Pitch * 180.0 / Math.PI,
                    ViewFramePainter.Style.Photo, clip: dest);
            }

            // Snapshot to a list so a concurrent edit can't disrupt enumeration
            foreach (var m in Scene.Markers.ToList())
                DrawMarker(context, m, m == SelectedMarker);

            var (cx, cy) = CoordsToCanvas(Scene.Initial.Yaw, Scene.Initial.Pitch);
            DrawInitialMarker(context, cx, cy);
        }
    }

    private void DrawMarker(DrawingContext context, MarkerBase m, bool selected)
    {
        if (!m.Coords.HasValue) return;
        var (cx, cy) = CoordsToCanvas(m.Coords.Value.Yaw, m.Coords.Value.Pitch);

        // Same badge the tree, the icon picker and the exported tour show: colour by
        // marker type, glyph from the marker's icon (or the type's default).
        MarkerIconRenderer.Draw(context, new Point(cx, cy), MarkerRadius,
            m.Type, m.Marker, selected);
    }

    /// <summary>
    /// Draws the initial-viewpoint marker: a circle with cardinal tick marks
    /// extending outward, indicating it can be dragged.
    /// </summary>
    private static void DrawInitialMarker(DrawingContext context, float cx, float cy)
    {
        var color = Color.FromArgb(210, 255, 200, 0);
        var pen   = new Pen(new SolidColorBrush(color), 1.5);
        var fill  = new SolidColorBrush(Color.FromArgb(55, 255, 200, 0));
        const float r   = InitialCircleR;
        const float ext = InitialTickExt;

        // Semi-transparent circle (signals "this is the view cone")
        context.DrawEllipse(fill, pen, new Point(cx, cy), r, r);

        // Cardinal tick marks beyond the circle (signals "draggable")
        context.DrawLine(pen, new Point(cx - r - ext, cy), new Point(cx - r, cy));
        context.DrawLine(pen, new Point(cx + r,       cy), new Point(cx + r + ext, cy));
        context.DrawLine(pen, new Point(cx, cy - r - ext), new Point(cx, cy - r));
        context.DrawLine(pen, new Point(cx, cy + r),       new Point(cx, cy + r + ext));

        // Center dot
        context.DrawEllipse(new SolidColorBrush(color), null, new Point(cx, cy), 3f, 3f);
    }

    // ── Coordinate helpers ────────────────────────────────────────────────────

    // PanoramaCoverage knows which part of the sphere the image shows; for a full
    // panorama that is all of it.  Directions a partial image does not show map to
    // points outside the image.

    /// <summary>How much of the sphere the scene's image covers; full when unknown.</summary>
    private PanoramaCoverage CurrentCoverage() =>
        DataContext is PanoramaEditorViewModel vm ? vm.Coverage : PanoramaCoverage.Full;

    private (float x, float y) CoordsToCanvas(double yaw, double pitch)
    {
        if (_bitmap == null) return (0, 0);
        // Internal pitch counts down from straight up; the viewer's up from the horizon.
        var (fx, fy) = CurrentCoverage().ToImage(yaw * 180.0 / Math.PI, 90.0 - pitch * 180.0 / Math.PI);
        var px = (float)(fx * _imgW);
        var py = (float)(fy * _imgH);
        return (px * _scale + _offX, py * _scale + _offY);
    }

    private (double yaw, double pitch) CanvasToCoords(Point pt)
    {
        if (_bitmap == null) return (0, Math.PI / 2);
        var imgX = ((float)pt.X - _offX) / _scale;
        var imgY = ((float)pt.Y - _offY) / _scale;
        imgX = Math.Clamp(imgX, 0, _imgW);
        imgY = Math.Clamp(imgY, 0, _imgH);
        var (yawDeg, pitchDeg) = CurrentCoverage().FromImage(imgX / _imgW, imgY / _imgH);
        var yaw   = yawDeg * Math.PI / 180.0;
        var pitch = (90.0 - pitchDeg) * Math.PI / 180.0;
        return (yaw, pitch);
    }

    private MarkerBase? HitTest(Point pt)
    {
        if (Scene == null) return null;
        foreach (var m in Scene.Markers)
        {
            if (!m.Coords.HasValue) continue;
            var (cx, cy) = CoordsToCanvas(m.Coords.Value.Yaw, m.Coords.Value.Pitch);
            var dx = (float)pt.X - cx;
            var dy = (float)pt.Y - cy;
            if (dx * dx + dy * dy <= HitRadius * HitRadius) return m;
        }
        return null;
    }

    // ── Input handling ────────────────────────────────────────────────────────

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space) _spaceHeld = true;
        if (e.Key == Key.Delete && SelectedMarker != null
            && DataContext is PanoramaEditorViewModel vm
            && vm.DeleteSelectedMarkerCommand.CanExecute(null))
        {
            // Go through the view-model so the deletion takes the same path (and undo
            // step) as every other delete button.  Handled: the window-level Delete
            // shortcut must not fire a second time for the same key press.
            vm.DeleteSelectedMarkerCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space) _spaceHeld = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_bitmap == null) return;
        if ((DataContext as PanoramaEditorViewModel)?.PanZoomScale is null)
            FitToWindow();
        var factor = e.Delta.Y > 0 ? 1.15f : 1f / 1.15f;
        var pos = e.GetPosition(this);
        ApplyZoom(factor, (float)pos.X, (float)pos.Y);
        SaveToDoc();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;

        // Whatever this press starts is a new undo step, never a continuation of the
        // previous edit.
        (DataContext as PanoramaEditorViewModel)?.SealUndoStep();

        // Middle mouse or Space+left → pan
        if (props.IsMiddleButtonPressed || (props.IsLeftButtonPressed && _spaceHeld))
        {
            _isPanning = true;
            _panStart = pt;
            _panOffXStart = _offX;
            _panOffYStart = _offY;
            e.Pointer.Capture(this);
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            var hit = HitTest(pt);
            if (hit != null)
            {
                // Start potential marker drag
                _dragging = hit;
                _dragMoved = false;
                _dragStart = pt;
                e.Pointer.Capture(this);
                SelectedMarker = hit;
                MarkerSelected?.Invoke(hit);
            }
            else
            {
                // Check for initial-viewpoint drag (only when no marker is hit)
                if (Scene != null && _bitmap != null)
                {
                    var (icx, icy) = CoordsToCanvas(Scene.Initial.Yaw, Scene.Initial.Pitch);
                    var idx = (float)pt.X - icx;
                    var idy = (float)pt.Y - icy;
                    if (idx * idx + idy * idy <= InitialHitRadius * InitialHitRadius)
                    {
                        _draggingInitial = true;
                        e.Pointer.Capture(this);
                        return;
                    }
                }

                SelectedMarker = null;
                MarkerSelected?.Invoke(null);
                _dragging = null;
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pt = e.GetPosition(this);

        if (_isPanning)
        {
            _offX = _panOffXStart + (float)(pt.X - _panStart.X);
            _offY = _panOffYStart + (float)(pt.Y - _panStart.Y);
            SaveToDoc();
            InvalidateVisual();
            return;
        }

        // Initial-viewpoint drag
        if (_draggingInitial && Scene != null)
        {
            var (yaw, pitch) = CanvasToCoords(pt);
            Scene.Initial = new YawPitch(yaw, pitch);
            InitialViewChanged?.Invoke(yaw, pitch);
            InvalidateVisual();
            return;
        }

        // Marker drag
        if (_dragging != null && _dragging.Coords.HasValue)
        {
            var dx = pt.X - _dragStart.X;
            var dy = pt.Y - _dragStart.Y;
            if (Math.Sqrt(dx * dx + dy * dy) > 3) _dragMoved = true;

            if (_dragMoved)
            {
                // Coords notifies: the PropertyGrid follows the drag and the change
                // tracker folds all frames of it into one "Move Marker" undo step.
                var (yaw, pitch) = CanvasToCoords(pt);
                _dragging.Coords = new YawPitch(yaw, pitch);
                InvalidateVisual();
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);

        if (_isPanning) { _isPanning = false; return; }

        // A finished drag is a complete undo step; the next edit starts a new one.
        if (_draggingInitial || _dragging != null)
            (DataContext as PanoramaEditorViewModel)?.SealUndoStep();

        if (_draggingInitial) { _draggingInitial = false; return; }

        if (_dragging != null)
        {
            _dragging = null;
            _dragMoved = false;
            return;
        }

        // Right-click on empty canvas space → fire AddMarkerRequested at the
        // cursor's equirectangular position.  The view's context menu then
        // lets the user pick the marker type.
        if (e.InitialPressMouseButton == MouseButton.Right
            && HitTest(e.GetPosition(this)) == null)
        {
            var (yaw, pitch) = CanvasToCoords(e.GetPosition(this));
            AddMarkerRequested?.Invoke(yaw, pitch);
        }
    }

    private void OnScenePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Scene.Image))
        {
            // Force unconditional reload: the key can be identical (same scene ID + ext)
            // even when the underlying image bytes have been replaced in the store.
            _loadedImagePath = null;
            LoadSceneImage();
            InvalidateVisual();
        }
        else if (e.PropertyName == nameof(Scene.Initial))
        {
            InvalidateVisual();
        }
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PanoramaEditorViewModel.PanZoomScale))
        {
            RestoreFromDoc();
            InvalidateVisual();
        }
        else if (e.PropertyName is nameof(PanoramaEditorViewModel.ViewFrame)
                               or nameof(PanoramaEditorViewModel.Coverage))
        {
            InvalidateVisual(); // a limit, the field of view or the image's coverage changed
        }
        else if (e.PropertyName == nameof(PanoramaEditorViewModel.IsPreCaching))
        {
            var vm = DataContext as PanoramaEditorViewModel;
            if (vm?.IsPreCaching == false && _bitmap == null)
            {
                // Pre-cache finished and we still have no bitmap — retry the load
                // (covers the case where the canvas attached before the store was ready).
                _loadedImagePath = null;
                LoadSceneImage();
            }
            InvalidateVisual();
        }
    }

    protected override void OnDoubleTapped(TappedEventArgs e)
    {
        base.OnDoubleTapped(e);
        var pt = e.GetPosition(this);
        if (HitTest(pt) != null) return; // double-click on existing marker = ignore
        var (yaw, pitch) = CanvasToCoords(pt);
        AddMarkerRequested?.Invoke(yaw, pitch);
    }

    // ── Zoom helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// Applies a zoom factor anchored at (anchorX, anchorY) in canvas coordinates.
    /// The image point under the anchor stays fixed on screen.
    /// Scale is clamped to [0.1, 20].
    /// </summary>
    private void ApplyZoom(float factor, float anchorX, float anchorY)
    {
        var oldScale = _scale;
        _scale = Math.Clamp(_scale * factor, 0.1f, 20f);
        var actualFactor = _scale / oldScale;
        _offX = anchorX - (anchorX - _offX) * actualFactor;
        _offY = anchorY - (anchorY - _offY) * actualFactor;
    }

    // ── External zoom API (called by the zoom toolbar) ────────────────────────

    /// <summary>
    /// Multiplies the current scale by <paramref name="factor"/>, keeping the
    /// canvas centre pinned to the same image pixel.
    /// </summary>
    public void ZoomBy(float factor)
    {
        if (_bitmap == null) return;
        // When in fit mode PanZoomScale is null; compute the fit values first so
        // _scale/_offX/_offY are meaningful before we multiply.
        if ((DataContext as PanoramaEditorViewModel)?.PanZoomScale is null)
            FitToWindow();

        ApplyZoom(factor, (float)(Bounds.Width / 2), (float)(Bounds.Height / 2));
        SaveToDoc();
        InvalidateVisual();
    }

    /// <summary>
    /// Sets an absolute scale (1.0 = one screen pixel per image pixel), centred
    /// on the middle of the image.
    /// </summary>
    public void ZoomAbsolute(float scale)
    {
        if (_bitmap == null) return;
        var cx = (float)(Bounds.Width  / 2);
        var cy = (float)(Bounds.Height / 2);
        _scale = scale;
        _offX  = cx - (_imgW / 2f) * _scale;
        _offY  = cy - (_imgH / 2f) * _scale;
        SaveToDoc();
        InvalidateVisual();
    }

    /// <summary>Resets to fit-to-window mode (clears the saved zoom state).</summary>
    public void ZoomFit()
    {
        if (DataContext is PanoramaEditorViewModel vm)
            vm.PanZoomScale = null;
        FitToWindow();
        InvalidateVisual();
    }
}
