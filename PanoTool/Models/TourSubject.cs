using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Zenkei.Icons;
using Zenkei.PropertyGrid;

namespace Zenkei.Models;

/// <summary>
/// PropertyGrid subject shown when the tour root node is selected.
/// Delegates to both <see cref="TourInfo"/> and <see cref="TourDefaults"/>
/// so all tour-level properties appear in one flat list.
///
/// It holds no state of its own: change notifications are forwarded from the two
/// underlying objects, so the grid also refreshes when they are changed elsewhere
/// (Project Settings dialog, undo/redo).
/// </summary>
public sealed class TourSubject : INotifyPropertyChanged
{
    private readonly TourDocument _doc;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notify(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public TourSubject(TourDocument doc)
    {
        _doc = doc ?? throw new ArgumentNullException(nameof(doc));

        // Same lifetime as the document, so these subscriptions never need removing.
        doc.Information.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(TourInfo.Title):  Notify(nameof(Title));  break;
                case nameof(TourInfo.Author): Notify(nameof(Author)); break;
            }
        };
        doc.Default.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(TourDefaults.HFov):       Notify(nameof(DefaultHFov));  break;
                case nameof(TourDefaults.FirstScene): Notify(nameof(InitialScene)); break;
                case nameof(TourDefaults.MarkerTheme): Notify(nameof(MarkerTheme)); break;
            }
        };
    }

    // ── Tour info ──────────────────────────────────────────────────────────────

    [Category("Tour"), Description("Display title of the tour")]
    public string Title
    {
        get => _doc.Information.Title;
        set => _doc.Information.Title = value;
    }

    [Category("Tour"), Description("Tour author name")]
    public string Author
    {
        get => _doc.Information.Author;
        set => _doc.Information.Author = value;
    }

    // ── Tour defaults ──────────────────────────────────────────────────────────

    [Degrees]
    [Range(10.0, 170.0)]
    [Category("Defaults"), Description("Default horizontal field of view in degrees")]
    public double DefaultHFov
    {
        get => _doc.Default.HFov;
        set => _doc.Default.HFov = value;
    }

    [DisplayName("Marker Icons")]
    [Category("Defaults"), Description("Icon style for the built-in marker icons, in the editor and the exported tour")]
    public MarkerIconTheme MarkerTheme
    {
        get => _doc.Default.MarkerTheme;
        set => _doc.Default.MarkerTheme = value;
    }

    [SceneId]
    [Category("Defaults"), Description("ID of the scene shown first when the tour loads")]
    public string InitialScene
    {
        get => _doc.Default.FirstScene ?? "";
        set => _doc.Default.FirstScene = string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
