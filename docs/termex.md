# termex

termex is a terminal workspace for Markdown, AsciiDoc, scratchpads, configuration, delimited data and plain text. Documents
stay open in tabs, including unsaved changes and undo history, while you browse or work in another tab.
The editors have guides of their own: [mdedit](mdedit.md), [cfgedit](cfgedit.md)
and [csvedit](csvedit.md). cmdr and logvu configurations open in tabs too, see
[Commands and logs configs](#commands-and-logs-configs).

## Start

```sh
termex
termex folder/
termex --restore
termex --restore .
termex --restore folder/
termex README.md data.csv config.json
termex --as text file.json
termex --version
```

`--version` prints `termex` and the version, and exits. A plain launch starts a fresh workspace and does
not save or restore it. With no arguments it shows the browser in the current directory. A directory must be
the only operand. Files open in argument order and the first successful open is selected. Relative paths are
resolved against the launch directory. `--as` takes `text`, `md`, `adoc`, `pad`, `cfg`, `csv`, `cmdr` or `logvu`
and exactly one file. A missing file in an existing directory offers to create a document in memory. Save writes it to disk.

Use `--restore` to save and reopen the default workspace, independent of the current directory. Use
`--restore .` or `--restore folder/` for a separate workspace keyed by the normalized physical starting folder.
The folder must already exist. These forms do not accept files or `--as`. If another instance owns the same
workspace, termex reports the error on standard error and exits with a nonzero status.

By default `.md`, `.markdown`, `.mdown` and `.mkd` open in Markdown, `.adoc`, `.asciidoc` and `.asc` in AsciiDoc (a [scratchpad](#scratchpads) in its own editor), a cmdr or logvu configuration opens in its
tab (see below), recognized configuration file names open in cfgedit, and `.csv`, `.tsv` and `.tab` open in csvedit. A Markdown
document opens in read mode, as in mdedit: `e` makes the view editable. So does an AsciiDoc
document, whose view is always read-only: `e` shows its source.
Other files open as text. A file that more than one editor matches opens in the first of them, without a question.
Open with in the browser offers every editor, the default first; for a cmdr or logvu configuration that includes
cfgedit. A file already open is focused instead of opened again. Close it first to use a different editor.

## Workspace

Termex stores restorable workspaces in the SQLite database `workspaces.db` beside `settings.json` and `recent.json` (see
[settings locations](#columns-and-formats)). Each workspace has its own lock, so different workspaces can be
open together. The Alt+T menu shows the current workspace identity and reports save failures.

Each permanent browser pane keeps its folder, selected entry, scroll position, sort order and file type filter.
File tabs reopen in order with their chosen editors. Termex remembers the cursor and scroll position where
available, along with view choices such as folded regions, frozen CSV columns and the Markdown source or
rendered view. A text editor tab also keeps a language chosen for its file alone (see [Syntax language…](#text-editor)). Word wrap, reading width and text line numbers are shared within the workspace. The selected tab and last used permanent browser are remembered. Temporary browsers are not saved. Restore uses normal editor prompts and trust checks,
avoids duplicate file aliases and does not change recent files. Missing files are skipped, missing browser folders
fall back to the launch directory, and a missing selected tab falls back to a surviving document or browser.

Opening or closing a tab queues a background save immediately. Termex batches cursor and scroll changes for up
to five seconds and finishes saving on quit. After a crash, the last few changes may be missing. Closing a tab
removes its position from the workspace. Save your files as usual. The workspace does not store unsaved edits,
undo history, running actions, or temporary tabs such as the text of an archive entry and References.

| Key or gesture | Action |
|---|---|
| Ctrl+O | Toggle a temporary browser above the active document, or focus the list in a permanent browser (see [Browser](#browser)) |
| Ctrl+PgUp / Ctrl+PgDn | Previous / next tab |
| Click a tab | Select it |
| Middle-click a tab | Close that tab. The last browser tab stays open |
| Esc in the browser | Close the innermost state, then dismiss a temporary browser. An idle permanent browser stays open |
| Right-click a tab | Copy a path of its file, close it, close the other tabs, or close all |
| `Copy file path…` (Alt+T menu, palette, a document's context menu) | Copy a path of the active file, from a menu under its tab |
| Ctrl+F4 | Close the active tab. The last browser tab stays |
| Ctrl+S | Save the active document |
| Ctrl+P | Open the command palette |
| F10 | Open the item menu of a browser or archive tab, the menu of a preview, or the context menu of the text at the caret |
| Shift+F10 | Open the folder menu of a browser or archive tab |
| Alt+T or the `termex ▾` title on the tab row | Open the workspace menu and searchable tab list |
| Ctrl+Q | Quit |

The menu lists the browser and the open documents, then Open file, Find and recent files, the tab commands (including Copy file path), the terminal actions and Quit. The terminal actions are left out while a
browser tab or the temporary browser has the focus, since its folder menu has them. The copy items are `Copy name`, `Copy relative path` (to the repository, or the current directory) and `Copy full path`. A copy goes to the terminal and to the clipboard, and the last row says what was copied until the next key or click. Tab labels
show `*` for unsaved changes. Switching tabs keeps each document's state. Closing dirty documents asks
whether to save, discard or cancel. CSV formula columns exist only for the session, so closing or
reloading a grid with populated formulas warns even after a save. See [CSV formulas](csvedit-formulas.md).

A logvu config with an `envScript` asks before the script runs, unless its folder is trusted. Trust and run runs the
script and trusts the folder. Cancel does not open the config, and nothing is shown. The question and the trust are
described in the [trust section of logvu](logvu.md#trust).

The services and the running processes of the machine are in a separate application, [smgr](smgr.md).

## Browser

The first tab is the browser. It is labelled with its folder, such as `docs/`. It keeps its folder, cursor, marks and
history while you work in documents. Closing the last document selects the last used permanent browser. Shift+F6 opens more browser tabs, and the last one cannot be closed.

In a document, Ctrl+O toggles an independent temporary browser above the editor, starting at the current file. Find and recent files in the Alt+T menu opens it with the name find and recent files. F6 or a click moves focus between the browser and editor. Drag the divider to resize them. Its position is remembered for the current run. Opening a file or switching tabs dismisses the temporary browser. Esc closes the innermost state first, then dismisses it. Ctrl+T moves the same pane into a new leftmost permanent browser tab, keeping its history, search, preview and other state.

The temporary browser supports navigation, New file, New scratchpad and Open with. File management and browser splits are available in permanent browsers. The browser locator sits above the separator. Its status follows the path: the nearest Git branch or detached short commit ID in parentheses (also for a submodule), the count, and the file type filter's name as a block of colour. While the path is typed, or on a narrow row, the status is at the right edge.

| Key or gesture | Action |
|---|---|
| `^⇧L Servers (n)` (shown while servers run) or Ctrl+Shift+L | Open the language servers dialog. The key also works from an editor |
| Enter or double-click | Open the file, or enter the folder |
| Ctrl+Enter | Open with: choose the editor for the file under the cursor, from a menu beside its row. For a file the menu also has [Run command…](#run-a-program). On a link it also has Go to link target, which is all it has for a link to a folder |
| Right / Left or Alt+Up | Enter the folder / go up; on a file, Right shows its preview |
| Space, while a preview shows | Show or hide the cursor in the preview |
| Up / Down, PgUp, PgDn, Home, End, wheel | Scroll the preview; with the cursor, move it |
| Ctrl+F, F3, Shift+F3 | Find in the previewed text |
| Ctrl+G, in a preview | Go to a line of the text shown |
| Alt+Shift+F, in a preview of XML or JSON | Show it [formatted](#preview), or as it is again |
| Ctrl+C, while the cursor shows in a preview | Copy the selection |
| Enter, while a preview shows | Close the preview and open the file |
| Esc, while a preview shows | Close its find bar, then the preview |
| Alt+Left, Alt+Right | Back, forward |
| Letters, digits and symbols | Jump to the name that starts with them. The prefix stays until the cursor leaves the names that match it, and its characters are highlighted in every matching name. A character that no name takes is ignored. Case is ignored, a leading dot is part of the name, and `_` also matches a space |
| Backspace, while a prefix shows | Remove its last character, and go to the first match of the shorter prefix from where the prefix began, or where the cursor was last moved to within the matches |
| Ctrl+Down, Ctrl+Up, while a prefix shows | Go to the next or the previous match, wrapping round |
| Esc, while a prefix shows | Clear the prefix |
| Alt+D or Ctrl+L | Select the location for typing |
| Click a folder in the location row | Go directly to that folder |
| Click before the first folder, in the blank after the last one, or on the branch and the gap after it | Select the full path for editing |
| Click right of the status | Only the list takes the focus |
| Type a name, with no separator, in the location | List the pinned files and folders whose own name matches, with their full paths; the current folder's names are not listed. A completed pin replaces the typed text |
| Clear the location | List all the pins, by name |
| Type a path with a separator, such as `./`, in the location | List the names in the folder that the path names; `./` is the current folder |
| ↑ / ↓, PgUp / PgDn or wheel in the completion list | Highlight a matching name. A name matches when it has the typed letters in order: `stt` finds `Shared.Tui.Tests`. Either case matches, unless a capital is typed, which makes the match case-sensitive. The names that start with the text are first |
| Tab with suggestions | Complete the highlighted name, or the first match if none is highlighted. Each new list starts with no selection |
| Click a suggestion | Complete that name and keep editing |
| ↓ with the completion list closed | Show the list for the typed text again, with no name highlighted. When there is nothing to list, also with the text selected or the cursor not at its end, return to the file list if the text matches the current folder, ignoring a final directory separator, and otherwise keep editing |
| Tab with the completion list closed, or Shift+Tab | Submit an edited location like Enter. If only a final separator differs or the text is unchanged, move focus as usual |
| Enter in the location | Open the typed path. If a suggestion is highlighted, complete it first |
| Esc in the location | Dismiss the completion list and keep editing. With the list closed, restore the current folder and return to the file list |
| Ctrl+F | Find by name: the recent files, and with a text typed also the files in the folder and below (see [Find and recent files](#find-and-recent-files)) |
| Alt+F | Find in files: the text in the files in the folder and below (see Find in files below). Ctrl+F switches back to the name find |
| Left / Right, in the results | On a folder row: collapse it, or go to the row above it, and expand it, or go to its first row. On a file, Right shows its preview. Neither changes the folder |
| Right / Enter, in the results, on a line row | Right shows the file's preview at the match. Enter opens the file at the line |
| Enter, in the results, on a folder row or a folder | Search that folder again with the same words. The find stays open, and the status says `in` the folder |
| Alt+Left, Alt+Right, in the results | Search the folder searched before, or after, in this find |
| Letters, Backspace, Ctrl+Down and Ctrl+Up, in the results of Find in files | As in a folder's list: they jump between the file and folder rows |
| Ctrl+B, in the list or in the find by name | Pin or unpin the file or folder under the cursor (see [Find and recent files](#find-and-recent-files)) |
| Ctrl+Shift+B | Pin or unpin the folder shown, also from the location and the find fields |
| Ctrl+X, in the list of the find by name | Remove the file under the cursor from the recent files. The file itself is not changed |
| Alt+0, in both finds | Expand all the rows when any is collapsed, or else collapse all of them |
| Up, on the first row of the results | Go back to the find's field |
| Ctrl+D, in the results, on a folder row or a folder | Hide that folder, and what is below it, from the rest of this find |
| Space, Insert, Ctrl+click | Mark or unmark an entry |
| Shift with the arrow keys, PgUp, PgDn, Home, End or a click | Mark a range |
| Ctrl+A | Mark all |
| Ctrl+N | New file or folder, with File as the default. The browser creates an empty file on disk and selects it |
| Ctrl+Shift+N | The same prompt with Folder as the default. A terminal that cannot send Ctrl+Shift+N sends Ctrl+N: choose Folder in the prompt |
| Ctrl+R or F2 | Rename |
| Delete | Move the marked entries, or the one under the cursor, to the Trash (Recycle Bin on Windows), or delete them permanently |
| Shift+Delete | The same, with Delete permanently as the default |
| Alt+C / Alt+M | Copy / move them: to the other side of a split, or else to a folder you type |
| Alt+X | Extract the archive under the cursor (zip, 7z, rar, tar, tar.gz, tar.xz, tar.bz2, tar.zst) into a folder you choose. See Extract an archive |
| F6 | In a permanent browser, split it and go to the new side, or close the side you are in. In a temporary browser, move focus between browser and editor |
| Ctrl+T | Move the temporary browser into a new leftmost permanent browser tab |
| Shift+F6 | Open a new browser tab before the others, and go there |
| Tab, in a split's list | Go to the other side |
| F5 | Refresh |
| Click a column header | Sort by it, and again to reverse |
| Alt+S | Sort by: a menu of Name, Type, Size and Modified, with a dot at the column the list is sorted by. Choosing another column sorts by it, and choosing the current one reverses it. It does nothing during a search |
| Right-click the Name header | The sort menu, as Alt+S. Not during a name find, whose rows are not sorted |
| Alt+E, or a click on the count, the marks or the filter in the status of the top row | File types: a menu that limits the list to a kind of file (see below). A click on the branch edits the path instead |
| Right-click a Size, Modified or Mode header | The format of that column |
| Right-click a row, or F10 or the Menu key | Open the item menu (see [Menus and hints](#menus-and-hints)) |
| Right-click blank space, or Shift+F10 | Open the folder menu |
| Ctrl+P | Open the browser command palette |
| `Copy name`, `Copy relative path`, `Copy full path` (item menu, palette) | Copy a path of the entry under the cursor |
| Esc | Close the innermost browser state, then dismiss a temporary browser. An idle permanent browser stays open |

When entries are marked, commands act on the marked entries only. Marks end when you go to another folder or
start a search. A typed path may be
relative to the folder shown, or start with `~`. Deleting a link deletes only the link. Entries open in a tab,
and folders that contain one, cannot be renamed, moved, deleted or overwritten. On a narrow terminal the columns at the right are
left out. See [Workspace](#workspace) for the browser settings saved with `--restore`. Searches, marks and folder history
last for the current process. Recent files are stored separately for termex.

On Linux the list shows the mode and the owner of each entry. In the owner, the user and the group are coloured apart:
your own user and the groups you are in are in the normal colour, another user or group is orange, and root is red.
On Windows a Blocked column appears when a file in the folder is marked as downloaded from the internet. **Unblock**, in the item menu and
the palette when a marked entry, or the one under the cursor, is blocked, removes the mark from all the blocked ones at once, and from marked
files whose details are not read yet. Folders are left as they are, and a link's target is unblocked. It asks nothing, and a file it cannot
unblock, such as a read-only one, is named with the reason. The name column is as wide as the longest name on screen,
plus a margin, so the other columns stay where they are while the list scrolls.

**File types** (Alt+E, the folder menu, the palette, or a click on the count in the top row) limits the list to some files. Folders are
always shown. The menu opens under the count, with a dot at the current choice:

- All files, then the groups Scripts and programs, Source code, Projects, Text, Office and PDF, Data and configuration, Images, audio and
  video, Archives, and Logs and build output: the same kinds that colour the extensions;
- the extensions of the files in the folder, the most common first, as many as fit on the screen. A current filter by extensions that is not
  one of them is listed first;
- Other…, to type one or more extensions, separated by spaces, commas or semicolons, such as `cs xaml` or `*.cs, *.xaml`.

The number beside a choice is the number of files of the folder it would show, whatever the current filter, also during a find. The count
names the current filter. The filter stays when you go to another folder, applies to both finds, and a new tab or side takes it over. A
click on the count does nothing while a preview shows.

The extension of a file's name, the last dot and what follows it, is in the colour of its kind, so the kind shows without a
Type column: scripts and programs green, code and markup blue, project and solution files magenta, plain and marked-up text
white, documents pink, data and configuration teal, images, audio, video and fonts violet, archives tan, and build output,
logs and temporary files grey. An extension that no kind lists, and a name with no extension, are in the name's colour. Red is left for errors, and
orange for the characters a find matched.

The name of a symbolic link is underlined, in the list and in the finds. A broken link, whose target does not exist or whose
links loop, is underlined and red as well. The list does not show where a link points: its preview does, and **Go to link
target** in its menus goes there.

The current row has a faint blue band, bold text and a yellow arrow at its left: `►` when the list has the focus, and `>` when it has not, for
example while you type in the find field. A name on a bright block of its own colour is pinned (see [Find and recent files](#find-and-recent-files)),
and one on a darker block, with a `*` at the left, is marked. The rows of smgr's Services tab show the current one in the same way.

Some terminals send Ctrl+Enter as Enter. There, use the right-click menu's Open with… instead.

### Menus and hints

Each command has one main menu, chosen by what it acts on. A right click on blank space changes neither the cursor nor the marks.

**The item menu** (F10, the Menu key, or a right click on a row) has what acts on the entry under the cursor or on the marked ones:

- Open, which does what Enter does on the row (on a matching line of Find in files it opens the file at that line), Open with…, Preview
  for a file that can be previewed there, and Go to link target for a link;
- Copy…, Move… (Copy to other side and Move to other side in a split), Rename…, Extract… for an archive, Unblock for blocked files, and Delete;
- the three copy path items;
- Pin or Unpin, for the entry under the cursor;
- in a find, Remove from recent files, Show folder and Hide folder from the search, where they apply.

A temporary browser has only what it offers for entries: Open, Open with…, Preview, Go to link target, Copy into an archive, the copy path items, and Pin or Unpin. When there
is no entry, as in an empty folder, F10 shows a message that names Shift+F10. Delete permanently is not in the menu: use Shift+Delete or the palette.

**The folder menu** (Shift+F10, also from the location and the find fields, or a right click on blank space) has:

- New file…, New folder… and New scratchpad…;
- Go to folder…, Pin this folder or Unpin this folder, Find by name and Find in files;
- Sort by… (outside a search), File types…, Column formats… (a menu of Size…, Date… and Mode…) and Refresh;
- Split or Close this side, New browser tab (Move to tab in a temporary browser), and Other side to this folder;
- Open shell here and Run command…;
- in a find, Expand all, Collapse all, Search the previous folder and Search the next folder, where they apply. They follow Find in files, and
  the view, split and shell commands then share one group, so that the menu fits a terminal of 24 rows.

**A preview** has its own menu on F10, and on a right click in it, where the menu opens at the pointer and the selection stays: Open, Go to
link target (for a link), Copy (while the cursor shows), Find…, Go to line…, Find next, Find previous, Word wrap,
[Formatted or Original text](#preview) (for XML and JSON), [Syntax language…](#text-editor), Show or Hide cursor, the copy path items, Close and Refresh. It has no folder menu.

**Go to link target** shows the folder of the target in the same pane, with the cursor on the target. An open preview or find closes first,
and Back returns to where you were. When the target does not exist, it shows the nearest folder that does and says so. For links that loop
it says so and stays. A file type that hides the target is cleared in that pane.

**The palette** (Ctrl+P) lists every command, under the headings Item, Folder and View, including the ones that have only a key, such as Mark,
Back, Parent folder and the two menus. Typing filters the commands, and a heading with no match is hidden.

**The hints row** names actions at the left and, at the right, always the same keys: `F10 Item  ⇧F10 Folder  ^P Commands  Alt+T Tabs` (`F10 Menu`
for a preview, which has no folder hint). Delete, Enter, Esc and the arrows have no hints.

| What is shown | Left side |
| --- | --- |
| A folder | Alt+C Copy, Alt+M Move, ^R Rename, `^⇧L Servers (n)` while servers run, ^F Find, ^N New, Space Mark |
| A temporary browser | F6 Editor, ^T Move to tab, Alt+C Copy into an archive where it is offered, then ^F Find, ^N New and Space Mark |
| A preview | Space Cursor or Space Hide cursor, ^F Find, ^G Go to line, Alt+W Wrap, ^C Copy (with the cursor) |
| The find by name | ^B Pin and Alt+0 Fold; in its list also Space Mark and ^X Unlist |
| The field of Find in files | Alt+C Case, Alt+W Word, Alt+R Regex, Alt+I Ignored |
| The results of Find in files | ^D Hide, Alt+← → Scope, Alt+0 Fold |
| An archive tab | Alt+C Copy out, Alt+X Extract, ^S Save and ^Z Undo when they apply, ^F Find, Alt+S Sort |

On a narrow row hints are left out, in this order of what stays: ^P, F10, Shift+F10, then the left hints from the first, with Alt+T after ^F Find
and before ^N New (after the left hints where there is neither). The left side loses hints only from its end. In the field of Find in files,
in a temporary browser above an archive and while servers run, the toggles of the field, Alt+C Copy into or the servers, with the hints before
them, stay before Shift+F10.

### Several browser tabs

Shift+F6 opens a new browser tab at the left of all the tabs and goes there. It starts with the folder, cursor, sort and
file type of the side you were in, and with no find. So a find stays in its tab while you browse, or run another find, in
a new one. Each tab has its own sides, folders, finds and history.

- With more than one browser tab, a tab with a Find in files has its text in the label, such as `docs/ "parseLine"`, and
  tabs whose folders have the same name show the folder above too.
- Ctrl+F4, or Close in the tab's menu, closes a browser tab while there is another one. Close others, from a document,
  closes the other documents and all browser tabs but the first. From a browser tab, it closes every other tab. Close all
  leaves only the first browser tab. Closing a browser tab ends its find without a question.

### Find and recent files

Ctrl+F opens the find, with the focus in its `Find:` field. With nothing typed it lists the files opened lately. With a
text it lists the recent files that match, and below them, under a `Found in` row, the other matches in the folder and
below it. A file that is listed as recent is not listed again as found. Find and recent files in the Alt+T
menu, does the same from anywhere. From a document it opens the temporary browser with an empty find. In a permanent browser it opens the name find there.

| Key | In the field | In the list |
| --- | --- | --- |
| Enter | Open the file under the cursor | The same. On a folder: show it when nothing is typed, or else search in it |
| Down, Tab | Focus the current result without moving the cursor | Down moves the cursor |
| Letters and digits, Backspace | Type | Type in the field |
| Up | Stay in the field | Moves the cursor, and on the first row goes back to the field |
| Ctrl+B | Pin or unpin the file or folder under the cursor | The same |
| Ctrl+X | Cut the selected text | Remove the file under the cursor from the recent files |
| Alt+0 | Expand or collapse all the rows | The same |
| Esc | Clear the text, and when it is empty close the find | The same |

All other keys do the same as in a folder's list, on every row: Space marks, Delete moves to the Trash, Ctrl+R renames,
Right on a file shows its preview, and so on. The `Recent` and `Found in` rows are headers, in blue: they cannot be marked,
and no command changes their folders. The path row shows the full path of the row under the cursor. The status says
`Recent, 5 files`, or `3 recent, 128 found`. When a file is opened, a find with no text closes, and one with a text
stays for later.

**The recent files.** There is one list for the whole of termex, which keeps the last 100 files; a file that is opened
goes to its front. The files are shown in sections, relative to the folder of the document
that was shown, or to the browser's folder:

- `Recent in` that folder: the files under it.
- `Recent in` the repository's folder, when the folder is inside a git repository other than at its root: the files under
  the root.
- `Recent elsewhere`: every other file, with its path from the home folder (`~`) or from the top of the file system.

With nothing typed, each section is a tree. A folder with fewer than three files has no row: its files show under the
folder above it, with their path from there (for example `sub/b.md`). A folder whose only child is another folder is
merged with it into one row (for example `src/Termex`). Pinned files come first, then the others, most recent first. A
collapsed folder or section stays collapsed the next time the find opens, until termex closes.

- Ctrl+B pins a file or folder, and the name of a pinned file or folder is on a bright block of its own colour in every list of the browser, so that it
  stands out. The matching lines of Find in files and the headers have no block. Ctrl+B works in the find by name, and
  also in a folder's list and in Find in files, on the entry under the cursor, never on the marked ones. On a matching line it pins the line's file. Ctrl+Shift+B
  pins the folder shown, from anywhere in the browser but a preview. Outside the cursor's row in the find by name, a message says what was pinned or unpinned.
  A file that is pinned joins the recent files. The pins are saved with the list, and the location suggests them for a text with no separator:
  - A pinned file comes first in its folder, and the 100-file limit never drops it.
  - A pinned folder always has its row, even with no files, is never merged with another folder, and comes first among
    its siblings. With a text typed, the pins of folders do not change the order or add rows, but a found pinned folder
    is highlighted.
- Ctrl+X in the list, or Remove from recent files in the menu, removes a file from the list with its pin. The file itself
  is not changed. On any other row Ctrl+X does nothing.
- The list follows the files: a file renamed or moved in the browser keeps its place and its pin, and a deleted one
  leaves the list. A file that was removed outside termex is drawn faint, and the commands on it show an error.
- The menu of a folder, when a text is typed, and of a header has Show folder, which closes the find and shows the folder.

**Matching.** The words are separated by spaces, and each word must match the name of a file or folder: its letters must
occur in that name in the same order, with other characters between them, so `alp` finds `alpha.txt` and
`docs/alpha.txt`, and `dx` finds `dog-x.txt` but not `docs/x.txt`. The folders above an entry do not count, so every word
must match the same name: `docs x` does not find `docs/x.txt`. A folder whose name matches is found as well. A word with
an upper-case letter matches only that case. The files are
ranked as fzf ranks them: a match at the start of a word above one in the middle of a name. The best 1,000 found files
are kept; the status says `first 1,000` when there are more. The search starts when typing pauses (150 ms), not on every
keystroke.

On Windows, when Everything (voidtools) is installed and running, Find takes the names it searches from Everything's
index instead of walking the folder, and the status says `via Everything`. This applies when the folder is on a volume
that Everything indexes. A folder on a volume it does not index, such as a network share, is walked, and so is any
search while Everything is not running. The matches are the same either way, since the matching and the ranking are
termex's own. Two differences remain: a file that Everything has not indexed yet is not found by an index search, and a file deleted a
moment ago may still be listed until the index catches up. Where Everything cannot give a name's attributes, the name is
shown as a file that is not a link. An
index search takes at most 100,000 names, and the status says `first 100,000 candidates` when there were more.

With a text typed, every section lists its files by their score, best first. Three or more files in a row that are in one
folder, or below it, are grouped under a row for that folder, marked ▾ when it is open and ▸ when it is closed. The same
goes for the folders inside it, and a folder that holds only another one is merged with it, such as `src/Termex`. Fewer
than three in a row show their path, such as `src/Termex/BrowserHost.cs`. The grouping never changes the order, so a
folder can have more than one row, when better matches from elsewhere come between its files. Equal scores are ordered
pinned first and then most recent in the recent sections, and files before folders and then by path in `Found in`. A
folder whose own name matches is listed like a file. A path that is too long is cut in the middle of its folders, so that
the name shows. The matched characters are bold and in orange. Of a
path, only the last part is in the folder or file colour.

A folder row is an entry: marks, copy, move, rename and delete act on it as on any entry. Left and Right move through
the tree and never change the folder, and Alt+Up does nothing. Alt+0 expands every row when any is collapsed, or else
collapses them all, the sections too; the menu has Expand all and Collapse all. With a text typed, Enter on a folder narrows the find to
it: the same words are searched in that folder, only the recent files in it are listed, and the status says `in` the folder. Alt+Left and
Alt+Right go back and forward between the folders that this find has searched. Ctrl+D hides a folder from the
rest of the find, also from the recent files. Clearing the text ends the narrowing and shows the hidden folders again.

### Find in files

Alt+F finds text in the files below the folder. It is the other mode of the find: Ctrl+F and Alt+F switch between
the two, and the text typed in each is kept while the browser lives. The find area takes the two rows directly below
the path row, above the results, in place of the name row:
- `Text:` the text, with the toggles `Aa` (match the case), `Word` (whole words) and `.*` (a regular expression);
- `Files:` the globs of the files to include, `Not:` the globs to leave out, and `Ignored`, which includes the files
  that git ignores.

Alt+C, Alt+W, Alt+R and Alt+I flip the toggles while a field has the focus, and the bottom row then shows these keys. A
click flips a toggle too. Tab and
Shift+Tab move between the three fields. Typing and flipping a toggle do not search: Enter in a field runs the search
with the text, globs and toggles as they are, and the focus stays in the field. Down goes to the results, and Up on
their first row goes back to the field that had the focus last. An empty
text on Enter ends the search. Esc closes the area: the search ends and the text is cleared, and the globs and toggles
are kept for the next time.

The text is matched as the editors match it, one line at a time. `^` and `$` are the start and the end of a line, and
a match never spans two lines.

The globs are separated by commas, and use the `.gitignore` syntax. A glob without a `/` matches a name at any depth,
so `*.txt` finds the text files in every folder. A glob with a `/` is anchored to the folder searched, so `docs/*.md`
is the Markdown files directly in `docs`. A file is included when it matches one of the include globs, or when it is
in a folder that matches one. A file or folder that matches an exclude glob is left out.

The search covers the files below the folder, hidden files included. Inside a git repository it honours the ignore
files: the `.gitignore` files from the repository's root down, `.git/info/exclude`, and the global excludes file
(`core.excludesFile`, or else `$XDG_CONFIG_HOME/git/ignore`, or else `~/.config/git/ignore`). `Ignored` includes the
ignored files. The `.git` folder is never searched, and links are not followed. A binary file is skipped: one with a
NUL byte in its first 256 KB. A file that starts with a UTF-16 byte order mark is searched as text.

The results are the files with matches, in the order of their paths, grouped in folder rows as in the name find. A
file row shows its number of matching lines. Below it are its line rows, each with the line number and the text, the
matches in the find colours. A line row stands for its file in marks and file commands. Left collapses a file row,
and Right expands it. Alt+0 expands or collapses all the rows. Enter on a folder narrows the search to it, Alt+Left and Alt+Right go between the folders
searched, and Ctrl+D hides a folder, as in the name find. Typed characters jump between the file and folder rows, as in a folder's list. Enter on a file row opens the file.

Right on a line row shows the file's preview, and Enter opens the file, at the match: its line is in the middle of the
screen, or as near to it as the start or the end of the file allows, the find bar has the query, and the match is
highlighted. F3 and Shift+F3 go to the next and the previous match. The preview opens without the cursor; Space shows it at
the match, and Enter opens the file at the match. The text editor and Markdown open at the match; the other editors open
the file as Enter on a file row does. A match beyond the first 1 MB that the preview shows says so in the message line,
and the preview shows the end of the part instead.

The status says `N lines in M files`, then `in` the folder searched, and `searching…` while the search runs. An
invalid pattern is shown as `invalid pattern` in place of the counts. A regular expression that takes too long stops
the search, and the status says `pattern too slow`; the results then are not complete. The search keeps 10,000
matching lines. When there are more, it stops and the status says `first 10,000 lines`. A shown line is cut to 500
characters around its first match.

### Preview

Right on a file shows its text in place of the list, read-only, with line numbers, and word-wrapped to the width of the
pane. A line that wraps has its number on its first row only. While the cursor shows (Space), the number of the caret's row has a blue background. The path row becomes a header on the bar colours: the
file's full path, with its name in the file colour. The status
says `preview`, then the position (`Top`, `Bot`, `All` or a percentage, or the line and column with the cursor) and the
number of lines. Without the cursor the arrows scroll and Left closes the preview. Space shows the cursor, and Ctrl+C
copies a selection. Esc closes a find bar first, then the preview. Alt+D or Ctrl+L closes the preview and selects the path for editing. Enter closes the
preview and opens the file, as Enter in the list does. F5 reads the file again. A file that changed on disk is read again
when the browser is shown, and a file that is gone closes the preview.

A link shows the text of its target. The header names the target, then `←` and the link; the link is cut first, and left out
when there is no room for it. A link that cannot be previewed, because it is broken, points to something other than a regular
file, or cannot be read, still opens the preview, which says why in place of a text. A link is read again when its target changes,
when it points elsewhere, and, while the message shows, each time it is checked.

Only a regular file that is text can be previewed: UTF-8, or UTF-8 or UTF-16 with a byte order mark, and without NUL
characters. Other files that are not links are refused with the reason on the message line, as the text editor refuses them. A file larger
than 1 MB shows its first complete lines inside 1 MB, and its status says `first 1 MB`. A line over 4,000 characters is
shown in pieces of at most 4,000 characters, and the status counts the lines of the file. Ctrl+G goes to a line of the text shown in browser and reference previews, within the 1 MB preview limit. Devices and pipes are not read. The commands that change the list do not act while a preview shows.

**Formatted** (Alt+Shift+F, also in the preview's menu and palette as Formatted or Original text) shows XML and JSON indented by two spaces,
in browser, archive tab and reference previews. A file is XML or JSON by the language it is coloured with, so choosing XML with
**Syntax language…** makes it available for a file with another name. On other files the key says so. It stays on for the next files previewed
in the same pane or tab until it is turned off, and it is not saved. The file is not changed.

Only whitespace between tokens differs: values, escapes, comments, quotes and the order of attributes are as in the file.
JSON may have comments, trailing commas, single quotes, unquoted words and several values (JSON Lines). In XML, the content of an element
with text, a reference or CDATA in it, of an element with `xml:space="preserve"`, and of an element with only whitespace stays as it is.
Of a file over 1 MB, the part shown is formatted. A file that cannot be formatted, because a bracket or a tag does not match or something
is not closed, is shown as it is, and the message line says why, with the line and column in the file.

The status says `formatted`. Line numbers, the line count, Go to line, Find and copy then go by the formatted text. Turning it on or off
keeps the text at the top row, the cursor and an open find. A match from Find in files is selected at its place in the formatted text, and
Enter on a match opens the file at the match's line and column in the file.

### Columns and formats

The Size, Modified and Mode columns each have a format. Right-click the column's header, choose Column formats… in the
folder menu, or choose Size format…, Date format… or Mode format… in the palette. The current choice has a dot.

- Size: Automatic, which picks the unit that keeps the number under 1,024, or a fixed unit: B, KB, MB or GB.
- Modified: Automatic, one of the presets, or Custom…, which takes a .NET date format such as `dd.MM.yyyy HH:mm`.
  Each preset shows how 31 December of this year is written in it. A format that .NET does not know, or that has no
  date or time in it, is refused and asked again. A single hour is written with two digits, as `04:05 PM`, so that
  the times of a column line up, and a format saved with an older preset is still marked as that preset.
- Mode: text, as `- rw- r-- r--`, or numeric, as `644`.

With no locale (`LANG` and `LC_ALL` unset), Automatic dates are `yyyy-MM-dd HH:mm`. Otherwise they follow the
culture's short date and time. The Mode column colours each group of three letters by its read, write and execute
bits: none grey, read only blue, read and write yellow, read and execute light green, all three deep green, and the
groups without read in reds. The usual group has the colour of the name instead, so that the others stand out: `rwx` for a
folder, whose name is pale green, and `rw-` for a file, whose name is pale yellow. The special bits (setuid, setgid and
sticky) are magenta.

The Size column colours a size by its unit, whatever the format: bytes grey, KB cyan, MB violet, and GB or more pink.
The Modified column colours the date by its age: orange in the last 24 hours, yellow in the last 7 days, pale yellow in
the last 30 days, khaki in the last year, and grey when older. The time of day is teal. On the cursor's row the date is
not bold, so that it keeps its colour.

The choices are remembered in `settings.json`, beside `recent.json`: `%LOCALAPPDATA%\termex` on Windows, and
`$XDG_DATA_HOME/termex` or `~/.local/share/termex` on Linux. Settings that termex does not know are kept when it
saves, and a file that is not a settings object is left as it is. If the choice cannot be saved, it still applies
until termex closes, and the last row says so.

### Creating files and folders

Use Ctrl+N for a file or Ctrl+Shift+N for a folder. Enter a name or a path such as `src/components/Button.cs`.
You can use an absolute path, a path relative to the displayed folder, or `~` for your home folder.
The browser shows the parent folder and selects the new entry. Press Enter to open it.
If the parent folder changed, Alt+Left returns to the previous folder.

New, Copy and Move suggest existing folders as you type, matched as in the location. Tab or a click completes a folder. While suggestions
are open, Enter completes the highlighted folder or dismisses the list if nothing is highlighted. Press Enter
with the list closed to submit.

If a folder along the path is missing, click **Create intermediate directories** or press Alt+I.
The option starts unchecked for each operation. For example, when creating `src/components/Button.cs`,
checking it creates any missing `src` and `components` folders. New always refuses an existing final name.

### Copy, move and delete

With a split, Copy and Move ask for confirmation before sending the selected items to the other pane's folder.
Without a split, the destination starts with the current folder selected. Type an absolute path, a path relative to
the current folder, or a path starting with `~` for your home folder. **Create intermediate directories** (Alt+I)
also creates the destination folder itself if it is missing. The browser stays in the source folder.

Use ↑, ↓, PgUp, PgDn or the mouse wheel to highlight a folder. Tab completes the highlighted folder
or the first suggestion. Clicking a folder completes it too. You can then continue into its subfolders.

**Enter starts the copy or move only when the suggestion list is closed.** With the list open, Enter completes
the highlighted folder or dismisses the list if nothing is highlighted. Esc closes the list without changing
the path. With the list closed, Esc cancels the prompt.

Copy, move and delete run in the background, one at a time, so you can go on editing. The right end of the tab row shows the
progress on every tab. Click it, or use the Alt+T menu, to cancel. Quitting asks first, and then stops the work.

A copy into the same folder gets a new name, such as `notes (2).txt`. A link is copied as a link. Copies keep the
modified time and, on Linux, the permissions, but not the owner or extended attributes. A move to another file
system on Linux keeps the owner and group too, when the system allows it, and the ACLs and extended attributes.
setuid, setgid and sticky stay only when owner and group did, except sticky on a folder. A folder copied into a
setgid folder is setgid too, so new files in it still get the shared group. In a move to another file system on Linux, a
folder gets its group, permissions and ACLs before it is filled, and names of one file (hard links) that are moved
together stay one file; a copy makes each a file of its own. A cancelled or failed
move never loses a file: each is complete in the old place, the new place or both.

Delete moves the marked entries, or the one under the cursor, to the Trash. A folder goes there as one item. The
confirmation names what will go, and says which items cannot go to the Trash, such as an item on a drive with none.
It offers Move to Trash, Delete permanently and Cancel. Shift+Delete offers the same, with Delete permanently as the
default. It does not mention the Trash in its text, and leaves out Move to Trash when none of the items can go there. When the job ends, termex asks once about the items that could not go to the Trash: delete them
permanently, or leave them where they are. On Linux the Trash is the freedesktop.org one: `~/.local/share/Trash`, or
`.Trash-<uid>` at the top of another file system. A trash folder there that belongs to someone else, or that
others can write though they cannot write the folder it is in, is not used, and the warning names it.

### Extract an archive

Alt+X, or **Extract…** in the menus, unpacks the archive under the cursor. Archives are zip, 7z, rar, tar, tar.gz, tar.xz,
tar.bz2 and tar.zst files, and the short forms `.txz`, `.tbz2` and `.tzst`. termex decides by what the file contains, so a zip
with another name also works. The menus offer Extract only for an archive file.
Marks are not used: the one under the cursor is extracted. On a folder, Alt+X says that Extract needs an archive file.

A split rar, `name.part1.rar` … or `name.rar` with `name.r00`, `name.r01` …, is extracted from any of its parts: the others
are found by name in the same folder. A missing part is named, for example "part 3 is missing", and nothing is extracted.
A split 7z or zip (`name.7z.001`) is refused with a message that says so. An archive with a password is not supported: it is
refused, with the message that it is protected by a password, and nothing is extracted.

The dialog reads the archive first and says what it holds:

```
foo-1.2.zip contains directory: foo-1.2 with 214 items
Target location: [~/downloads                ]
[ ] Create intermediate directories (Alt+I)

Choose layout
(•) target/foo-1.2/<214 items>
( ) target/<214 items>
( ) target/[foo-1.2    ]/<214 items>
```

The layouts are: keep the top-level folder, put its contents straight into the target, or put everything into a new
folder whose name you can edit. An archive without a top-level folder offers only the last and the one that puts the
items straight into the target. A tar.gz, tar.xz, tar.bz2 or tar.zst must be read to its end, and so must a 7z or a rar that
holds links, so the layouts appear when the reading is done, and Extract waits for it. Tab moves between the target, the option, the layouts and the buttons. Up and Down choose a layout,
Enter extracts, and Esc closes the dialog, or first the list of suggestions.

Entries that are unsafe or not supported are left out, and the dialog says how many: a path that leaves the target, a link
that points outside the archive, a device or a name that the system does not allow. The rest is extracted. A damaged
archive, or a cancelled extraction, places nothing in the target. Extraction runs in the background like a copy, and the
result is moved into the target only when it is complete, so a conflict with an existing item is asked about as it is
for a move.

### Look into an archive and change it

Enter on an archive opens it in a tab of its own, with the browser's columns, colours, marks, sorting and find. The path starts at
the archive's name. Archives are found by their extension: `.zip`, `.7z`, `.rar`, `.tar`, and the compressed tars. For any other archive,
such as a `.jar` or a `.docx`, choose **Archive** under Open with. Nothing is unpacked beside the archive.

| Key | Action in the archive |
| --- | --- |
| Right | Preview the file |
| Enter | Open the folder, or the text file in a read-only tab. Copy other files out to open them |
| Alt+C | Copy the marked entries, or the one under the cursor, out of the archive |
| Alt+X | Extract the whole archive |
| Del | Delete the marked entries, or the one under the cursor |
| Ctrl+Z / Ctrl+Y | Undo / redo a change |
| Ctrl+S | Save the changes into the archive |
| F5 | Read the archive again |
| F10 or right-click a row | The item menu: Open (as Enter; Open read-only for a file), Preview, Copy out… and Delete |
| F10 or right-click in a preview | The preview's menu |
| Shift+F10 or right-click blank space | The folder menu: Extract…, Undo, Redo, Save, Find, Sort by…, Column formats…, Refresh and Left-out entries… |
| Ctrl+P | The palette, with every command under Item, Folder and View |
| Ctrl+O | Show or close a directory browser above the archive. F6 changes sides |

**Copy out and add.** With the directory browser open, Alt+C copies to the other side: from the archive to the browser's folder at once, or
from the browser into the folder that the archive shows. Without it, Alt+C in the archive asks for a folder. Name conflicts of a copy out are
asked about as for any copy.

**Changes wait for the save.** Added, replaced and deleted entries are marked as such in a State column, in green, yellow and red, and the tab
shows `*`. Until Ctrl+S the archive on disk is as it was. An added file is read when you save, so keep it where it is until then. An added
file with the name of an existing one replaces it; a file never replaces a folder, or a folder a file. What cannot be added is listed with
its reason.

**Saving** writes a new archive, checks it, and then puts it in the place of the old one, so a failed or cancelled save leaves the old one.
In a folder that cannot be written the archive is written in place. If that fails part way, the archive is damaged; the error says so
and gives the path of the complete new archive, which is kept in a temporary folder of its own.
Entries that did not change are not compressed again, except in a tar.gz, which is one compressed stream. Undo ends at a save.
When another program changed the archive meanwhile, termex reads it again, keeps your changes and asks you to check them and save again.

Only zip, tar and tar.gz can be changed. For other archives, and for a zip or tar with an unusual layout, the status says `read-only`.
Entries that Extract would leave out are not listed; the status counts them, and **Left-out entries…** in the menus gives the reasons.

### Resolving name conflicts

Copy and Move check the names of the selected entries at the destination before transferring them. Rename
also asks what to do if the proposed name is taken. Cancel at this point leaves the entries alone.

For one file, choose **Overwrite**, **Rename existing** or **Rename new**. Rename existing moves the destination
entry aside so the incoming entry can take its name. Rename new changes the name used for the incoming entry
at the destination. With Copy, the original keeps its name.

For two folders, **Merge recursively** combines their contents. Files found only at the destination stay there.
Check **Overwrite conflicting files** to replace matching files throughout this merge. Otherwise, termex
transfers what it can and collects conflicts for review. A file cannot overwrite a folder or vice versa.

With several selected items, choose one rule for the conflicting names or review them individually. You can
merge folders and overwrite files, skip conflicting entries, or add a suffix to existing or incoming names.
Renaming or skipping a folder applies to the whole folder. A suffix goes before the final extension of a file,
so `_bkp` gives `report_bkp.xlsx`. Folders and names such as `.gitignore` get the suffix at the end.
Check the preview before applying. If a proposed name is taken, choose a different suffix. Termex never
adds numbers to make a conflict rename fit.

**A merge may already have transferred files by the time the review appears.** A move leaves unresolved
entries in their source folders. Names taken during the transfer come back for review. Apply a rule to the
remaining conflicts, review them in a tree, or skip them. Skipping or cancelling does not undo completed work.
Questions belong to the browser tab that started the job. Click the job status to return to a deferred question.
While a decision is pending the job still occupies the file operation slot.

In the review, checks select rows for an action. The action column shows what will actually happen.
Space or a click checks a row or a whole branch. With nothing checked, an action applies to the cursor row.

| Key | Action |
|---|---|
| Right / Left, Alt+0 | Expand or collapse a branch, or toggle all branches |
| Ctrl+A / Ctrl+Shift+A | Check matching entries / clear checks |
| Ctrl+F, U | Filter paths, or show only undecided conflicts |
| Enter | Review one conflict |
| O, M, S | Overwrite files, merge folders, or skip |
| R / Shift+R | Rename incoming / existing entries |
| Delete | Clear the decision |
| Ctrl+Enter | Apply decisions. During a merge you can apply some and review the rest later |

## Scratchpads

A scratchpad is a canvas of blocks (texts, bullet lists and grids) that you place where you like. It is kept in an
ordinary AsciiDoc file whose header has the attribute `:termex-scratchpad: 1`, so other tools can show it.

**New scratchpad…** in the palette of the browser (Ctrl+P) asks for a name; a name without an extension gets `.adoc`.
`termex --as pad notes.adoc` does the same for one file. A scratchpad opens in its editor by itself. An AsciiDoc file that
has the attribute but cannot be read as a scratchpad opens in the AsciiDoc editor, and the last row says which line
stands in the way.

### Keys by place

The cursor is on the empty canvas, on an edge of a block, on a block, on a list item or grid cell, or inside a text.
The last but one row shows the keys that matter where it is, and Ctrl+P lists every command there is at that place.

| Place | Keys |
|---|---|
| Canvas | Type or paste to start a text there. Alt+; opens a menu: Text, List, Grid. Tab and Shift+Tab go to the next and previous block |
| Edge | Shift+arrows move the edge (resize). Shift+Enter on a right or bottom edge fits the block to its content. Enter goes onto the block |
| Block | Enter goes in. Shift+arrows move the block. Delete removes it. Tab and Shift+Tab go to the next and previous block |
| Item | Enter edits. Alt+; adds an item below, Alt+Shift+; above. Delete removes. Alt+Up/Down move, Alt+Left/Right or Shift+Tab/Tab change the level. Esc goes out |
| Cell | Enter edits. A pasted block starts at the top left selected cell and adds the rows and columns it needs; a single value fills the selected cells. Alt+; adds a row below, Alt+Shift+; above. Ctrl+; adds a column right, Ctrl+Shift+; left. Delete clears. Alt+Delete removes the row, Ctrl+Delete the column. Ctrl+D copies the rows below them. Alt+arrows move the row or column. Tab goes to the next cell. Esc goes out |
| Inside a text | Esc goes out. Shift+Enter starts a new line. In an item, Enter adds an item; in a cell, Enter goes to the cell below, and Alt+; adds a row and Ctrl+; a column. Tab indents, changes the level or goes to the next cell |

Everywhere: arrows move (with Shift to select, with Ctrl to jump), Home, End, Ctrl+Home, Ctrl+End, PageUp and PageDown
travel, Ctrl+A selects all of the text, items or cells, Ctrl+C copies the text as shown and Alt+C its source, Ctrl+X and Ctrl+V cut and paste, F10 opens the context menu, Ctrl+Z and Ctrl+Y
undo and redo, F2 edits the caption of the block in a field on its top border (Enter writes it, Esc keeps the old one), and Alt+O lists the captions to go to one. The palette also has column width,
new column, remove row and column, header row and fit to content.

Ctrl+F finds text, F3 and Shift+F3 go to the next and previous match, and Ctrl+R replaces matches, with Replace next or Replace all, as in mdedit. A replacement keeps the markup around the text it replaces, such as bold, code, colour and link labels.

**Formatting.** Ctrl+B makes text bold, Ctrl+I italic, and Alt+B previews the eight text colors.
Choose No color to clear one. These keys affect the selection or set the style for the next characters.
On selected items or cells they format the entire contents. Ctrl+' makes the selection inline code, or with no selection asks
for the code, as in mdedit; the palette has it too. Ctrl+' needs a terminal that sends it as a key of its own.
Text stays formatted while editing. Left and Right cross hidden markup, and the active phrase is underlined. Alt+E toggles source for the current text, item or cell.
Colors are saved as AsciiDoc roles such as `[.red]#late#`.

On the canvas an arrow goes one cell, and faster while you hold it down. It stops at the edge of each block. In a terminal
that does not report held keys every arrow is fast, and Alt+arrow goes one cell.

### Mouse

- **Click** a block to be on it, and click it again to go in. Inside a list or grid, a click goes to the item or cell.
- **Double-click** to go into the text at that place, and inside a text to select a word. On the empty canvas it opens the
  menu of new blocks.
- **Drag** a block to move it, or its edge or corner to resize it. In a block that you are in, a drag selects items, cells
  or text. On the empty canvas it moves the view.
- **Right-click** for a menu of the commands at that place.
- **Wheel** moves the view, with Shift sideways.
- **Ctrl+click** on a link follows it (see Links).

### Links

Ctrl+Enter (or Ctrl+J) follows the link under the caret in a text. In an item or cell it follows the only link there, or
offers the links of the item or cell in a menu when there are several. A file link opens the file in its tab, and Alt+Left
in that file returns to the scratchpad where it was. A `#id`, `<<id>>` or `<<Caption>>` goes to the block, item or cell
that it names, in this scratchpad. A URL is copied. Follow link is in the palette and the context menu where it works.
The details are in [the scratchpad design](scratchpad-design.md#links).

### Search

Ctrl+F opens the search bar above the canvas, from anywhere in the scratchpad. It searches the shown text of the blocks, their
captions, items and cells, in the order of Tab. Enter goes to the first match after the cursor, F3 and Shift+F3 to the next and
previous one, and Esc closes the bar. The matches are highlighted, and the active one stands out. The details are in
[the scratchpad design](scratchpad-design.md#search).

### Saving

A scratchpad saves itself: every change is written at once, in the background. The tab is marked `*` only when a write
fails, when saving is paused, or when a write takes longer than two seconds. A failed write is tried again at the next
change and every five seconds, and the message row says why it failed. Ctrl+S tries again at once. Closing the tab and
quitting wait for a running write.

While the tab is shown, the file is checked once a second. A change from outside is taken over when all your changes are
written; Ctrl+Z brings back what was there before. Otherwise termex asks:

- **The file changed:** Keep mine overwrites it; Reload takes the file, and Ctrl+Z brings your changes back.
- **The file is no longer a scratchpad:** Open as AsciiDoc closes the tab and opens the file in that editor, and unsaved
  changes are lost; Keep mine overwrites the file.
- **The file was deleted or moved:** Keep writes it again; Close closes the tab.

Dismissing a question leaves saving paused and the tab marked; Ctrl+S asks again.

## Text editor

Ctrl+Up and Ctrl+Down scroll one visible row, keeping the caret and selection in place.
Scrolling stops when the caret would leave the screen. Alt+W toggles wrapping. It starts
on and is shared for the session across text tabs, Markdown source and rendered code
blocks, and browser and reference previews. In a search field Alt+W toggles Whole word.
With wrapping off, use Shift+Left and Shift+Right to scroll a preview without its cursor.

The text editor shows line numbers, with a blue background on the number of the caret's row, and supports selection, clipboard, undo and redo, and literal tabs. Ctrl+F opens search above the text,
F3 / Shift+F3 find the next / previous match, Ctrl+R replaces and Ctrl+G goes to a line. Alt+L shows or hides the line numbers, in every text tab until
termex closes. Ctrl+Z and Ctrl+Y undo and redo. F10 opens the context menu at the caret. Ctrl+P opens
the command palette, which lists these keys. The bottom rows show the key hints, and above them a message
line with the encoding, the newline convention, the caret's line and column, and the line count. The search
bar opens above the message line. Text files are limited to 16 MiB and must decode
as UTF-8 or BOM-marked UTF-8 / UTF-16 without NUL characters. New files use UTF-8 without a BOM.
Existing encoding, BOM and line endings are retained. Disk changes are checked on activation and save,
with choices to reload or keep your work.

Text is coloured by language: C#, C and C++, Go, Java, JavaScript, Python, PowerShell, VB, SQL, HTML, CSS, XML, JSON (with
comments, and JSON5), YAML, TOML, `.env`, shell scripts, Markdown and AsciiDoc. The language comes from the file name, or from the `#!` line
of a script without a known extension. Files over 2 MB (2,097,152 characters), or with a line over 20,000 characters, are
shown without colours.

**Syntax language…** chooses another language for a file, or Plain text. It is in the menu and palette of a preview, and in the palette
and context menu of the text editor. The list filters as you type and has a dot at the current choice; its first row, Automatic, names the
detected language and removes the choice. For a file with an extension inside a git repository, the choice applies to every file with that
extension in that repository (the nearest one, with links resolved) and is kept in `languages.json` beside `recent.json`. Any other file,
an entry of an archive among them, keeps its choice until termex closes. Open previews and editors of the file follow. The choice changes
colours only: language servers and folding go by the file name.

For editor-specific controls and format limits, see the linked editor guides above.

### Language services for source code

Open a C# (`.cs`), Go (`.go`) or TypeScript (`.ts`, `.tsx`, `.mts`, `.cts`) file
in Text. Press **Ctrl+P** and choose **Language server** to start a server, or run
a code command directly. Opening a file alone never installs or launches a server.
Project loading can execute code, including custom analyzers. Before the first launch,
termex asks you to trust the repository or, outside a repository, the project directory.
**Details** shows the full paths and command. Esc leaves the file editable.
Trust persists, covers subfolders and is [shared with logvu](logvu.md#trust).
In a trusted folder the server starts automatically unless a solution choice is needed.

Choose **Manage trusted folders** from the Alt+T menu or the language servers dialog
to add or remove a directory. Removing an approval stops servers in this workspace
that lose trust. A separate approval for a subfolder remains in effect.

| Key or palette command | Action |
| --- | --- |
| F12 | Jump to a definition. Choose from a filtered list if there are several. |
| Shift+F12 | Show references below the editor. The palette also offers references including the declaration and reopening the last list. |
| Ctrl+Shift+L | Manage all running language servers. |
| Alt+Left / Alt+Right | Go back / forward through jumps to open tabs. |
| Ctrl+Space | Complete at the caret. Once connected, typing an identifier or trigger character also requests suggestions. Use Up / Down, Page Up / Page Down or the wheel. Enter, Tab or a click applies a suggestion. Esc dismisses the list. |
| Alt+O | Open the outline at the current symbol. Filter by name or containing type, then press Enter to jump. |
| Alt+Z | Toggle the region at the caret. Clicking the marker beside a declaration also toggles it. |
| Alt+0 | Expand all folds if any are collapsed, otherwise collapse all. |
| Language server | Inspect, restart or stop the server, or choose a different absolute root directory for this tab. |

C#, Go and TypeScript have local brace folding before the language server starts.
The server can add regions such as comments and imports. A dim `{...}` beside a
declaration stands for its hidden body. Alt+L leaves the fold markers visible.

Completion symbols indicate the kind of suggestion. The border arrows indicate more suggestions.
When the server provides a signature or documentation, it appears beside the list or below it in a
narrow editor. If there is too little room, only the list appears. Tab indents when the list is closed.

Press F10 for the context menu at the caret, or right-click a symbol for **Go to definition** or **Find all references**.
The command uses the clicked position even when the caret is elsewhere.
If a terminal intercepts a shortcut, use the palette. Esc cancels a pending request.
An accepted completion and its same-file import edits undo together. Items requiring
snippets or commands, remote locations and decompiled virtual documents are unsupported.

#### Working with references

Results form a folder and file tree. Each match shows its line, column and source text.
Type to filter by path or source text. Use Up and Down to select, Left and Right
to collapse or expand, and Right on a match to preview it with its path and filename above the text. Left returns from preview.
Shift+Left and Shift+Right scroll long lines. Enter or a click jumps to the source.
Alt+0 folds or expands the tree. Drag the separator to resize the pane.
F6 switches focus between the editor and the results.

Press **Ctrl+T** in the results or click **Move to tab** to keep that list in
its own tab while you search for other symbols. Results are snapshots. Run the
search again after editing. Esc clears the filter first, then closes the list.

#### Installing language servers

If a default server is missing, a code command offers **Cancel** (the default)
and **Install**. Check the displayed command and destination. Install runs the
package manager as your account in a versioned directory under `tools` beside
termex's [settings.json](#columns-and-formats). Esc in the initiating tab cancels
the install. No sudo, administrator prompt, global package install or changes to
the project's dependencies are needed. When termex itself [runs by sudo](#running-with-sudo),
the package manager still runs as you. Project trust is a separate decision.
Install the prerequisite SDK or package manager yourself if it is missing.
An explicit executable or argument list disables automatic installation.

| Language | What termex looks for | Private installation if missing |
| --- | --- | --- |
| C# | `roslyn-language-server` on PATH | Microsoft Roslyn 5.13.0-1.26514.10 via `dotnet tool install --tool-path` |
| Go | `gopls` on PATH | gopls v0.25.0 via `go install` with a private GOBIN |
| TypeScript 7 | Project `typescript/bin/tsc --lsp --stdio` via Node | With no project TypeScript, use a detected global TS7 CLI or install TypeScript 7.1.2 privately |
| TypeScript 5 or 6 | Project `tsserver.js` plus a local or PATH `typescript-language-server` | Only the wrapper, version 6.1.0 |

**TypeScript does not need a global install.** Restore the project's dependencies
first so termex can select its compiler. Termex checks ancestor node_modules
directories up to the repository root. A TS7 project uses Microsoft's native
language server. Older projects use their own compiler through the wrapper.
For private installs termex uses the `languageServers.typescript.packageManager`
setting, then the project's `packageManager` name, then the nearest lockfile.
Without a preference, it prefers pnpm when available and falls back to npm.
Only pnpm and npm are supported for automatic installs. The manager comes from
PATH and its version may differ from the version pinned for the project.

**Server and project versions.** Roslyn needs a .NET 10 or later runtime.
Keep the SDK and targeting packs the project requires, including any SDK pinned
in global.json. When Roslyn loads a solution or project, termex queues the first
command until project loading finishes. You can keep editing while it loads.
Moving the caret or editing the document cancels the pending navigation.
If loading takes more than three minutes, check the selected root and try again.

When several solutions list the nearest C# project, termex offers the outermost
solution first. The choice lasts for the workspace. To switch, use **Language server**
then **Change solution**. If one matching server is already running, termex can reuse it.

When you open a C# file in a nested repository, termex can reuse a running
parent solution that lists its project. For example, after navigating from
ChoiceBox to the Terminal.Gui fork, Shift+F12 searches both the fork and the
rest of Cmdr.slnx. An explicit root overrides discovery.

Go uses a covering go.work or the module directory. Building gopls v0.25.0
requires Go 1.27, which Go can download automatically when toolchain switching is enabled.
The project's go.mod and build tags still govern source language features.
TypeScript server selection does not change the project's emitted JS target
or Node runtime. The legacy wrapper 6.1.0 requires Node 22.22.2 or newer.

Tabs sharing a server see one another's unsaved changes. When you close the last
tab using a server, choose **Stop**, **Leave running** or **Cancel close**.
Closing several tabs asks once per affected server. A server left running stays
available when you reopen a file in the same project.

Press **Ctrl+Shift+L** or choose **Language servers** from the Alt+T menu.
In the directory browser you can also click **^⇧L Servers (n)**.
Each row shows the language, project root and number of open tabs. Select a row
and choose **Stop** or **Restart**. Restart reconnects open buffers
with their unsaved text. Quitting termex stops every server without this prompt.

Optional overrides go in the same [settings.json](#columns-and-formats) as browser
preferences. The language keys are `csharp`, `go` and `typescript`. Each accepts
`enabled`, `executable` (an absolute path or a command on PATH), `arguments` (an
array that replaces the default arguments), `root`, `settings` and `folders`.
The most specific matching absolute folder overrides individual properties.
The settings object is sent at initialization and serves workspace configuration
requests. For example, to share one TypeScript server across a monorepo, adapt
the paths below.

```json
{
  "languageServers": {
    "typescript": {
      "packageManager": "pnpm",
      "folders": {
        "/home/me/web": { "root": "/home/me/web" }
      }
    }
  }
}
```

## Running with sudo

termex does not need sudo, and is best run without it. If it is started with sudo on Linux anyway, it says so,
and leaves nothing of root's in your folders:

- Files and folders it creates belong to you, and saved files keep their owner.
  This includes settings, recent files, workspaces, Trash, command logs and
  extracted archives.
- Language servers and their package managers run as you, with your home folder.
  A server that is only on your own PATH may not be found, because sudo
  usually replaces PATH. No server starts for a project folder that you cannot
  enter without sudo.
- The native libraries that .NET unpacks into `~/.net` are given to you.

**Shells and commands that you start in termex run as root**, including those of a
cmdr config. What they create belongs to root.

An earlier version run with sudo could leave termex unable to start as you, with
the message "Failure processing application bundle". Give the folder back with `sudo chown -R "$USER": ~/.net`.

## Run a program

Choose **Open shell here** or **Run command…** from the workspace or browser menu. The working directory is the active document's
parent, or the browser's folder when the browser is shown. The Run command dialog shows the directory and warns when documents have
unsaved changes. Programs see the files on disk. Save first if they need the current edits.

### Where it runs

termex chooses by itself. There is no setting.

1. In **zellij**: a new pane beside termex. It closes when its shell exits. For a command, termex types it into the pane once the shell
   shows its prompt, or after about two seconds.
2. In **Windows Terminal** on Windows: a new tab in the window termex runs in, with the profile of termex's tab. The tab is opened by the
   `wt.exe` of that Terminal, or its `WindowsTerminal.exe` when there is no `wt.exe` beside it. A packaged Terminal is started by its
   app execution alias, as is one that is not found.
3. In **WSL** in Windows Terminal: a new tab in the window termex runs in, which starts your distribution again. Windows PowerShell finds
   that Terminal, which takes about a second. The path is kept while its file exists. Where it cannot be found, or a step fails, the
   `wt.exe` of the PATH is used.
4. Otherwise: termex's own terminal. This is also used under `sudo`, and when zellij or `wt.exe` cannot be started or fails before it
   opens anything.

Beside termex, Open shell asks nothing, and a busy document does not stop it. A command is never run twice. If zellij does not answer,
or fails after it opened a pane, termex shows an error and does nothing else. When the launcher opens nothing and Open shell continues in
termex's own terminal, the question says why on a line of its own before the working directory: `No new tab:` with the reason, or `No new
pane:` for zellij.

Windows Terminal, on Windows and in WSL, has not yet been tested in a real terminal. Open shell was tried once on a standalone Terminal and
did not open a tab; the fix for that is not yet tested. There, Up does not bring back the command termex ran first.

### The shell

On Linux it is `$SHELL`, or `/bin/sh`. On Windows it is the PowerShell or cmd that termex was started from, or else the command
interpreter. The title of the Run command dialog names it. In Windows Terminal, Open shell starts that shell, or the shell of the
profile when none was found.

Beside termex, the shell stays open after a command. In zellij and WSL your aliases work.

In termex's own terminal, Open shell starts the same shell. It asks first. Run command
gives the command to the shell (`-c`, PowerShell's `-Command`, or `cmd /c`). Aliases are not available there. After a command exits,
its status is shown and Enter returns to termex. Exiting an interactive shell returns to the workspace. The child cannot change
termex's working directory. The handoff needs an attached fullscreen ANSI driver. If the driver cannot release the terminal, termex
reports an error. The handoff on Windows has not yet been tested in a real terminal.

### The command

The field starts with the selected file, all of it selected, so typing replaces it. The path is relative to the working directory, such
as `./build.sh` (`.\build.bat` for cmd), and full for a file outside it. It is quoted for the shell when needed. For cmd, a `.ps1`
file gets `powershell -File` in front.

The selected file is the one under the cursor or the one marked entry, the previewed file, or the document. The field is empty for a
folder, for no or several marked entries, and for a name with a control character. In the browser, Ctrl+Enter's menu also has
**Run command…** for a file.

## Build and publish

The [.NET 10 SDK](https://dotnet.microsoft.com/download) and the Terminal.Gui submodule are needed to
build. The published executable needs the .NET 10 runtime. Run these commands from the repository.

```sh
git submodule update --init --recursive
dotnet run --project src/Termex
dotnet publish src/Termex -c Release -r linux-x64
```

Use `win-x64` for Windows. The output is a framework-dependent single executable in
`src/Termex/bin/Release/net10.0/<rid>/publish/`. `./publish.ps1` publishes and installs dbx and termex
for the current platform. Use `-NoInstall` to publish without installing. See the [installation
instructions](../README.md#install) for other options.
