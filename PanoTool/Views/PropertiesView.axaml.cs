using Avalonia.Controls;
using Zenkei.Controls;
using Zenkei.ViewModels;

namespace Zenkei.Views;

public partial class PropertiesView : UserControl
{
    public PropertiesView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        var grid = this.FindControl<ZenkeiPropertyGrid>("PropGrid");
        var vm   = DataContext as PropertiesViewModel;
        if (grid != null && vm != null)
            // Use a delegate so the factory always reads the current document's scene
            // list rather than the snapshot that existed when the view was first created.
        {
            grid.SceneNamesFactory   = () => vm.DocumentSceneNames;
            grid.SceneThumbnailProvider = vm.SceneThumbnail;
            grid.AttachmentDescriber = vm.DescribeAttachment;
            grid.AttachmentPicker    = vm.PickAttachmentAsync;
            grid.CustomIconNames     = () => vm.CustomIconNames;
            grid.IconImporter        = vm.ImportMarkerIconAsync;
            grid.IconSetPicker       = vm.PickMarkerIconFromSetAsync;
            grid.InheritedValueProvider = vm.InheritedValue;
            grid.ViewFrameProvider      = vm.ViewFrameFor;
            grid.ProblemProvider        = vm.ProblemFor;
        }
    }
}
