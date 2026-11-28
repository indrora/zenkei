using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Zenkei.Controls;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;

namespace Zenkei.Views;

public partial class PanoramaEditorView : UserControl
{
    // One zoom step for the In/Out commands (wheel zoom uses its own, finer step).
    private const float ZoomStep = 1.25f;

    private double _pendingYaw, _pendingPitch;

    // Context menu is built in code so Avalonia's auto-open-on-right-click
    // doesn't fire before we've stored the cursor coordinates.
    private readonly ContextMenu _markerContextMenu;

    private readonly PanoramaCanvas _canvas;

    // View-model whose ZoomRequested event this view currently handles.
    private PanoramaEditorViewModel? _zoomSource;
    private bool _attached;

    public PanoramaEditorView()
    {
        InitializeComponent();

        _markerContextMenu = BuildContextMenu();

        _canvas = this.FindControl<PanoramaCanvas>("Canvas")!;
        _canvas.MarkerSelected        += OnMarkerSelected;
        _canvas.AddMarkerRequested    += OnAddMarkerRequested;
        _canvas.InitialViewChanged    += OnCanvasInitialViewChanged;

        DataContextChanged += (_, _) => HookZoomRequests();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        HookZoomRequests();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // Dock may build a new view per tab switch; a discarded one must not keep
        // answering (or being kept alive by) the long-lived view-model's event.
        _attached = false;
        UnhookZoomRequests();
    }

    // ── Zoom commands (menu, shortcuts, HUD buttons) → canvas ─────────────────

    private void HookZoomRequests()
    {
        var vm = DataContext as PanoramaEditorViewModel;
        if (ReferenceEquals(vm, _zoomSource)) return;
        UnhookZoomRequests();
        if (vm == null || !_attached) return;
        _zoomSource = vm;
        vm.ZoomRequested += OnZoomRequested;
    }

    private void UnhookZoomRequests()
    {
        if (_zoomSource != null) _zoomSource.ZoomRequested -= OnZoomRequested;
        _zoomSource = null;
    }

    private void OnZoomRequested(ZoomRequest request)
    {
        switch (request)
        {
            case ZoomRequest.In:     _canvas.ZoomBy(ZoomStep);       break;
            case ZoomRequest.Out:    _canvas.ZoomBy(1f / ZoomStep);  break;
            case ZoomRequest.Half:   _canvas.ZoomAbsolute(0.5f);     break;
            case ZoomRequest.Actual: _canvas.ZoomAbsolute(1.0f);     break;
        }
    }

    // ── Canvas events ─────────────────────────────────────────────────────────

    private ContextMenu BuildContextMenu()
    {
        // The same plain icons as the Marker menu and the toolbar: these are commands,
        // not markers, so they do not wear the marker badges.
        static MenuItem Item(string header, string type, FluentIcons.Common.Symbol symbol) => new()
        {
            Header = header,
            Tag    = type,
            Icon   = new FluentIcons.Avalonia.SymbolIcon { Symbol = symbol },
        };

        var items = new[]
        {
            Item(T(S.AddInfoMarker), "info",       FluentIcons.Common.Symbol.Info),
            Item(T(S.AddSceneLink),  "scene",      FluentIcons.Common.Symbol.ArrowCircleUp),
            Item(T(S.AddWebLink),    "link",       FluentIcons.Common.Symbol.Link),
            Item(T(S.AddAttachment),  "attachment", FluentIcons.Common.Symbol.Attach),
        };
        foreach (var mi in items)
            mi.Click += OnContextMenuItemClick;

        var cm = new ContextMenu();
        foreach (var mi in items)
            cm.Items.Add(mi);
        return cm;
    }

    private void OnMarkerSelected(MarkerBase? marker)
    {
        if (DataContext is PanoramaEditorViewModel vm)
            vm.SelectedMarker = marker;
    }

    private void OnCanvasInitialViewChanged(double yaw, double pitch)
    {
        if (DataContext is PanoramaEditorViewModel vm)
            vm.OnInitialViewChanged(yaw, pitch);
    }

    private void OnAddMarkerRequested(double yaw, double pitch)
    {
        _pendingYaw   = yaw;
        _pendingPitch = pitch;
        _markerContextMenu.Open(this);
    }

    private void OnContextMenuItemClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PanoramaEditorViewModel vm) return;
        if (sender is not MenuItem mi) return;

        // The view-model creates and selects the marker; the canvas redraws itself
        // because it listens to the scene's marker list.
        vm.AddMarker(mi.Tag as string ?? "info", _pendingYaw, _pendingPitch);
    }
}
