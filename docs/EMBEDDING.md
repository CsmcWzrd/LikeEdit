# Embedding LikeEdit in a C# Windows application

## References and threading

Reference `src/LikeEdit.WinForms/LikeEdit.WinForms.csproj`; its project references bring in Core and Syntax. For a WinForms host use:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../LikeEdit.Notepad/src/LikeEdit.WinForms/LikeEdit.WinForms.csproj" />
  </ItemGroup>
</Project>
```

Build this .NET 10 host and its references with `-p:LikeEditTargetFramework=net10.0`. For VS 2022 compatibility, use `net8.0-windows` and the solution default. A .NET 6 or .NET Framework 4.8 host cannot directly reference either delivered target. .NET 10 is the production-qualification target; .NET 8 is a compatibility target.

Run Windows Forms on an STA thread using `[STAThread]`. Create, mutate and dispose controls on their UI thread. `EditorSession`, `TextDocument`, and `SyntaxCache` are not concurrent collections. For worker results call `editor.BeginInvoke(() => editor.Session.InsertText(result))` from your host after confirming that the control has not been disposed.

## Control API

| API | Meaning |
|---|---|
| `new LikeEditControl()` | New independent control, owning its internal session |
| `new LikeEditControl(existingSession)` | Control using a host-owned session; disposal leaves that session alive |
| `SetDocument(TextDocument)` | Replace current session, reset viewport, detect syntax from path when automatic detection is enabled; control owns the new session |
| `LoadFile(path)` / `SaveFile(path?)` | Load/save with normal exceptions for the host to handle |
| `GetText()` / `SetText(text)` | Read/directly replace text; direct replacement resets stale undo history |
| `Session` / `Document` | Access reusable model and editing commands |
| `Language` / `Highlighter` | Select a built-in language or an `ISyntaxHighlighter` implementation; explicit choices survive saving/replacing documents |
| `AutoDetectLanguage` | Default true; explicit language/highlighter assignment disables detection; set true to re-enable filename detection |
| `Palette` / `ShowLineNumbers` / `Font` | Per-control visual settings |
| `ShowFloatingToolbar`, `ToolbarCollapsed`, `ToolbarVerticalOffset` | Per-control toolbar placement/visibility |
| `ThemeName`, `SetEditorFont`, `ZoomFont` | Built-in theme and bounded font controls |
| `HighlightCurrentLine`, `ShowWhitespace`, `TabSize` | Rendering settings |
| `AutoIndent`, `InsertSpacesForTab` | Keyboard Enter/Tab behavior |
| `FocusFloatingToolbar`, `ShowEditorSettings` | Host-accessible settings UI |
| `CapturePreferences`, `ApplyPreferences`, `AppearanceChanged` | Settings persistence boundary controlled by host |
| `UseCommandMode` | Default true for compatibility; false gives normal Notepad-style typing and keeps insertion active after Esc |
| `ShowStatusBar` | Hide the embedded footer when the host supplies a status bar |
| `FindNext(backwards)` | Repeat the current/last literal query and case setting, even after Find closes |
| `ReadOnly` | Prevent user mutation; caret, selection and copying remain available |
| `ExitFocusTarget` | Optional host WinForms control that receives focus after four Esc presses |
| `ReleaseFocusOnExit` | Default true; set false if the host alone manages transfer |
| `ExitRequested` | Per-editor four-Esc event; set `e.Handled = true` after custom focus transfer |
| `HostCommandRequested` | Save/open/new/close/quit/tab/help requests delegated to host |
| `EditorStateChanged` / `DocumentChanged` | Refresh host menus, titles and status |
| `EnsureCaretVisible()` | Scroll the viewport to the model caret |
| `ShowFind(replace)` | Open modeless literal find/replace window |

Keep one independently editable `TextDocument` and `EditorSession` per tab. Deliberately sharing a document is possible but changes made by another session invalidate undo journals; it is not a collaborative editing model. Every syntax cache belongs to its control. Dispose an editor or its tab page when removing it. Do not keep disposed controls in host event subscriptions.

`new TextDocument(initialText)` starts clean. To represent prefilled text that must trigger an unsaved prompt, start with an empty document and insert it through the session, or call `MarkModified()` on the document (also works for an empty unsaved draft). `MarkSaved()` changes the dirty savepoint without performing disk I/O.

## Focus return and input routing

```csharp
editor.ExitFocusTarget = toolbarButton;
// No event handler is needed for the normal WinForms transfer.

editor.ExitRequested += (_, e) =>
{
    // Override only when the host requires a different destination.
    searchTextBox.Focus();
    e.Handled = true;
};
```

The control captures Esc in `ProcessCmdKey` before a form's normal CancelButton processing. The repeat bit in the Windows key message prevents autorepeat from advancing the four-press sequence. It captures Tab for editing; the documented four-Esc gesture transfers focus out of the editor. Ctrl+Tab is reserved for the workspace's document tabs. Ordinary Alt menu access remains available.

If you override the form's `PreProcessMessage`, install global message filters, or use application-wide keyboard hooks, preserve delivery to the focused editor. When calling the core directly, pass `isRepeat: true` for repeated key-down events and call `ResetEscapeSequence()` for focus, pointer or tab changes. `ExitRequested` is a request to the host, never `Environment.Exit` or `Form.Close` inside the reusable library.

## Tabbed workspace

```csharp
var workspace = new LikeEditTabControl { Dock = DockStyle.Fill };
workspace.ExitFocusTarget = hostButton;
Controls.Add(workspace);

var cs = workspace.NewDocument("public class App {}\n", "App.cs");
cs.Language = SyntaxLanguage.CSharp;
workspace.OpenFile(@"C:\Projects\Example\settings.json");
```

`NewDocument`, `AddDocument`, `AddEditor`, `OpenFile`, `ActivateEditor`, `NextTab`, `CloseEditor`, `CloseActiveDocument`, and `ShowBufferPicker` are available. `AddEditor` transfers ownership of an unparented control to the workspace. Passing an already hosted editor throws. `Editors` exposes a read-only list; `ActiveEditor` may be null when all tabs are closed.

`EditorAdded` and `EditorRemoved` notify the host when the workspace takes or releases ownership. The removal event runs before disposal; the workspace disposes the detached page even if a removal handler throws. Closing callbacks may close another tab; the target is resolved again afterward, and recursive closing of the same editor is rejected.

`CloseEditor` defaults to cancelling when the document is dirty. A host can save or explicitly choose discard:

```csharp
workspace.DocumentClosing += (_, e) =>
{
    if (e.Force || !e.Editor.Document.IsDirty) { e.Cancel = false; return; }
    var answer = MessageBox.Show(this, "Save changes?", "LikeEdit",
        MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
    if (answer == DialogResult.Cancel) { e.Cancel = true; return; }
    if (answer == DialogResult.No) { e.Cancel = false; return; }
    try
    {
        if (e.Editor.Document.FilePath is null)
        {
            using var dialog = new SaveFileDialog { Filter = "All files|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK) { e.Cancel = true; return; }
            e.Editor.SaveFile(dialog.FileName);
        }
        else e.Editor.SaveFile();
        e.Cancel = false;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
    {
        MessageBox.Show(this, ex.Message, "Save failed");
        e.Cancel = true;
    }
};
```

The provided LikeEdit Notepad application implements the complete save/open/shutdown workflow, including Save As, force commands, external-change errors and cancellation. For application shutdown, check all dirty tabs before disposing the host; disposing a form is not an automatic save operation.

## Delegated host commands

For one editor, subscribe to `HostCommandRequested`. For the workspace subscribe to its `HostCommandRequested`, whose event args include `Editor`, `Request` and `Handled`. Set `Handled = true` when the host performs the action; otherwise the workspace handles New, NextBuffer, PreviousBuffer, Buffers and Close with its conservative dirty-close default.

| Request | Host responsibility |
|---|---|
| Save / SaveAs | Choose a filename when needed; save; display any error |
| Open | Open a supplied argument or show a file dialog |
| Quit | Decide whether all documents can close; honor force only deliberately |
| SaveAndQuit | Save successfully first, then consider quit; keep the session alive on cancellation/failure |
| Help | Show the host's keyboard reference |
| Close | Workspace performs normal close event; host can intercept |
| ToggleLineNumbers | Single control handles the local setting directly |

## WPF host

The WinForms control can be placed in WPF using `WindowsFormsHost`. Enable both `<UseWPF>true</UseWPF>` and `<UseWindowsForms>true</UseWindowsForms>` in a Windows-targeted host project, and reference the same library.

```xml
<Window x:Class="MyApp.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:wfi="clr-namespace:System.Windows.Forms.Integration;assembly=WindowsFormsIntegration">
  <DockPanel>
    <Button x:Name="HostButton" DockPanel.Dock="Top" Content="Host application" />
    <wfi:WindowsFormsHost x:Name="EditorHost" />
  </DockPanel>
</Window>
```

```csharp
public MainWindow()
{
    InitializeComponent();
    var workspace = new LikeEdit.WinForms.LikeEditTabControl();
    EditorHost.Child = workspace;
    workspace.ExitRequested += (_, e) =>
    {
        HostButton.Focus();
        System.Windows.Input.Keyboard.Focus(HostButton);
        e.Handled = true;
    };
    var editor = workspace.NewDocument("class Demo {}\n", "Demo.cs");
    editor.Language = LikeEdit.Syntax.SyntaxLanguage.CSharp;
    Closed += (_, _) => workspace.Dispose();
}
```

The WPF sample documents interop; it is not a separately executed WPF qualification test. WPF host sizing, DPI, focus and native-window interop need verification in your application. Microsoft reference: https://learn.microsoft.com/dotnet/desktop/wpf/advanced/walkthrough-hosting-a-windows-forms-control-in-wpf

## Custom themes and syntax

Assign `EditorPalette.Dark`, `EditorPalette.Light`, or a palette created with a record `with` expression. Colors belong to the control and can differ across tabs.

```csharp
editor.Palette = EditorPalette.Dark with
{
    Keyword = Color.FromArgb(170, 150, 240),
    Caret = Color.FromArgb(90, 190, 230)
};
```

For custom grammars implement `ISyntaxHighlighter.HighlightLine`, carry state in `LexicalState`, and return ordered nonoverlapping UTF-16 token spans. Assign the implementation to `editor.Highlighter`. The cache validates token bounds and invalidates on edits. See `SYNTAX.md` for a complete small implementation.


## Persist settings explicitly

The standalone control does not write settings or recovery files by itself. Choose your application's own location and handle exceptions in the host:

```csharp
string settingsPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "MyApplication", "editor-settings.json");
var loaded = EditorPreferencesStore.Load(settingsPath);
EditorPreferenceSet preferences = loaded.Settings;
editor.ApplyPreferences(preferences.ForDocument(editor.Document.FilePath));
editor.AppearanceChanged += (_, _) =>
{
    // A real application should debounce these writes, as the application does.
    if (!loaded.CanWrite) return; // preserve unknown/corrupt existing formats
    preferences = preferences with { Defaults = editor.CapturePreferences() };
    EditorPreferencesStore.Save(settingsPath, preferences);
};
```

If `loaded.Warning` is non-null, surface it to the user. Do not overwrite a newer/unknown settings format silently. `CapturePreferences()` serializes built-in appearance choices; a host's custom palette colors and custom highlighter implementation must be retained by that host. Applying a `Custom` theme marker does not reconstruct arbitrary palette colors.

A `RecoveryJournal` can be used independently by applications that want draft recovery. Its contract and safe transfer sequence are documented in `PERSISTENCE.md`. The supplied LikeEdit Notepad application demonstrates a two-second timer, per-process ownership, corrupt-file preservation and explicit save/discard cleanup. A simple editor embedded in another application does not inherit the application's disk-writing policy.

See `FloatingToolbar.md` for complete appearance API examples. GUI appearance and focus behavior still need the native Windows acceptance described in `WINDOWS_QA.md`.

## New standard-hosting and encoding APIs

LikeEdit Notepad sets `UseCommandMode = false` and `ShowStatusBar = false` on each editor as it is added. It enables `LikeEditTabControl.ShowTabCloseButtons`; the reusable workspace default remains false. Close glyphs, middle-click and header Close use the existing cancellable `DocumentClosing` contract.

For explicit decoding, load the model first and pass it to the control:

```csharp
var document = TextDocument.Load(path, TextFileFormat.Utf16LeNoBom);
editor.SetDocument(document);
editor.UseCommandMode = false;
```

`TextDocument.FileFormat` stores the encoding and BOM policy. `TextFileFormat.All` lists the eleven supported choices. Normal `Load(path)` recognizes BOMs and otherwise uses strict UTF-8. Setting `FileFormat` marks the document dirty without destroying text undo history; save with `SaveFile` after the host has completed its filename/overwrite workflow. Strict encoding errors are returned to the caller. See `TEXT-ENCODINGS.md`.

`EditorSession.HasSearchHistory` and `RepeatLastSearch(backwards)` let hosts repeat a literal query independently of modeless dialog lifetime.
