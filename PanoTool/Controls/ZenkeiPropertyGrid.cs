using System.Collections.Generic;
using PGControl = Avalonia.PropertyGrid.Controls.PropertyGrid;
using Zenkei.PropertyGrid;
using Avalonia.Controls;

namespace Zenkei.Controls;

/// <summary>
/// PropertyGrid subclass that pre-registers Zenkei-specific cell factories.
/// Use this instead of <c>pg:PropertyGrid</c> everywhere in the project.
/// Set <see cref="SceneNames"/> to the open document's scene ID collection so that
/// <see cref="SceneIdCellFactory"/> can populate its ComboBox.
/// </summary>
public class ZenkeiPropertyGrid : PGControl
{
    /// <summary>
    /// Factory that returns the live scene-ID list for <see cref="SceneIdCellFactory"/>.
    /// Set from <see cref="Zenkei.Views.PropertiesView"/> to a delegate that reads
    /// from the current document so it remains correct after open/new-project.
    /// </summary>
    public Func<IEnumerable<string>?>? SceneNamesFactory { get; set; }

    /// <summary>Picture of a scene by ID, for the scene-link preview; set by PropertiesView.</summary>
    public Func<string, Avalonia.Media.IImage?>? SceneThumbnailProvider { get; set; }

    /// <summary>Describes an attachment marker's file ("name · size"); set by PropertiesView.</summary>
    public Func<Zenkei.Models.Markers.AttachmentMarker, string?>? AttachmentDescriber { get; set; }

    /// <summary>Names of the project's custom marker icons; set by PropertiesView.</summary>
    public Func<IEnumerable<string>?>? CustomIconNames { get; set; }

    /// <summary>Imports an image as a custom icon and assigns it to the marker; set by PropertiesView.</summary>
    public Func<Zenkei.Models.Markers.MarkerBase, Task>? IconImporter { get; set; }

    /// <summary>Lets the user take an icon from the bundled icon sets for the marker; set by PropertiesView.</summary>
    public Func<Zenkei.Models.Markers.MarkerBase, Task>? IconSetPicker { get; set; }

    /// <summary>Lets the user choose a file for an attachment marker; set by PropertiesView.</summary>
    public Func<Zenkei.Models.Markers.AttachmentMarker, Task>? AttachmentPicker { get; set; }

    /// <summary>
    /// The value an unset property of the edited object falls back to — (object,
    /// property name) → value, or null when unknown.  Cells for settings with a
    /// default show it as their placeholder; set by PropertiesView.
    /// </summary>
    public Func<object, string, object?>? InheritedValueProvider { get; set; }

    /// <summary>
    /// What is wrong with a property's value in combination with the others — (object,
    /// property name) → reason, or null when it is fine.  Cells show the reason under
    /// the value; set by whoever hosts the grid.
    /// </summary>
    public Func<object, string, string?>? ProblemProvider { get; set; }

    /// <summary>
    /// What visitors can see around a yaw/pitch property of the edited object, for its
    /// mini-map — (object, property name) → frame, or null; set by PropertiesView.
    /// </summary>
    public Func<object, string, Zenkei.Models.ViewFrame?>? ViewFrameProvider { get; set; }

    public ZenkeiPropertyGrid()
    {
        // Factories is initialised in PropertyGrid() before InitializeComponent,
        // so appending in the derived constructor body is safe.
        // YawPitchCellFactory (priority 2000) must be registered before
        // DegreeCellFactory (priority 1000) so it wins for YawPitch properties.
        Factories.AddFactory(new YawPitchCellFactory(
            (target, property) => ViewFrameProvider?.Invoke(target, property),
            (target, property) => ProblemProvider?.Invoke(target, property)));
        Factories.AddFactory(new DegreeCellFactory(
            (target, property) => InheritedValueProvider?.Invoke(target, property),
            (target, property) => ProblemProvider?.Invoke(target, property)));
        // InheritableBoolCellFactory renders bool? (follow the default / on / off).
        Factories.AddFactory(new InheritableBoolCellFactory(
            (target, property) => InheritedValueProvider?.Invoke(target, property)));
        // HexColorCellFactory renders [HexColor] strings as swatch + "#RRGGBB" box.
        Factories.AddFactory(new HexColorCellFactory(
            (target, property) => InheritedValueProvider?.Invoke(target, property)));
        Factories.AddFactory(new MultilineTextCellFactory());
        // SceneIdCellFactory calls SceneNamesFactory each time the dropdown opens so it
        // always reflects the current document even after a new/open replaces it.
        Factories.AddFactory(new SceneIdCellFactory(
            () => SceneNamesFactory?.Invoke(),
            id => SceneThumbnailProvider?.Invoke(id)));
        // SceneImageCellFactory renders Scene.Image as info text + Replace button (highest priority).
        Factories.AddFactory(new SceneImageCellFactory());
        // AttachmentFileCellFactory renders AttachmentMarker.File as file info + "Choose File…".
        Factories.AddFactory(new AttachmentFileCellFactory(
            m => AttachmentDescriber?.Invoke(m),
            m => AttachmentPicker?.Invoke(m)));
        // MarkerIconCellFactory renders MarkerBase.Marker as a drop-down of icon badges.
        Factories.AddFactory(new MarkerIconCellFactory(
            () => CustomIconNames?.Invoke(),
            m => IconImporter?.Invoke(m),
            m => IconSetPicker?.Invoke(m)));


        this.DefaultOptionsButton.Content = new FluentIcons.Avalonia.SymbolIcon{ Symbol = FluentIcons.Common.Symbol.Filter };

        this.DefaultOptionsButton.IsVisible = false;
        this.IsQuickFilterVisible = false; 
        this.IsAutoNameWidth = true;
        this.IsTitleVisible = false;
        
        this.LayoutStyle = Avalonia.PropertyGrid.ViewModels.PropertyGridLayoutStyle.Inline;  

        
    
    }
}
