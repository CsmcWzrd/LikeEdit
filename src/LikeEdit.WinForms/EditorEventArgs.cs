using LikeEdit.Core;

namespace LikeEdit.WinForms;

/// <summary>Raised after four consecutive, nonrepeated Escape key presses.</summary>
public sealed class EditorExitRequestedEventArgs : EventArgs
{
    public LikeEditControl Editor { get; }
    /// <summary>Set true if the host has transferred focus itself.</summary>
    public bool Handled { get; set; }
    public EditorExitRequestedEventArgs(LikeEditControl editor) => Editor = editor;
}

public sealed class EditorEventArgs : EventArgs
{
    public LikeEditControl Editor { get; }
    public EditorEventArgs(LikeEditControl editor) => Editor = editor;
}

public sealed class DocumentClosingEventArgs : System.ComponentModel.CancelEventArgs
{
    public LikeEditControl Editor { get; }
    public bool Force { get; }
    public DocumentClosingEventArgs(LikeEditControl editor, bool force) { Editor = editor; Force = force; }
}

public sealed class EditorHostCommandEventArgs : EventArgs
{
    public LikeEditControl Editor { get; }
    public HostCommandEventArgs Request { get; }
    public bool Handled { get; set; }
    public EditorHostCommandEventArgs(LikeEditControl editor, HostCommandEventArgs request)
    { Editor = editor; Request = request; }
}
