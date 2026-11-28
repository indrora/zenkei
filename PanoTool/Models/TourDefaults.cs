using System.ComponentModel;
using System.Runtime.CompilerServices;
using Zenkei.Editing;
using Zenkei.Icons;

namespace Zenkei.Models;

public class TourDefaults : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private double _hFov = 120.0;
    [Undoable("Change Default Field of View")]
    public double HFov
    {
        get => _hFov;
        set { _hFov = value; Notify(); }
    }

    private MarkerIconTheme _markerTheme = MarkerIconTheme.Fluent;
    /// <summary>Icon set the built-in marker icons are drawn with, in the editor and the exported tour.</summary>
    [Undoable("Change Marker Theme", Coalesce = false)]
    public MarkerIconTheme MarkerTheme
    {
        get => _markerTheme;
        set { _markerTheme = value; Notify(); }
    }

    private string? _firstScene;
    /// <summary>Scene ID shown first when the tour loads; null = use the first scene in document order.</summary>
    [Undoable("Change First Scene", Coalesce = false)]
    public string? FirstScene
    {
        get => _firstScene;
        set { _firstScene = value; Notify(); }
    }
}
