using Avalonia.Controls;
using Avalonia.Interactivity;
using Zenkei.Controls;
using Zenkei.Models.Markers;
using Zenkei.ViewModels;

namespace Zenkei.Views;

public partial class PanoramaEditorView : UserControl
{
    private double _pendingYaw, _pendingPitch;

    // Context menu is built in code so Avalonia's auto-open-on-right-click
    // doesn't fire before we've stored the cursor coordinates.
    private readonly ContextMenu _markerContextMenu;

    public PanoramaEditorView()
    {
        InitializeComponent();

        _markerContextMenu = BuildContextMenu();

        var canvas = this.FindControl<PanoramaCanvas>("Canvas")!;
        canvas.MarkerSelected        += OnMarkerSelected;
        canvas.AddMarkerRequested    += OnAddMarkerRequested;
        canvas.InitialViewChanged    += OnCanvasInitialViewChanged;

        this.FindControl<Button>("ZoomInBtn")! .Click += (_, _) => canvas.ZoomBy(1.10f);
        this.FindControl<Button>("ZoomOutBtn")!.Click += (_, _) => canvas.ZoomBy(1f / 1.10f);
        this.FindControl<Button>("Zoom50Btn")! .Click += (_, _) => canvas.ZoomAbsolute(0.5f);
        this.FindControl<Button>("Zoom100Btn")!.Click += (_, _) => canvas.ZoomAbsolute(1.0f);
    }

    private ContextMenu BuildContextMenu()
    {
        static MenuItem Item(string header, string type) => new()
        {
            Header = header,
            Tag    = type,
            Icon   = new MarkerIconView { MarkerType = type, Width = 16, Height = 16 },
        };

        var items = new[]
        {
            Item("Add Info Marker", "info"),
            Item("Add Scene Link",  "scene"),
            Item("Add Web Link",    "link"),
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
