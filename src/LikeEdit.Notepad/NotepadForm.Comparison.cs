namespace LikeEdit.Notepad;

public sealed partial class NotepadForm
{
    private void AddComparisonMenu()
    {
        var compare = new ToolStripMenuItem("&Compare") { Name = "CompareMenu" };
        Item(compare, "Two &files…", Keys.None, CompareFilesFromUi, "CompareFiles");
        Item(compare, "Two &directories…", Keys.None, CompareDirectoriesFromUi, "CompareDirectories");
        _menu.Items.Insert(1, compare);
    }

    public void OpenComparison(string left, string right)
    {
        var comparison = new ComparisonForm(left, right);
        comparison.OpenFileRequested += (_, e) =>
        {
            e.Handled = true;
            OpenDocumentFromUi(e.Path);
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            _workspace.ActiveEditor?.Focus();
        };
        comparison.Show(this);
    }

    private void CompareFilesFromUi()
    {
        using var dialog = new OpenFileDialog { Title = "Compare — choose the left file", Filter = "All files (*.*)|*.*", Multiselect = false, CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string left = dialog.FileName;
        dialog.Title = "Compare — choose the right file";
        dialog.FileName = "";
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        OpenComparison(left, dialog.FileName);
    }

    private void CompareDirectoriesFromUi()
    {
        using var dialog = new FolderBrowserDialog { Description = "Compare — choose the left directory", UseDescriptionForTitle = true, ShowNewFolderButton = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string left = dialog.SelectedPath;
        dialog.Description = "Compare — choose the right directory";
        dialog.SelectedPath = "";
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        OpenComparison(left, dialog.SelectedPath);
    }
}
