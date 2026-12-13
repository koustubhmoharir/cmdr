# termex

termex is a terminal workspace for Markdown, configuration, delimited data and plain text. Documents
stay open in tabs, including unsaved changes and undo history, while you browse or work in another tab.
The editors are also available as standalone commands. See [mdedit](mdedit.md), [cfgedit](cfgedit.md)
and [csvedit](csvedit.md).

## Start

```sh
termex
termex folder/
termex README.md data.csv config.json
termex --as text file.json
```

With no arguments termex shows the browser tab in the current directory. A directory must be the only
operand. Files open in argument order and the first successful open is selected. Relative paths are
resolved against the launch directory. `--as` takes `text`, `md`, `cfg` or `csv` and exactly one file.
A missing file in an existing directory offers to create a document in memory. Save writes it to disk.

By default `.md`, `.markdown`, `.mdown` and `.mkd` open in Markdown, recognized configuration file
names open in cfgedit, and `.csv`, `.tsv` and `.tab` open in csvedit. Other files open as text. Use
Open with in the browser to choose an editor. A file already open is focused instead of opened again.
Close it first to use a different editor.

## Workspace

| Key or gesture | Action |
|---|---|
| Ctrl+O | Select the browser tab |
| Ctrl+PgUp / Ctrl+PgDn | Previous / next tab |
| Click a tab | Select it |
| Esc in the browser | Back to the last document |
| Right-click a tab | Copy a path of its file, close it, close the other tabs, or close all |
| Shift+F1 | Copy a path of the active file, from a menu under its tab |
| Ctrl+F4 | Close the active tab |
| Ctrl+S | Save the active document |
| F10 or the `termex ▾` title on the tab row | Open the workspace menu and searchable tab list |
| Ctrl+Q | Quit |

The menu lists the browser and the open documents, then Reveal active file and recent files, the tab commands (including Copy file path), the terminal actions and Quit. The copy items show `Copy` and a path, such as `Copy docs/readme.md`. A copy goes to the terminal and to the clipboard, and the last row says what was copied until the next key or click. Tab labels
show `*` for unsaved changes. Switching tabs keeps each document's state. Closing dirty documents asks
whether to save, discard or cancel. CSV formula columns exist only for the session, so closing or
reloading a grid with populated formulas warns even after a save. See [CSV formulas](csvedit-formulas.md).

## Browser

The first tab is the browser. It is labelled with its folder, such as `docs/`, and it cannot be closed. It keeps
its folder, cursor, marks and history while you work in documents. Closing the last document selects it.

| Key or gesture | Action |
|---|---|
| Enter or double-click | Open the file, or enter the folder |
| Right / Left or Alt+Up | Enter the folder / go up |
| Alt+Left or Backspace, Alt+Right | Back, forward |
| Letters | Jump to the name that starts with them |
| Ctrl+L | Type a path. Tab completes a name, Enter goes there, Esc restores the path |
| Ctrl+F | Find by name in the folder and below. Enter moves to the results, Esc closes the search |
| Space, Insert, Ctrl+click | Mark or unmark an entry |
| Shift with the arrow keys, PgUp, PgDn, Home, End or a click | Mark a range |
| Ctrl+A | Mark all |
| Ctrl+N | New folder |
| Ctrl+R or F2 | Rename |
| Delete | Delete the marked entries, or the one under the cursor |
| Alt+C / Alt+M | Copy / move them: to the other side of a split, or else to a folder you type |
| F6 | Split the browser in two, or close the side you are not in |
| Tab, in a split's list | Go to the other side |
| F5 | Refresh |
| Click a column header | Sort by it, and again to reverse |
| Right-click, Shift+F10 or Ctrl+F1 | Menu of the browser's commands |
| Shift+F1 | Copy a path of the entry under the cursor |
| Esc | Stop or close a search, then clear the marks, then return to the last document |

When entries are marked, commands act on the marked entries only. Marks end when you go to another folder or
start a search. The menu also has Open with, New file, File types and the terminal actions. A typed path may be
relative to the folder shown, or start with `~`. Deleting a link deletes only the link. Entries open in a tab,
and folders that contain one, cannot be renamed, moved, deleted or overwritten. On a narrow terminal the columns at the right are
left out. The browser's state lasts for the current process. Recent files are stored separately for termex.

On Linux the list shows the mode and the owner of each entry. On Windows a Blocked column appears when a file
in the folder is marked as downloaded from the internet.

### Copy, move and delete

These run in the background, one at a time, so you can go on editing. The right end of the tab row shows the
progress on every tab. Click it, or use the F10 menu, to cancel. Quitting asks first, and then stops the work.

When a name is already taken, termex asks whether to skip the item, overwrite it or keep both, for that item or
for all the rest. Two folders with the same name are merged. A folder is never overwritten. Questions and problems
appear only on the browser tab; on other tabs the tab row says that something waits. Esc leaves a question for later.

A copy into the same folder gets a new name, such as `notes (2).txt`. A link is copied as a link. Copies keep the
modified time and, on Linux, the permissions, but not the owner or extended attributes. A cancelled or failed
move never loses a file: each is complete in the old place, the new place or both.

## Text editor

The text editor supports selection, clipboard, undo and redo, and literal tabs. Ctrl+F opens search,
F3 / Shift+F3 find the next / previous match, Ctrl+H replaces and Ctrl+G goes to a line. The status
shows line, column, encoding and newline convention. Text files are limited to 16 MiB and must decode
as UTF-8 or BOM-marked UTF-8 / UTF-16 without NUL characters. New files use UTF-8 without a BOM.
Existing encoding, BOM and line endings are retained. Disk changes are checked on activation and save,
with choices to reload or keep your work.

For editor-specific controls and format limits, see the linked standalone editor guides above.

## Run a program

Choose Open shell here or Run command from the workspace or browser menu. The working directory is
the active document's parent, or the browser's folder when the browser is shown. termex shows the directory before
starting and warns when documents have unsaved changes. Programs see the files on disk. Save first if
they need the current edits.

Open shell starts `$SHELL` on Linux, falling back to `/bin/sh`, or the configured command interpreter on
Windows. Run command passes the entered command to `/bin/sh -c` on Linux or `cmd /c` on Windows. After
a command exits, its status is shown and Enter returns to termex. Exiting an interactive shell returns
to the workspace. The child cannot change termex's working directory. Terminal handoff requires an
attached fullscreen ANSI driver. If the driver cannot release the terminal, termex reports an error.
Terminal handoff on Windows has not yet been tested in a real terminal.

## Build and publish

The [.NET 10 SDK](https://dotnet.microsoft.com/download) and the Terminal.Gui submodule are needed to
build. The published executable needs the .NET 10 runtime. Run these commands from the repository.

```sh
git submodule update --init --recursive
dotnet run --project src/Termex
dotnet publish src/Termex -c Release -r linux-x64
```

Use `win-x64` for Windows. The output is a framework-dependent single executable in
`src/Termex/bin/Release/net10.0/<rid>/publish/`. `./publish.ps1` publishes and installs all applications
for the current platform. Use `-NoInstall` to publish without installing. See the [installation
instructions](../README.md#install) for other options.
