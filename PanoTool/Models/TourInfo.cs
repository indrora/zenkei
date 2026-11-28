using System.ComponentModel;
using System.Runtime.CompilerServices;
using Zenkei.Editing;

namespace Zenkei.Models;

public class TourInfo : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notify([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    // A new tour is named in the user's language; from then on the title is their data.
    private string _title = T(S.UntitledTour);
    [Undoable(nameof(S.Undo_EditTourTitle))]
    [LocalizedCategory(nameof(S.Category_Tour)), LocalizedDescription(nameof(S.Desc_DisplayTitleOfTheTour))]
    [LocalizedDisplayName(nameof(S.Prop_Title))]
    public string Title { get => _title; set { _title = value; Notify(); } }

    private string _author = "";
    [Undoable(nameof(S.Undo_EditTourAuthor))]
    [LocalizedCategory(nameof(S.Category_Tour)), LocalizedDescription(nameof(S.Desc_TourAuthorName))]
    [LocalizedDisplayName(nameof(S.Prop_Author))]
    public string Author { get => _author; set { _author = value; Notify(); } }
}
