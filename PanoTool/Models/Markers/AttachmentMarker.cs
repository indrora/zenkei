using System.ComponentModel;
using Zenkei.Editing;
using Zenkei.PropertyGrid;

namespace Zenkei.Models.Markers;

/// <summary>
/// A marker that carries a file — a photo, video, PDF, anything.  In the exported
/// tour it opens a preview window from which the file can be downloaded or opened in
/// a new tab.  The file itself lives in the project archive under <c>attachments/</c>.
/// </summary>
public class AttachmentMarker : MarkerBase
{
    public override string Type => "attachment";

    // Archive entry key (e.g. "attachments/1a2b3c4d-brochure.pdf"); "" = nothing attached yet.
    // Rendered by AttachmentFileCellFactory as file info plus a "Choose File…" button.
    private string _file = "";
    [AttachmentFile]
    [Undoable(nameof(S.Undo_ChangeAttachment), Coalesce = false)]
    [LocalizedCategory(nameof(S.Category_Attachment)), LocalizedDescription(nameof(S.Desc_TheFileVisitorsCanPreviewAndDownload))]
    [LocalizedDisplayName(nameof(S.Prop_File))]
    public string File { get => _file; set { _file = value ?? ""; OnPropertyChanged(); } }

    // The file's original name: shown to visitors and used as the download name
    // (the archive key carries a prefix to keep entries unique).
    private string? _fileName;
    [Browsable(false)]
    [Undoable(nameof(S.Undo_ChangeAttachment), Coalesce = false)]
    public string? FileName { get => _fileName; set { _fileName = value; OnPropertyChanged(); } }

    // Heading of the preview window.  Empty: the label, then the file name, is used.
    private string? _title;
    [Undoable(nameof(S.Undo_EditAttachmentTitle))]
    [LocalizedDisplayName(nameof(S.Prop_Title))]
    [LocalizedCategory(nameof(S.Category_Attachment)), LocalizedDescription(nameof(S.Desc_HeadingOfThePreviewWindowTheLabel))]
    public string? Title { get => _title; set { _title = value; OnPropertyChanged(); } }

    // A few lines shown under the file in the preview window.
    private string? _caption;
    [Multiline]
    [Undoable(nameof(S.Undo_EditAttachmentCaption))]
    [LocalizedDisplayName(nameof(S.Prop_Caption))]
    [LocalizedCategory(nameof(S.Category_Attachment)), LocalizedDescription(nameof(S.Desc_TextShownUnderTheFileInThe))]
    public string? Caption { get => _caption; set { _caption = value; OnPropertyChanged(); } }

    private string? _text;
    [Undoable(nameof(S.Undo_EditAttachmentLabel))]
    [LocalizedDisplayName(nameof(S.Prop_Label))]
    [LocalizedCategory(nameof(S.Category_Attachment)), LocalizedDescription(nameof(S.Desc_TextShownWhenHoveringTheMarkerAnd))]
    public string? Text { get => _text; set { _text = value; OnPropertyChanged(); } }
}
