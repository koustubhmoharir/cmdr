# mdedit

A terminal viewer and editor for Markdown and AsciiDoc files. This guide describes Markdown; [AsciiDoc](#asciidoc) says what
differs there. It shows the file rendered: headings, lists, quotes, tables, code blocks
and links look as they will read. A file opens in read mode, where the text cannot change (see Read mode). `e` makes the
rendered text editable, and Alt+E shows the source (edit mode), in the same tab with the same undo history. You move a
cursor through the rendered text, select, search and copy, and you edit the text or the source. Ctrl+S saves the file, and
Quitting, and closing a tab, ask about unsaved changes first (see Saving).

Runs on Linux and Windows. It is one of termex's editors; see the main [README](../README.md#install) for the .NET 10
SDK and the Terminal.Gui submodule.

```sh
termex path/to/notes.md
termex path/to/notes.adoc
termex --as md path/to/notes.txt
```

mdedit has no executable of its own. `./publish.ps1` publishes termex, which hosts it (see the README).

## Usage

```sh
termex <file>
termex --as md <file>
termex --as adoc <file>
```

termex opens a Markdown file in read mode (see Read mode). A path that does not exist asks to create it (see New files).
termex keeps the list of recently used files for all its editors (see [termex](termex.md)).

## Screen

```
install.md                                     All  8 lines
1 ▾ Install

3   Run the installer, then open a new terminal.

5 ▾ Linux
6   • Install with the package manager
7   • Add the binary to your PATH

Install › Linux
Alt+E Source  Alt+R Read  ^S Save  ^F Find  ^C Copy  Alt+Z Fold  ^O Browse  ^Q Quit
```

- **Mode and position** (the right part of the message line): ` [view]` in read mode, nothing in the editable view, and
  ` [edit]` in edit mode, then the scroll position (`Top`, `Bot`, `All` or a percentage; `line:col` of the caret in edit
  mode) and the number of lines of the document. The count includes the empty line after a final line break, as the
  line numbers do. The tab shows ` *` while the text differs from the file as it was read.
- **Line numbers** (on at the start): the source line of each row, in a dim column at the left. In view mode a row shows
  the number of the source line its text starts on, and only on the row where that line's display starts, so a wrapped
  paragraph's later rows, blank rows between blocks and table borders have none. The row with the caret has a bright yellow bar (`▌`) in the blank column after the numbers, or beside the fold marks when the numbers are hidden. Alt+L hides or shows them in both modes,
  for the rest of the session (the files opened later in other tabs included).
- **Message line**: the path of the headings above the top line, on a darker band and starting with `§`. A message (such as
  `Copied text`) replaces it for a few seconds or until the next key.
- The last line lists the main keys of the mode: read mode has its own (see Read mode), and so has edit mode (see Edit mode).

## Read mode

A file opens in read mode: the rendered text, read-only, with ` [view]` on the message line. Typing and every other key that would
change the text is refused with `Read-only: e to edit` on the message line, and nothing changes. Searching, copying,
folding, following links, the outline, Go to line and the command palette work as they do in the editable view. The
editable view is what the other sections call view mode; this section and the mode names say where read mode differs.

`e` leaves read mode for the editable view, at the same place. Alt+E goes from read mode to edit mode, and Alt+R returns
to read mode from either of the others.

In read mode the letters, digits, punctuation and Space are commands, the bare keys below, and so are a few Ctrl letters.
They are the same commands as the modifier keys in the other tables, and the palette (Ctrl+F1) lists them with their keys.

| Key | Command (its modifier key) |
|---|---|
| h, j, k, l | Left, down, up, right (the arrow keys) |
| H, J, K, L | Select left, down, up, right (Shift with the arrow keys) |
| w, b | Next / previous word (Ctrl+Right / Ctrl+Left) |
| W, B | Select to the next / previous word (Ctrl+Shift+Right / Ctrl+Shift+Left) |
| Ctrl+J, Ctrl+K | Scroll down / up a row without moving the caret (Ctrl+Down / Ctrl+Up), as long as the caret stays on screen. A terminal sends Ctrl+J as a line feed, which mdedit cannot tell from Ctrl+Enter, so in read mode Ctrl+Enter scrolls too: Enter follows a link |
| Space | Page down (PgDn). Shift+Space is not page up: a terminal sends it as a space, so use PgUp |
| g, G | Document start / end (Ctrl+Home / Ctrl+End) |
| `/` | Find (Ctrl+F). `n` and `N` find the next and the previous match (F3 and Shift+F3) |
| `:` | Go to line (Ctrl+G) |
| c, C | Copy text (Ctrl+C), or copy Markdown (Alt+C) |
| z | Fold or unfold the section or code block at the caret (Alt+Z) |
| 0 | Fold every section and code block, or unfold them all (Alt+0) |
| 1 to 6 | Show the headings down to that level (Alt+1 to Alt+6) |
| o | Outline (Alt+O) |
| Ctrl+H, Ctrl+L | Back and forward (Alt+Left and Alt+Right). Backspace and Ctrl+Backspace also go back: a terminal sends Ctrl+H as a backspace |
| Enter | Follow the link under the caret (Ctrl+Enter in the editable view). Nothing happens off a link |
| `<`, `>` | Scroll the table at the caret left or right, in a table only |
| e | Leave read mode for the editable view |

The Ctrl and Alt keys of the rendered view keep working in read mode, as listed in the Keys table: Ctrl+F, Ctrl+G, Ctrl+S,
Ctrl+Q, Ctrl+O, Ctrl+C, Alt+C, Alt+E, Alt+R, Ctrl+F1, Shift+F1, Alt+Z, Alt+0 to Alt+6, Alt+O, Alt+L, Alt+Left, Alt+Right,
Tab and Shift+Tab (between links, or cells in a table), and the movement keys (Ctrl+Enter scrolls, see Ctrl+J above). Copying a selection works.

These are refused with `Read-only: e to edit`: a typed character, Enter, Delete, Ctrl+V, a terminal paste,
Ctrl+X, Ctrl+Z and Ctrl+Y, F2 and the table edits (moving a row or a column). The right-click menu has no Cut, Paste or
table items.

A plain click on a link follows it, as Ctrl+click does in the editable view. A click elsewhere places the caret.

Each file opens in read mode, whatever mode the other tabs are in: the mode is not carried over to the next file. A new or
large file opens in edit mode.

## Keys

The keys of the rendered view. Read mode adds the bare keys and refuses the edits (see Read mode).

| Key | |
|---|---|
| Up/Down, Left/Right | Move the caret through the rendered text. The caret is a bar before a character. Right from a paragraph's last character goes to the end of the paragraph, after that character, and Right again to the next paragraph; Left goes back the same way |
| Ctrl+Left/Right | The start of the previous / next word. Punctuation counts as a word of its own and spaces are skipped; the caret also stops at the end of a paragraph |
| Home/End | First cell of the line / last cell of the line. On the last line of a paragraph, End goes to the end of the paragraph, after its last character |
| PgUp/PgDn | Page up / down, with the caret |
| Ctrl+Up/Down | Scroll one row up / down, leaving the caret and the selection where they are. Nothing scrolls when the caret would leave the screen |
| Ctrl+Home/End | First cell of the document / the end of the last paragraph |
| Ctrl+G | Go to a line (see Go to line) |
| Ctrl+B, Ctrl+I | Bold, italic (see Bold and italic) |
| Ctrl+' | Write inline code (see Inline code) |
| Alt+L | Hide or show the line numbers, in both modes |
| Ctrl+F1 | Open the command palette, in both modes (see Command palette) |
| Shift+F1 | Not taken by the editor, so termex opens the tab's file path menu, in both modes: `Copy name`, `Copy relative path` (relative to the outermost git repository holding the file, or to the current directory when the file is inside it; left out when that is the name) and `Copy full path` (absolute, with `/`). Typing filters the items by their labels. Enter copies the chosen path (to the terminal and the clipboard) and says `Copied …`; Esc closes. The palette's `File path` entry sends the same key |
| Shift with a movement key | Extend the selection. The selection is the text from where the movement started up to the caret, not including the character the caret is before: Shift+Right three times selects three characters |
| Ctrl+F | Find in the rendered text. Enter goes to the first match after the cursor; Esc closes the bar |
| F3 / Shift+F3 | Next / previous match, wrapping at the ends with a message |
| Ctrl+C / Alt+C | Copy the selection as plain text, or the block under the cursor when nothing is selected; Alt+C copies it as Markdown. The text also goes to the application clipboard when there is one, so Ctrl+V pastes it back |
| Ctrl+X | Cut the selection: copy it as Markdown, then delete it, as one undo step. With no selection, says so (see Editing in the view) |
| Ctrl+V | Paste the application clipboard's text as Markdown source, at the caret or over the selection. Says so when there is no clipboard here, or it holds no text |
| Terminal paste | The text that the terminal pastes (bracketed paste) is inserted as Markdown source, as Ctrl+V inserts the clipboard's. In edit mode the editor takes it |
| Alt+Z | Fold or unfold the section or code block under the caret (see Folding) |
| Alt+1–Alt+6 / Alt+0 | Show the headings down to that level, folding the deeper sections; Alt+0 folds every section and code block, or unfolds them all when one is folded |
| Letters, digits, punctuation, Space | Type the character at the caret (see Editing in the view). In read mode they are the bare keys of Read mode instead, and nothing is typed |
| Enter | Split the block at the caret, or start a new block below or above it, or replace the selection (see Editing in the view). In a table cell, Enter moves the caret down a row, or adds a row below the last one |
| Shift+Enter | Insert a hard line break in prose with no selection |
| Tab, Shift+Tab | Indent or outdent a list item or a line of fenced code. In a table, move between cells |
| F2 | In a table cell, open the cell's field (see Tables) |
| Backspace / Delete | Delete the character before / after the caret, or the selection; at a block's start / end they join or unwrap blocks (see Editing in the view) |
| Ctrl+Backspace or Ctrl+W / Ctrl+Delete | Delete the word before / after the caret, or the selection. Each word is one undo step |
| Ctrl+Enter | Follow the link under the caret (see Links). Ctrl+J does the same |
| Shift+F10 | Open the menu at the cursor |
| Alt+E | Edit mode, with the caret on the source character under the view's caret (see Edit mode). From read mode too. Ctrl+T does nothing |
| Ctrl+R | Switch to source and replace the next match or all matches of the current search |
| Alt+R | Read mode: the rendered view, read-only (see Read mode) |
| Ctrl+S | Save the file (see Saving) |
| Ctrl+Z / Ctrl+Y | Undo / redo the source, in the editable view and in edit mode (see Edit mode). Refused in read mode |
| Esc | Close the search bar |
| Ctrl+O | Toggle the temporary browser above the editor |
| Alt+Left / Alt+Right | Back / forward between the places of the tabs: the file, the caret and the top line (see Links). In a table in the editable view, Alt+Left and Alt+Right move the column instead |
| Alt+O | Open the outline of the headings (see Outline) |
| Ctrl+Q | Quit |

Any movement without Shift clears the selection. Copying writes the text to the clipboard through the terminal (OSC 52),
so the terminal must allow it. A copy over 1,000,000 bytes is not written, and the message says so.

Ctrl+V and Ctrl+X use the application clipboard. On Windows, macOS and WSL it is the system clipboard; on Linux it is the
`xclip` clipboard when `xclip` is installed. Without xclip, the application keeps its own clipboard: Ctrl+V pastes what this
session copied or cut, and text copied in another program comes in through the terminal's paste. When the clipboard cannot
be read, Ctrl+V says that the clipboard is not available here.

## Mouse

| Action | |
|---|---|
| Wheel | Scroll three lines; the cursor stays where it is |
| Shift+wheel, or the horizontal wheel | Over a table, scroll it by eight columns (see Tables); elsewhere, the wheel |
| Click on a table's `◂` / `▸` | Scroll the table by eight columns toward that side; the caret stays where it is |
| Click on a `▾` / `▸` glyph, or on a `… n lines` summary | Fold or unfold that section or code block; a click on the heading's text places the caret as usual |
| Click | Place the caret before the character under the mouse, and clear the selection. A click past the text of a paragraph's last line puts the caret at its end |
| Click on a link, in read mode | Follows the link (see Links). In the editable view the click only places the caret |
| Drag | Select from the press to the caret under the mouse; the selection stops before that character. Above or below the view, the text scrolls one line for each move |
| Double-click | Select the word under the mouse, from its first character to its last (nothing on a space) |
| Right-click | Open the menu: Copy text, Copy Markdown, Cut (when there is a selection), Paste (when the clipboard holds text), and Fold or Unfold, Unfold all inside, and Fold section, for the section or code block at the mouse and the section around the caret (when there are any). Type to filter, then choose with the mouse, or with the arrow keys and Enter |

A right-click inside the selection keeps it; outside, it moves the cursor there, as a click does. Click outside the menu
to dismiss it without activating what is underneath, or click **X** or press **Esc**.

## Tables

A table wider than the window scrolls sideways on its own: the rest of the document stays where it is. Its first columns
show, and a dim `▸` in the last column says that more follows to the right (a `◂` in the first column says so for the left).
Each table keeps its own offset, so scrolling one table does not move another.

- Shift+wheel, or the horizontal wheel, scrolls the table under the mouse by eight columns.
- A click on a `◂` or `▸` scrolls the table by eight columns toward that side.
- Moving the caret into a column that is out of view scrolls the table by the least it takes to show the caret's cell.
- Tab and Shift+Tab in view mode move the caret to the next or previous cell, without opening a field. After the last cell,
  Tab goes on to the next link, as it does outside a table.
- A click or a drag on a scrolled table selects the cells that are drawn under the mouse.

The container of a table in a quote or a list stays in place while the table scrolls. A table that fits has no offset.
Code blocks do not scroll: a long line in a code block wraps.

### Editing a table

In view mode, F2 with the caret in a cell opens a field over the cell, with the cell's source
text (an escaped `\|` shows as `|`). Enter writes the cell, Esc cancels, and Tab or Shift+Tab writes it and opens the next or
previous cell: the next row's first cell after the last column, and the previous row's last cell before the first. After the
last cell, Tab writes the cell and closes the field. A write is one undo step (Ctrl+Z), and the caret goes to the cell.

- Enter in a cell moves the caret to the same column of the next row. On the last row it adds a row below and moves there,
  as one undo step. Typing, Backspace and Delete change a cell's text directly, without a field (see Editing in the view).
- Alt+Up and Alt+Down move the caret's row up and down; Alt+Left and Alt+Right move its column left and right. The caret
  moves with the row or column. Outside a table Alt+Left is still Back (see Links).
- Alt+T opens the table menu at the caret, and the right-click menu over a table has the same items: Edit cell, Insert row
  above and below, Duplicate row, Delete row, Move row up and down, Insert column left and right, Delete column, Move column left and right, and Align column left, centre, right or none. An item that cannot be
  done is still shown; choosing it shows why.
- An aligned table (every line's pipes at the same columns) is written aligned again after an edit. Any other table has
  only the cells and lines that change written.
- Some changes are refused, with a message, and nothing changes: deleting or duplicating the header row, moving the header
  row or a row onto it, moving a row or column past either end, deleting the last column, and a cell whose text would split
  the row (a line break, or a backslash before a `|`). A refused write in the field keeps the field open with its text.

Edit mode has none of these keys: its source is edited directly.

## Reading width and wrapping

Use **Reading width** in the command palette (Ctrl+F1) to choose 80, 100, 120 or
Unlimited. The default is 100 columns. The setting lasts for this session and
applies to all Markdown tabs. Paragraphs, lists, quotes and headings wrap at this
width or the available space, whichever is smaller. Tables use the full width.

Alt+W toggles wrapping for code blocks, source editors and file previews together.
With wrapping on, code blocks wrap at the reading width. With it off, they use the
full viewport and scroll horizontally like wide tables. Prose still wraps.

## Code

Fenced code blocks are coloured by token: keywords, strings, numbers, comments, types, function names, operators and
so on. The language comes from the first word of the fence's info string, case-insensitively, and the aliases are:

| Language | Info strings |
|---|---|
| C# | `csharp`, `cs`, `c#` |
| Go | `go`, `golang` |
| Python | `python`, `py` |
| TypeScript | `typescript`, `ts`, `tsx` |
| JavaScript | `javascript`, `js`, `jsx`, `mjs`, `cjs` |
| HTML | `html`, `htm` |
| CSS | `css` |
| XML | `xml`, `xaml`, `csproj`, `svg` |
| JSON | `json`, `jsonc`, `json5` |
| Shell | `shell`, `sh`, `bash`, `zsh` |
| PowerShell | `powershell`, `ps1`, `pwsh` |

Other languages are coloured when the highlighter has a grammar for their name; a block with an unknown language is shown
plain. Colouring uses the TextMate grammars of the Terminal.Gui fork, which need the native Oniguruma library
(`onigwrap`) that ships with the application: without it, all code is shown plain. The code keeps its colours when a
line wraps.

## AsciiDoc

`.adoc`, `.asciidoc` and `.asc` files are shown rendered as Markdown files are, with the same keys for moving, searching,
copying, folding, links and the outline. The differences:

- **Editing** works in the rendered view. Press **e** to edit, Alt+E to toggle source and Alt+R to read.
  Alt+C copies AsciiDoc source. Ctrl+B and Ctrl+I change the selection or set the style for new text.
  Type `*bold*`, `_italic_` or `[.red]#late#` directly. Ctrl+Z restores the literal markup before undoing the final keystroke.
- **Alt+B** opens the text colour menu. Each name previews its foreground and background. Choose **No color**
  to clear the colour. The innermost recognised colour takes precedence. Other roles remain in the file.
- **Enter** splits a paragraph or continues a list. Shift+Enter adds a hard break. Use Tab and Shift+Tab to
  change the level of bullet and ordered items or the indentation of a listing. An empty item is written as `* {empty}`,
  since AsciiDoc does not read a marker alone as an item, and a heading left without text as `== {empty}`. The text you type
  replaces the `{empty}`; an item saved empty keeps it. The caret does not stop on a task box or on the delimiter lines of a listing or table. When an edit needs a choice
  about markup, use **Edit block source** in the palette. Ctrl+Enter applies the change and Esc discards it.
- **Generated text** such as an attribute value or the title of a cross-reference moves and deletes as one
  unit. On a reference, use the palette to edit its expression, convert it to text, or visit a local attribute
  definition. Included file contents are read-only. Use **Open included file** to edit the original.
- **Selections and structure.** Deleting a selection that reaches a delimiter line of a listing, quote or table does nothing unless
  it covers the whole block, which is then removed. A list or heading marker goes only when its text joins the text before it.
- **Description lists.** Enter inside the text of `term:: text` adds a paragraph to the entry. At its end it starts a paragraph
  after the entry.
- **Table editing** takes one line of text in a cell, also from a paste. It supports typing, F2 for cell source, Tab to navigate and Enter to move down or append a row.
  Alt+T offers table commands. Complex tables open their local source for editing.
- **What is shown** follows the rules of [Asciidoctor](https://asciidoctor.org): sections, paragraphs, nested, ordered,
  callout and description lists, listing, literal, example, sidebar, quote and open blocks, admonitions, tables, images (as
  their text), inline formatting, attributes and cross references. The text is shown as it is written, so quotes, dashes
  and `(C)` are not replaced by symbols, and superscripts and subscripts keep their marks.
- **Not evaluated:** both branches of `ifdef` and `ifndef` are shown, with the directives as dim lines, as are comments
  and attribute entries. Formulas (`stem:`) are shown as written.
- **Includes:** an `include::` of an AsciiDoc file is shown as a link to it, with the `label` attribute, or the first
  value in its brackets, as its text; inside a listing the directive itself is the link. The content of any other file is shown in place: inside a listing as part of it, elsewhere
  as a code block. `tag` and `lines` are not applied. A file that cannot be read, is not text or is over 1 MB leaves the
  directive as written. A search that matches included text goes to the include line, and copying a selection that has
  the line copies the included text. On Windows, a file on a network share is read only when the document is on the same
  share. A change to an included file shows after the next change of the document or when it is opened again.
- **Links:** `<<id>>` and `xref:` go to the id or the section, in this file or in another.
- **Tables:** a cell that holds blocks (style `a`) shows their text in one cell. The further copies of a repeated cell (`3*|`)
  are only shown: the caret passes over them, and a search finds the text once.
- A table of more than 200,000 cells is shown as its source.

## Edit mode

In Markdown and AsciiDoc source, headings, emphasis, links and code carry their formatting. Delimiters are dimmed.
Fenced code can use the language's token colors. Very large documents use the simpler line highlighter.

Alt+E switches to edit mode: the source text in an editor, with the caret on the source character under the view's caret.
A selection in the view is the selection in the editor, and it comes back the same way. The editor is a plain text box with
the usual keys: typing, the arrows and Shift+arrows, Home and End, Tab inserts a tab, and Enter and paste write the file's
own line ending (a CRLF file gets CRLF).

| Key | |
|---|---|
| Alt+E | Back to view mode. The view is rendered again when the text changed. The caret goes to the rendered character of the source caret; when the caret is on markup that is not shown (`**`, `# `), the next visible character. |
| Alt+W | Word wrap on / off (on at the start) |
| Alt+R | Enter Read mode. In the search field, Alt+R toggles regular expressions |
| Ctrl+R | Replace the next match or all matches |
| Esc | Close an open search and stay in source mode |
| Ctrl+Up/Down | Scroll one row up / down, leaving the caret and the selection where they are, as in view mode |
| Ctrl+G, Alt+L | Go to a line; hide or show the line numbers (as in view mode) |
| Ctrl+B, Ctrl+I | Bold, italic (see Bold and italic) |
| Ctrl+' | Write inline code (see Inline code) |
| Alt+Z | Fold or unfold the section or code block at the caret |
| Alt+0 | Fold every section and code block, or unfold them all when one is folded (as in view mode) |
| Alt+O | Open the outline of the headings, to go to one (see Outline) |
| Ctrl+F1 | Open the command palette (see Command palette) |
| Shift+F1 | Open the file path menu (see the Keys table in view mode) |
| `/` | Types a slash (in view mode it opens the search) |
| Ctrl+Z / Ctrl+Y | Undo / redo the editor's history |
| Ctrl+F | Find in the source (the search bar, as in view mode). F3 / Shift+F3 go to the next / previous match, with the same wrap and no-match messages as view mode. Enter goes to the first match after the caret; the match is selected, with the caret at its start. Esc closes the bar, and the focus goes back to the editor |
| Ctrl+S | Save the file (see Saving) |
| Ctrl+Q, Ctrl+O | As in view mode |

- **One history.** Undo and redo in view mode (Ctrl+Z / Ctrl+Y) undo the same history, and the view is rendered again. The
  caret goes to where the change was: where the removed text was, or after the restored text.
- **Mode and position.** ` [edit]` on the message line's right part, then the caret's `line:col` and the number of lines.
- **Line numbers.** The editor's own line-number column, beside its fold column. The caret's row has the same yellow bar (`▌`) after the numbers, before the fold column.
- **Search.** The matches are the source text, markup included: `**b` finds the start of bold text. They follow the edits while
  the bar is open, and every match is drawn in cyan with the active one in bright yellow. A move to a match that is off the
  screen shows its line in the middle of the rows. The search text carries over when the mode changes, and the active match
  does not: the bar closes when the mode changes, and Ctrl+F, F3 or Shift+F3 in the other mode searches again with the same text.
- **Hints.** View mode shows `Alt+E Source`, `Alt+R Read` and `^S Save` first. Edit mode shows `Alt+E View`, `Alt+R Read`, `^S Save`, `^F Find`, `Alt+W Wrap`, `Alt+Z Fold`, `Alt+O Outline`, `^G Go to line` and `Alt+L Lines`, as many as fit. `^F1 Commands` and `^Q Quit` stay at the right edge in both modes.
- **Folds and tables** keep their state through edits: a folded section stays folded where it moved when text is inserted
  above it, and a table keeps its scroll.
- **The caret's screen row** is not kept across Alt+E: the editor's scroll position cannot be set from outside, so the caret
  is kept on screen instead.
- **Large files.** A file over 2 MB on disk opens in edit mode, with `Large file: opened as text`. Alt+E to view mode asks
  `Render <n> MB?` (Render is the default) when the view has to be rendered: rendering the whole text takes time. Cancel
  stays in edit mode.

## Saving

Ctrl+S, in view mode or in edit mode, writes the text to the file in place, keeping its permissions and owner. Only the text
changes on disk: a CRLF file is written with CRLF, and a file that began with a byte order mark keeps it.

The tab shows ` *` while the text differs from the file as it was read or last saved. A new file is marked until its first
save.

If the file was changed by someone else since it was read or last saved, Ctrl+S asks whether to overwrite it, reload it, or
cancel. Overwrite is the default. Reload replaces the text with the file's text as one undo step, so Ctrl+Z goes back to the
text before the reload, and it writes nothing. Cancel saves nothing.

Ctrl+Q, and Ctrl+F4 for one tab, ask "Save changes to <name>?" with Save, Discard and Cancel when the
document has unsaved changes. Save is the default. A save that fails keeps the tab open, with the error on the message
line; Cancel keeps it open too, and Discard leaves it without saving.

## New files

Opening a path in termex that does not exist asks "Create <name>?" with Create and Cancel. Create opens an empty document in
edit mode. Nothing is written until the first Ctrl+S, which creates the file. The folder must exist; a save into a folder that
does not exist shows the error and writes nothing. 
Cancel exits without creating anything.

## Changes on disk while it is open

mdedit checks the file once a second, so a change made by another program shows up without a save. A change to a file with
no unsaved edits reloads it. The reload is an undo step: Ctrl+Z goes back to the text before it, and a message says the file
was reloaded (there is no message when there was nothing to undo). Only the lines that changed are replaced, so the caret,
the selection and the folds stay where their lines did not change, also when the change was in several places or only in
the line endings.

A change to a file with unsaved edits asks whether to reload it or keep your changes; the default is Keep mine. Reloading
keeps your edits as an undo step. Keep mine leaves your document as it is, and Ctrl+S then overwrites the file without
asking again. The document stays marked unsaved while it differs from the file on disk, even if you undo all your edits.

If the file is deleted or moved, mdedit asks whether to keep the document, which then becomes an unsaved new file that Ctrl+S
creates again, or to close it. Close discards unsaved changes and closes the file's tab.

The check waits while a dialog or the context menu is open, and is done as soon as they close. A file that cannot
be read is reported once on the message line, and not again until the file changes state.

## Editing in the view

Press **e** in read mode to edit formatted Markdown or AsciiDoc. You can change the text without switching to source.

At the edge of a formatted phrase, **Left** and **Right** step across the hidden markup. The cursor stays
in the same column for that step. A double underline marks the innermost phrase that will grow when you type.
Terminals without detected support use a single underline. For example,
move right through **bold** and stop just after the last letter. While the word is underlined, typing extends
the bold text. Press Right once more to type ordinary text there. Nested formatting has an additional stop.
Shift+Arrow, word movements and deletion work on visible text and skip these extra positions.

Spaces typed at the underlined end of a phrase stay active for the next word.
For example, type a space and then `two` at the underlined end of **one** to get **one two**.
Right leaves the phrase. If you save or switch modes while the spaces are still at the
end, they stay in the document outside the closing marks.

Some Markdown styles need a word boundary. If you type `a` directly after **Comment:**
with the underline off, the colon stays bold while you type. Moving away, saving or switching
modes leaves the colon outside the bold phrase so the Markdown remains valid as `**Comment**:a`.
Deleting the new text before leaving restores the original formatting.

You can type Markdown directly. Try `**hello**`, `*hello*`, backticks around code, or `#` followed by a
space at the beginning of a line. Completing the syntax applies the formatting. **Ctrl+Z** once restores
the literal characters, including the markers. **Ctrl+Y** reapplies the formatting. The source uses escapes
where needed so literal markers stay literal when the file is reopened.

- Backspace deletes the character before the caret, and Delete the one after it. A bold or italic span left with no text
  goes with its markers, and a link left with no text goes with its destination.
- A selection inside one block, such as a paragraph or a heading, is replaced by what is typed, or deleted by Backspace or Delete.
- A selection across blocks is replaced by what is typed, or deleted by Backspace or Delete; Enter over it splits the block
  where the selection began. The blocks that the selection covers whole go, and the first and last blocks keep the text
  outside it and are joined into the first block's kind, as Backspace at a block's start joins them. A selection that starts
  or ends in a code block or a table, without covering it whole, is refused.
- Typing, Backspace and Delete in a table cell change the cell's text. An aligned table is written aligned again; any other
  table changes only the cell's line. Backspace at a cell's start and Delete at its end do nothing.
- Paste inserts Markdown source: the text is written as it is, not escaped, so a pasted `**x**` is bold. Its lines end with
  the document's line ending, and each line after the first takes the container of the block it lands in (a quote's bars,
  a list item's indent). A paste over a selection replaces it. The terminal's paste and Ctrl+V both paste this way (see
  Keys). A paste ends a typing run. Recognized single-line formatting has a separate undo step. In a table cell a paste takes one line, with any `|` escaped.
- Ctrl+X copies the selection as Markdown, through the clipboard as Ctrl+C does, and deletes it as one undo step, so Ctrl+Z
  brings it back. A cut that is refused copies nothing.
- **Enter** splits a paragraph or starts a new one. At the end of a paragraph the caret moves down two
  rows, leaving the usual space between paragraphs. Press Enter again to leave one more blank line.
  You can move away and return to an empty row with the arrow keys or a click. Typing there keeps the
  text on that row. Backspace immediately after Enter or Shift+Enter reverses it. Read mode collapses extra spacing.
  Inside bold, italic, code or coloured text both parts keep the format. Inside a link, Enter opens the local source editor.
- **Shift+Enter** inserts a hard line break in prose, moving down one row within the paragraph. In a list item or a quote
  the new line stays inside it. In a heading, which has no line breaks, Shift+Enter does what Enter does.
- Text that Enter or Shift+Enter moves to the start of a line stays text: `- two` or `# two` gets a backslash there in
  Markdown, and an invisible `{empty}` in AsciiDoc where it needs one.
- Enter in a list continues the numbering and starts new tasks unchecked. Enter on a new empty item
  ends the list. In a code block, Enter writes a line break. In a table it moves down a row or adds one.
- Backspace at a block's start makes a paragraph of a heading or a list item, moves a nested item a level out, or joins the
  block to the text before it (the two keep the previous block's kind). Deleting the last character of an item leaves the empty item. Delete at a block's end joins the text after it. A line
  break inside a paragraph (a hard break) is removed by Backspace at the start of the next line or by Delete at the end of
  the line, which joins the two lines.
- Spaces and new paragraphs are written to the document immediately. Moving the caret leaves them in the file.
- Ctrl+Z and Ctrl+Y undo and redo. Typed characters with no move between them are one undo step, so are consecutive
  Backspaces and consecutive Deletes, and a word with the space after it is one step. Each Enter is a step of its own, and
  so is a Backspace or Delete at the start or end of a line, since it joins or unwraps blocks.
- Unfold a folded heading or code block before editing it. Table cells take one line. Use F2 for the cell source.

### Editing a fragment

Choose **Edit block source** in the command palette to edit the current block or the blocks covered by
a selection. **Edit link** edits the link under the cursor, including its destination and title. The rest
of the document stays formatted. Ctrl+Enter applies the change as one undo step. Esc discards the fragment
edit. Saving applies the fragment first.

Some structural edits, such as splitting a link or joining blocks with incompatible containers, open this
local editor so you can make the change explicitly. For a change that includes a table or folded content,
open the relevant cell or unfold the section first. Alt+E still shows the full source.

## Bold and italic

Ctrl+B makes text bold and Ctrl+I italic, in the editable view and in edit mode, for Markdown and AsciiDoc. The palette has both too.

- **With a selection**, the selected text gets the format, or loses it when all of it has it already. It stays selected, so the other key can follow.
  Over several paragraphs, items or cells, each gets its own marks.
- **Without a selection in formatted prose**, the key toggles the style for typing. The status line shows
  the styles you turned on. Use the same key to turn a style off, or move the cursor to resume the style
  at its new position. In the source editor the key formats the word at the caret.
- **In edit mode, where there is no word**, the marks are written with the caret between them. The same key at the end of what you typed there goes
  behind the closing mark, and between empty marks it removes them.

The usual marks are written (`**` and `*` in Markdown, `*` and `_` in AsciiDoc), and others where those would not be read, as inside a word in
AsciiDoc. As with inline code the result is read back first. Not everything can be formatted: Markdown, for one, has no bold for only
the comma after a word. Then nothing is written and the message line says so.

A terminal without the kitty keyboard protocol sends Ctrl+I as Tab; use the palette there.

## Inline code

Ctrl+' (or "Inline code…" in the palette) writes inline code, with whatever markup the text needs to show exactly as you
typed it. It works in the editable view and in edit mode, for Markdown and AsciiDoc:

- **With a selection**, the selected text becomes inline code.
- **With the caret in inline code**, a field opens with the text the code shows, without its markup. Enter writes the changed text back.
  A code that holds a tab is not opened there, as the field cannot hold one; change it in the source.
- **Anywhere else**, the field opens empty, and Enter inserts the code at the caret. Esc cancels.

Plain backticks are used when they are enough. Otherwise, in Markdown the code gets longer runs of backticks (``` ``a`b`` ```), and in AsciiDoc
a passthrough inside the backticks (`` `+{name}+` `` or `` `$$a+b$$` ``) or, where no passthrough fits, character references
such as `&#43;` for the characters that need it. In a table a `|` is escaped. The result is read back before it is written: when
it would show something else, or change the text around it, nothing is written and the message line says why.

The key needs a terminal that sends Ctrl+' as a key of its own, such as Windows Terminal, kitty, WezTerm or Ghostty. In others,
use the palette.

## Folding

Sections (a heading and everything up to the next heading of the same or a higher level) and code blocks fold. A folded
heading shows `▸` and `… n lines`, the number of source lines hidden; a folded code block shows its language and the
number of its code lines. Unfolded headings show `▾`. The glyphs sit in a two-column gutter at the left edge, so the text starts in the third
column.

| Key | |
|---|---|
| Alt+Z | Fold or unfold the section or code block whose heading or header line the caret is on. Elsewhere, the innermost section (or code block) around the caret. A caret inside what folds moves to the heading |
| Alt+1–Alt+6 | Fold every section whose heading is deeper than the digit and unfold the others, so that the headings down to that level show. Code blocks keep their state |
| Alt+0 | Fold every section and code block when none is folded; unfold everything when one is folded. In edit mode it does the same to the editor's folds |

The right-click menu also has Unfold all inside, which unfolds the unit at the mouse and every unit inside it, and Fold section,
which folds the innermost section around the caret.

Folding keeps the caret's row on the screen when the fold is above it. Search unfolds what hides a match before it selects
the match, and the search still finds text in folded content. Folds stay when the window is resized.

**Edit mode.** The editor shows the same folds, in a fold gutter of its own: a folded section shows its heading line with
`▸` and `… n lines`, and a folded code block its fence line. Alt+Z folds or unfolds the section or code block at the caret,
and a click on a `▾` or `▸` in the gutter does the same. Folds made in either mode carry over to the
other. Typing keeps a fold while its heading or fence line keeps its start, as in view
mode. The editor's folds are brought up to date a moment after a change that is not only letters (a space, a marker, a
line break), and before the view is shown again.

With the mouse, a click on a `▾` or `▸` glyph, or on a `… n lines` summary, folds or unfolds that unit, and the right-click
menu has Fold or Unfold for the unit at the mouse.

## Links

In the rendered view (read mode and the editable view) the links of the document are the places the caret goes to with Tab. The message line shows the URL of the link
under the caret in place of the heading path, with an arrow in front.

| Key | |
|---|---|
| Tab / Shift+Tab | The caret goes to the next / previous link, in the order of the text. Links that a fold hides are skipped. Past the last link, Tab wraps to the first one with a message, and Shift+Tab past the first wraps to the last. A document with no link says so. In a table, Tab moves to the next cell instead (see Tables) |
| Ctrl+Enter | Follow the link under the caret (see below). Terminals that send Ctrl+Enter as a line feed also follow it with Ctrl+J. Enter edits the text instead (see Editing in the view) |
| Alt+Left | Go back to the previous place, in this tab or another (see Back and forward) |
| Alt+Right | Go forward again (see Back and forward) |

| Mouse | |
|---|---|
| Ctrl+click on a link | Follow the link. The caret goes to the clicked link. A plain click on a link only places the caret, except in read mode, where it follows the link too (see Read mode) |

A link goes where its destination says:

- **`#heading`**: the heading in this file. The section that hides the heading is unfolded, the caret goes to the heading, and
  the heading becomes the top line. A heading that does not exist is reported on the message line.
- **A relative path to a file** (`other.md`, `../notes/todo.md#plan`): termex opens the file in a tab, at the heading
  of the fragment when there is one. The tab that was left keeps its unsaved changes, and if the file cannot be opened the
  current tab stays. The path is resolved against the folder of the current file.
- **Any other URL** (`https:`, `mailto:`, …): copied to the clipboard, through the terminal as Copy does, and the message says
  what was copied. mdedit opens nothing itself. A link with no destination says "Empty link".

**Back and forward.** Each move to another place remembers the place it left: the file's tab, the caret and the top line.
Alt+Left goes back to the last of them and selects its tab, with the caret and the top line where they were. The place
left goes on a forward list, and Alt+Right goes to the last of those, as Alt+Left does in reverse. A followed link clears
the forward list, since it starts a new path. A place whose tab has been closed is skipped.

## Command palette

Ctrl+F1, in either mode, opens the command palette: every command of the mode, with its key at the right, under a filter
field. A click on `^F1 Commands` at the right of the hints row opens it too. In view mode the list follows the caret: Follow
link on a link; in a table cell the cell and table commands, which take the place of Next / Previous link and Back.

| Key | |
|---|---|
| Typing | Filters the list: a command stays when every word typed occurs in its name or its key, ignoring case |
| Up / Down, PgUp / PgDn, Home / End | Move the selection in the list |
| Enter, or a double-click | Run the selected command, as its key would |
| Esc, Ctrl+F1 or click X beside the filter | Close the palette |

Some terminals take Ctrl+F1 for themselves (macOS uses it for keyboard access unless that shortcut is turned off); the hint
can always be clicked. Opened from the search field, it lists the commands of the content the search acts on, and runs the chosen one there; Esc gives the focus back to the field.

## Outline

Alt+O, in either mode, opens the outline: a list of the headings of the document, with a filter field
above it. Each heading is indented by two spaces for each level below the first, so a level-2 heading sits under the level-1
heading before it. The list starts on the heading of the section the caret is in.

| Key | |
|---|---|
| Typing | Filters the list: a heading stays when its text contains what was typed, ignoring case. The indent stays. The list selects the first heading that is left |
| Up / Down, PgUp / PgDn, Home / End | Move the selection in the list, while the filter field has the focus |
| Enter | Go to the selected heading (nothing happens when the filter leaves none) |
| Esc | Close the outline and stay where the caret was |

| Mouse | |
|---|---|
| Click on a heading | Select it. A double-click goes to it, as Enter does |

- **In view mode**, the heading goes to the top of the view and the caret is on it, as a `#heading` link does: the section
  that hides the heading is unfolded first.
- **In edit mode**, the caret goes to the start of the heading's line, and the folds that hide the heading are unfolded.
  The outline is that of the text as it is now, including the changes not yet rendered.
- **No headings**: a document with no heading says "No headings" on the message line, and no list opens.

## Go to line

Ctrl+G, in either mode, opens `Go to line` with the caret's line in its field, selected, so typing replaces it. The range of
lines is shown above the field. Enter goes to the line; a number past either end goes to the first or last line. Text that
is not a number says `Type a line number` and keeps the dialog open. Esc closes it and nothing moves.

- **In view mode** the caret goes to the first rendered character of the line, unfolding the section that hides it. A line
  with no rendered text (a blank line, a code block's closing fence) goes to the next rendered character.
- **In edit mode** the caret goes to the start of the line, and the folds that hide it are unfolded.
