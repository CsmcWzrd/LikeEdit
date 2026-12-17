using System.ComponentModel;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using LikeEdit.Core;

namespace LikeEdit.Notepad;

public sealed partial class NotepadForm
{
    private readonly PrintDocument _printDocument = new();
    private string _printAllText = "", _printSelection = "", _printText = "", _printTitle = "Untitled";
    private string _printFamily = "Consolas";
    private float _printSize = 11;
    private FontStyle _printStyle;
    private int _printTabSize = 4, _printOffset, _printPage;
    private Font? _printFont;
    private string? _printFailure;

    private void InitializePrinting()
    {
        _printDocument.BeginPrint += (_, _) =>
        {
            _printOffset = 0; _printPage = 0; _printFailure = null;
            _printText = _printDocument.PrinterSettings.PrintRange == PrintRange.Selection ? _printSelection : _printAllText;
            _printFont?.Dispose();
            _printFont = new Font(_printFamily, _printSize, _printStyle, GraphicsUnit.Point);
        };
        _printDocument.PrintPage += PrintPage;
        _printDocument.EndPrint += (_, _) => { _printFont?.Dispose(); _printFont = null; };
    }

    private bool PreparePrintSnapshot()
    {
        if (_workspace.ActiveEditor is not { } editor) return false;
        _printAllText = editor.Document.Text;
        _printSelection = editor.Session.SelectedText;
        _printTitle = TitleOf(editor);
        _printFamily = editor.Font.FontFamily.Name;
        _printSize = editor.Font.SizeInPoints;
        _printStyle = editor.Font.Style;
        _printTabSize = editor.TabSize;
        _printDocument.DocumentName = _printTitle;
        _printDocument.PrinterSettings.PrintRange = PrintRange.AllPages;
        return true;
    }

    private void PageSetup()
    {
        try
        {
            using var dialog = new PageSetupDialog { Document = _printDocument, AllowMargins = true, AllowOrientation = true, AllowPaper = true, AllowPrinter = true, EnableMetric = true };
            dialog.ShowDialog(this);
        }
        catch (Exception ex) when (PrintingError(ex)) { ShowPrintError(ex.Message); }
    }

    private void PrintActive()
    {
        try
        {
            if (!PreparePrintSnapshot()) return;
            using var dialog = new PrintDialog
            {
                Document = _printDocument, UseEXDialog = true,
                AllowSelection = _printSelection.Length > 0, AllowSomePages = false, AllowCurrentPage = false
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (!_printDocument.PrinterSettings.IsValid) throw new InvalidPrinterException(_printDocument.PrinterSettings);
            _printDocument.Print();
            if (_printFailure is not null) ShowPrintError(_printFailure);
        }
        catch (Exception ex) when (PrintingError(ex)) { ShowPrintError(ex.Message); }
        finally { _printAllText = _printSelection = _printText = ""; }
    }

    private void PrintPreview()
    {
        try
        {
            if (!PreparePrintSnapshot()) return;
            if (!_printDocument.PrinterSettings.IsValid) throw new InvalidPrinterException(_printDocument.PrinterSettings);
            using var preview = new PrintPreviewDialog { Document = _printDocument, UseAntiAlias = true, Width = 1000, Height = 760, StartPosition = FormStartPosition.CenterParent };
            preview.ShowDialog(this);
            if (_printFailure is not null) ShowPrintError(_printFailure);
        }
        catch (Exception ex) when (PrintingError(ex)) { ShowPrintError(ex.Message); }
        finally { _printAllText = _printSelection = _printText = ""; }
    }

    private void PrintPage(object? sender, PrintPageEventArgs e)
    {
        try
        {
            if (e.Graphics is not Graphics graphics || _printFont is not Font font)
                throw new InvalidOperationException("The printer did not provide a drawing surface.");
            float lineHeight = font.GetHeight(graphics);
            var body = new RectangleF(e.MarginBounds.Left, e.MarginBounds.Top + lineHeight * 1.7F,
                e.MarginBounds.Width, e.MarginBounds.Height - lineHeight * 3.4F);
            if (body.Width < lineHeight || body.Height < lineHeight)
                throw new InvalidOperationException("The selected margins leave no printable text area. Adjust Page Setup.");
            _printPage++;
            using var header = new Font(SystemFonts.MessageBoxFont?.FontFamily ?? font.FontFamily, 9F);
            graphics.DrawString(_printTitle, header, Brushes.Black,
                new RectangleF(e.MarginBounds.Left, e.MarginBounds.Top, e.MarginBounds.Width, lineHeight * 1.4F));
            using var format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.LineLimit | StringFormatFlags.MeasureTrailingSpaces };
            float spaceWidth = graphics.MeasureString(" ", font, new SizeF(1000, lineHeight * 2), format).Width;
            format.SetTabStops(0, [Math.Max(1, spaceWidth * _printTabSize)]);
            string remainder = _printText[_printOffset..];
            if (remainder.Length > 0)
            {
                graphics.MeasureString(remainder, font, body.Size, format, out int characters, out _);
                characters = TextNavigation.ClampToBoundary(remainder, characters);
                if (characters <= 0) throw new InvalidOperationException("The selected font cannot fit in the printable area.");
                graphics.DrawString(remainder[..characters], font, Brushes.Black, body, format);
                _printOffset += characters;
            }
            using var footer = new StringFormat { Alignment = StringAlignment.Center };
            graphics.DrawString("Page " + _printPage, header, Brushes.Black,
                new RectangleF(e.MarginBounds.Left, e.MarginBounds.Bottom - lineHeight, e.MarginBounds.Width, lineHeight * 1.4F), footer);
            e.HasMorePages = _printOffset < _printText.Length;
        }
        catch (Exception ex) when (PrintingError(ex))
        {
            _printFailure = ex.Message;
            e.Cancel = true;
            e.HasMorePages = false;
        }
    }

    private static bool PrintingError(Exception ex) => ex is InvalidPrinterException or Win32Exception or ExternalException or
        IOException or InvalidOperationException or ArgumentException or NotSupportedException;

    private void ShowPrintError(string message)
    {
        SetNotice("Printing failed: " + message);
        MessageBox.Show(this, message, "Printing — LikeEdit Notepad", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
