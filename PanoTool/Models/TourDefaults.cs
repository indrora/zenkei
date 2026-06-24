using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Zenkei.Models;

public class TourDefaults : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private double _hFov = 120.0;
    public double HFov
    {
        get => _hFov;
        set { _hFov = value; Notify(); }
    }

    private string? _firstScene;
    /// <summary>Scene ID shown first when the tour loads; null = use the first scene in document order.</summary>
    public string? FirstScene
    {
        get => _firstScene;
        set { _firstScene = value; Notify(); }
    }
}
