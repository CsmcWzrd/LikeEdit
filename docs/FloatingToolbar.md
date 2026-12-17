# Tiny floating toolbar

Each `LikeEditControl` includes its own small appearance toolbar inside the right edge of the editor. It is an owned child control, so it stays with its document tab and disappears when that tab is hidden or disposed. It does not create a separate floating application window or install a global keyboard hook.

## Size, position, and visibility

The toolbar is **36 logical pixels wide at 96 DPI**. Its normal height is 160 logical pixels; collapsed mode is 36 pixels high. Dimensions and placement scale with the control's DPI. The toolbar sits inside the text viewport, before the vertical scrollbar, with an eight-pixel logical inset.

Drag the small grip at the top vertically to move it along the right edge. Its displayed position is clamped to the available viewport. The preferred vertical position is retained separately, so resizing the host can temporarily clamp the toolbar without losing the requested position. **Reset toolbar position** returns it to the default offset.

The collapse button leaves only the settings button visible. The toolbar also uses this compact layout automatically when the editor is too short or narrow for the expanded form. Automatic compact layout does not change the explicit `ToolbarCollapsed` preference. If even the collapsed toolbar cannot fit, it is temporarily hidden and returns when space becomes available.

The toolbar overlays the text area rather than reserving a permanent side pane. Caret visibility calculations take its bounds into account and scroll horizontally when needed to keep the editing caret out from under it. Other text can still appear behind the overlay; move or collapse the toolbar when you want to inspect that region.

**Hide toolbar** removes it from the editor. Settings remain available through **Alt+F10**, the editor context menu's **Editor settings…** command, or `ShowEditorSettings()`. The settings menu then offers **Show toolbar** to restore it. A host may also set `ShowFloatingToolbar = true`.

## Buttons and settings

| Button | Action |
|---|---|
| Settings | Open settings for this editor |
| Half-circle theme button | Switch between Dark and Light appearance |
| `A+` | Increase the editor font by one point |
| `A−` | Decrease the editor font by one point |
| Collapse | Reduce the toolbar to its settings button |

The native settings menu is rebuilt from the editor's current state whenever it opens. Changes made through host code therefore appear in the menu as well as changes made through the toolbar.

| Setting | Available behavior |
|---|---|
| Theme | Dark, Light, System, High Contrast |
| Font | Native fixed-pitch font chooser, preset sizes, reset to Consolas 11 pt |
| Font size | Bounded to 6–40 points |
| Line numbers | Show or hide the gutter numbers |
| Highlight current line | Enable or disable the current-line background |
| Show spaces and tabs | Draw visible markers for ASCII spaces and tab positions; file contents remain unchanged |
| Tab size | Menu choices of 2, 4, or 8; the API supports the session's 1–32 range |
| Insert spaces for Tab | Insert spaces to the next tab stop when the user presses Tab |
| Automatic indentation | Use the session's automatic indentation for keyboard-created lines |
| Read-only | Prevent user text mutations while leaving navigation and copying available |
| Syntax language | Choose a built-in highlighter or detect the language from the filename |
| Toolbar layout | Expand/collapse, reset position, hide/show |

System appearance follows Windows colors. High Contrast uses the active Windows high-contrast palette when that mode is enabled, otherwise the supplied contrasting palette. Selected text uses the palette's separate `SelectionForeground`; System appearance uses the Windows highlight text color. The System palette prioritizes system text colors over distinct lexical colors.

## Focus and the four-Escape gesture

Press **Alt+F10** from the editor to focus the settings button. If the toolbar is hidden or cannot fit, the same shortcut opens the settings menu directly. Buttons provide accessible names and tooltips, and the toolbar exposes the toolbar accessibility role.

Use **Tab/Shift+Tab** or the arrow keys to move between toolbar buttons. **Enter** or **Space** activates the focused button. **Backspace** and **Delete** are consumed by the toolbar, so they do not remove text behind the focused settings controls. Other keys can continue to application-level handling; the editor's direct shortcut dispatcher does not run while a toolbar child owns focus. Hosts remain responsible for any form-wide shortcuts they install.

**Esc** from the toolbar returns focus to the editor. Esc dismissing the settings menu also returns to editing. These actions reset the editor's escape counter; they do not count toward the four-Escape gesture. Clicking a toolbar button, opening its menu, and changing preferences also reset the sequence.

After returning to the editor, four new consecutive Esc presses are still required for its `ExitRequested` event. The existing document, caret, selection, and undo history remain available. When a menu closes because the user clicks a different host control, the toolbar does not deliberately reclaim focus from that chosen control.

The complete Windows input behavior must be verified in the actual host, particularly if it installs message filters or overrides keyboard preprocessing. Native Windows execution is not implied by a successful cross-build.

## Per-editor isolation

Toolbar settings belong to one `LikeEditControl`. Changing a tab's theme, font, indentation, read-only mode, or selected language does not change its siblings. Each editor also keeps its own Escape sequence and syntax cache.

`SetDocument` preserves the control's editing preferences, including tab size, spaces-for-Tab, automatic indentation, and read-only mode, while replacing the document/session as documented by the main embedding guide. Setting a workspace-wide palette through `LikeEditTabControl.Palette` remains an explicit host operation that can apply the same palette to all of its editors.

## Public appearance API

The API is on `LikeEdit.WinForms.LikeEditControl` unless another type is named.

| Property | Default / purpose |
|---|---|
| `ShowFloatingToolbar` | `true`; requested toolbar visibility. Actual visibility may be temporarily reduced by the available space. |
| `ToolbarCollapsed` | `false`; explicitly request the one-button layout. |
| `ToolbarVerticalOffset` | `8`; preferred vertical offset in 96-DPI logical pixels. Display placement is clamped to the viewport. |
| `HighlightCurrentLine` | `true`; current-line background. |
| `ShowWhitespace` | `false`; draw spaces/tab markers without changing text. |
| `ShowLineNumbers` | `true`; line-number gutter. |
| `TabSize` | `4`; per-session tab width. |
| `InsertSpacesForTab` | `false`; retain literal-tab behavior by default. |
| `AutoIndent` | `false`; retain original LikeEdit keyboard behavior by default. |
| `ReadOnly` | `false`; user mutation guard. |
| `ThemeName` | `"Dark"`; accepts `Dark`, `Light`, `System`, `HighContrast`, or `Custom`, case-insensitively. |
| `Palette` | The actual `EditorPalette`, including custom host colors. |
| `Font` | Inherited WinForms font property; use a monospace font for the cell grid. |
| `Language` | Built-in `SyntaxLanguage`; assignment disables automatic detection. |
| `Highlighter` | Host-supplied `ISyntaxHighlighter`; assignment disables automatic detection. |
| `AutoDetectLanguage` | `true`; set true to restore filename-based detection. |
| `UsesCustomHighlighter` | Read-only indicator that a highlighter was supplied by the host. |

| Method or event | Purpose |
|---|---|
| `SetEditorFont(string family, float pointSize)` | Choose an editor font, clamping the point size to 6–40. The control manages its newly created font and does not dispose an externally supplied previous font. |
| `ZoomFont(float delta)` | Adjust the current font size within the same bounds. |
| `ShowEditorSettings()` | Open settings even when the toolbar is hidden or cannot fit. |
| `FocusFloatingToolbar()` | Focus its settings button, or open settings if the toolbar is hidden. |
| `CapturePreferences()` | Return a normalized `LikeEdit.Core.EditorPreferences` record. |
| `ApplyPreferences(EditorPreferences)` | Apply normalized settings while preserving document text, caret, selection, and undo history. |
| `AppearanceChanged` | Notify the host when appearance or user editing preferences change. A preference batch raises one notification after applying its settings. |

Use these methods on the control's owning UI thread. Setting properties directly on `EditorSession` does not automatically raise the control's appearance event; use the control's wrappers when a host relies on that notification for persistence.

### Custom palette and highlighter ownership

`ThemeName = "Custom"` preserves the current palette. Preference records store a theme name, not arbitrary palette color values, so a host must recreate its own custom palette when restoring a new control.

A preference record also does not serialize executable custom-highlighter objects. `ApplyPreferences` preserves an existing host-supplied highlighter when automatic detection remains disabled. Explicitly selecting a built-in language or enabling filename detection replaces that highlighter as requested. Saving a document does not discard an explicit highlighter choice.

## Embedding example

The following form creates two editors with different appearance settings. It references the delivered `LikeEdit.WinForms` project and is started from the host application's normal STA WinForms entry point.

```csharp
using System;
using System.Drawing;
using System.Windows.Forms;
using LikeEdit.Core;
using LikeEdit.WinForms;

public sealed class EditorHostForm : Form
{
    public EditorHostForm()
    {
        Text = "LikeEdit toolbar host";
        ClientSize = new Size(1100, 700);

        var hostButton = new Button
        {
            Dock = DockStyle.Top,
            Text = "Host application",
            Height = 32
        };
        var status = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 26,
            Text = "Use Alt+F10 for editor settings."
        };
        var workspace = new LikeEditTabControl
        {
            Dock = DockStyle.Fill,
            ExitFocusTarget = hostButton
        };
        Controls.Add(workspace);
        Controls.Add(status);
        Controls.Add(hostButton);

        var first = workspace.NewDocument(
            "class Example { }\n", "Example.cs");
        first.ApplyPreferences(new EditorPreferences
        {
            Theme = "Dark",
            FontFamily = "Consolas",
            FontSize = 12,
            AutoIndent = true,
            InsertSpacesForTab = true,
            TabSize = 4,
            AutoDetectLanguage = false,
            Language = "CSharp",
            ToolbarVisible = true,
            ToolbarVerticalOffset = 8
        });

        var second = workspace.NewDocument(
            "print('Independent appearance')\n", "Example.py");
        second.ApplyPreferences(first.CapturePreferences() with
        {
            Theme = "Light",
            FontSize = 11,
            Language = "Python",
            ToolbarCollapsed = true
        });

        first.AppearanceChanged += (_, _) =>
        {
            EditorPreferences current = first.CapturePreferences();
            status.Text = $"First editor: {current.Theme}, " +
                          $"{current.FontSize:0.#} pt, tabs {current.TabSize}";
        };
        workspace.ActivateEditor(first);
    }
}
```

Preferences captured in this example remain in memory. A host that persists them can use `EditorPreferencesStore` or its existing application settings service. Debounce disk writes while a user drags the toolbar or changes settings repeatedly; do not write document text to a preferences file. The complete demo handles persistence separately from the reusable control.

## Native acceptance and accessibility limits

The toolbar uses real WinForms buttons and menu items, accessible names/descriptions, a toolbar role, keyboard entry, system colors, and a fixed-pitch font dialog. These features do not establish full screen-reader conformance or replace native Windows testing. The editor does not claim a full UI Automation TextPattern implementation.

The supplied `ToolbarTests` cover layout, per-editor themes, font changes, collapse and resize, keyboard entry/Esc behavior, toolbar navigation/activation without document edits, preference round trips, custom highlighter retention, document replacement, host font ownership, and selection colors. They must execute on a Windows desktop to provide native GUI evidence. Cross-compilation confirms compilation only.

Before declaring the toolbar qualified in a host, execute the native suite and manually verify:

1. Placement, dragging, caret visibility, and collapse at 100%, 150%, and 200% scaling, including movement between monitors.
2. Keyboard entry, menu operation, and return to editing, followed by the independent four-Esc focus-return gesture.
3. Different settings in several tabs, including switching tabs while a menu is open.
4. High-contrast appearance and the target screen reader's treatment of buttons, menus, and editor text.
5. Any WPF `WindowsFormsHost`, custom message filter, or host keyboard preprocessing used by the application.

The current validation report is authoritative about which checks have actually executed.
