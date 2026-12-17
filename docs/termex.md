# termex

termex is a terminal workspace for Markdown, configuration, delimited data and plain text. Documents
stay open in tabs, including unsaved changes and undo history, while you browse or work in another tab.
The editors have guides of their own: [mdedit](mdedit.md), [cfgedit](cfgedit.md)
and [csvedit](csvedit.md). cmdr and logvu configurations open in tabs too, see
[Commands and logs configs](#commands-and-logs-configs).

## Start

```sh
termex
termex folder/
termex README.md data.csv config.json
termex --as text file.json
termex --version
```

`--version` prints `termex` and the version, and exits. With no arguments termex shows the browser tab in the current directory. A directory must be the only
operand. Files open in argument order and the first successful open is selected. Relative paths are
resolved against the launch directory. `--as` takes `text`, `md`, `cfg`, `csv`, `cmdr` or `logvu` and exactly
one file. A missing file in an existing directory offers to create a document in memory. Save writes it to disk.

By default `.md`, `.markdown`, `.mdown` and `.mkd` open in Markdown, a cmdr or logvu configuration opens in its
tab (see below), recognized configuration file names open in cfgedit, and `.csv`, `.tsv` and `.tab` open in csvedit. A Markdown
document opens in read mode, as in mdedit: `e` makes the view editable.
Other files open as text. A file that more than one editor matches opens in the first of them, without a question.
Open with in the browser offers every editor, the default first; for a cmdr or logvu configuration that includes
cfgedit. A file already open is focused instead of opened again. Close it first to use a different editor.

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
| Ctrl+P | Recent files: the files opened lately, shown in the browser (see [Recent files](#recent-files)) |
| F10 or the `termex ▾` title on the tab row | Open the workspace menu and searchable tab list |
| Ctrl+Q | Quit |

The menu lists the browser and the open documents, then Reveal active file and recent files, the tab commands (including Copy file path), the terminal actions and Quit. The copy items are `Copy name`, `Copy relative path` (to the repository, or the current directory) and `Copy full path`. A copy goes to the terminal and to the clipboard, and the last row says what was copied until the next key or click. Tab labels
show `*` for unsaved changes. Switching tabs keeps each document's state. Closing dirty documents asks
whether to save, discard or cancel. CSV formula columns exist only for the session, so closing or
reloading a grid with populated formulas warns even after a save. See [CSV formulas](csvedit-formulas.md).

## Recent files

Ctrl+P, or Recent files in the F10 menu, shows the files opened lately, the most recent first, as a tree in the
browser's tab (Recent mode). The list is one for the whole of termex, keeps the last 100 files, and a file that is
opened goes to its front.

The groups are relative to the folder of the shown document, or to the browser's folder when the browser is shown.
A group with no files is left out.

- **In** the folder: the files under it, headed by `In` and the folder's path (`~` for the home folder).
- **In repository**: when the folder is inside a git repository other than at its root, the files under the root,
  headed by `In repository` and the root's name.
- **Elsewhere**: every other file, with its path from the home folder (`~`) or from the top of the file system.

Inside a group the files are placed by their folders. A folder with fewer than three files has no node: its files
show under the folder above it, with their path from there (for example `sub/b.md`). A folder whose only child is
another folder is merged with it into one node (for example `src/Termex`). Each file is a row, with the browser's columns,
as in the results of Find: the pinned files first and then the others, most recent first.

When Recent mode starts, the list has the focus on the most recent file, and the path row of the browser shows the full
path of the file under the cursor, with `Recent, N files` as the status. The keys in the list, and in the filter field
above it:

| Key | In the list | In the filter field |
| --- | --- | --- |
| Up, Down, Page Up, Page Down, Home, End | Move the cursor between the rows | Down moves the focus to the list; the others move the caret |
| Left, Right | On a folder, Left collapses it and Right expands it; otherwise Left goes to the folder above and Right moves into the folder. Right on a file shows its preview, and closing the preview returns to Recent | Move the caret |
| Letters and digits | Move the focus to the filter field and type there | Filter the files by name |
| Backspace | Removes the last character of the filter | Deletes the character before the caret |
| Enter | Open the file, or show the folder in the browser | Do the same for the first match, after the list has the focus |
| Ctrl+Enter | Open the file with an editor of the choice | |
| Space | Pin or unpin the file or folder | Types a space |
| Del | Remove the file from the list | Deletes text |
| Tab | Move the focus to the filter field | Move the focus to the list |
| Esc | Clear the filter, and when it is empty end Recent mode | Clear the filter and move the focus to the list |

- Ctrl+P while Recent mode shows moves the focus to the list, and keeps the filter. Ctrl+P in a document starts Recent
  mode again with the filter cleared. Ctrl+L, Ctrl+F and Alt+F end Recent mode and then do their own work.
- The keys that change files (rename, Delete to the trash, Shift+Delete, copy, move, new file or folder, F5, select all
  and Insert) do nothing in Recent mode, and F6 does not split the browser.
- Clicking the filter field focuses it. Collapsed folders stay collapsed when Recent mode starts again in the same
  session.
- Enter on a file opens it, and Recent mode ends. A file that no longer exists is drawn faint, and Enter on it shows
  an error and Recent mode stays.
- Enter on a folder row shows that folder in the browser, and Recent mode ends. A folder that no longer exists shows an
  error and Recent mode stays. On the `In` header it shows the folder the list is relative to, and on the
  `In repository` header the repository's root. The `Elsewhere` group has no header row.
- Del removes the file from the list, with its pin, and the list is saved. The cursor keeps its row.
- The context menu of a file has Open, Open with, Pin or Unpin, and Remove from list. That of a folder has Show folder,
  and Pin or Unpin.
- Space pins a file or folder, and a pinned row shows `•` before its name. The pins are saved with the list:
  - A pinned file comes first in its folder, and the list's 100-file limit never drops it.
  - A pinned folder always has its node, even with no files, is never folded or merged with another folder, and
    comes first among its siblings. A pinned folder that no longer exists is shown dimmed.
  - While a filter is typed, only the pinned folders with a matching file are shown.
  - Space on a group's header does nothing.
- Typing filters the files by name, ignoring case, and every folder is shown expanded while a filter is typed.
  Clearing the filter restores the folders as they were.
- The path row shows the full path of the file or folder under the cursor.

## Commands and logs configs

A `.json` or `.jsonc` file whose `$schema` names the schema of cmdr or of logvu opens in a tab that runs its
commands or shows its logs. termex reads the first 4 KB of a file to find the `$schema`. A file that does not
load shows its error, and then the question of Open with.

- Commands in a cmdr tab keep running while the tab is hidden. Programs can still be run from termex meanwhile.
- A logvu tab stops reading its logs while it is hidden, and carries on when it is shown again.
- Closing a cmdr tab with running commands asks what to do with them: Stop and wait, Force kill, or Cancel. Quitting
  asks the same for each such tab before any of them is stopped. Cancel keeps every tab and its commands as they are.
  A file job that quitting would stop is asked about after these questions.
- Ctrl+S saves a cmdr config that was changed in its edit mode, and leaves the file alone otherwise. F4 edits the config in cfgedit; when the edit is saved, the tab loads the
  new config.
- A logvu config with an `envScript` asks before the script runs, unless its folder is trusted. Trust and run runs the
  script and trusts the folder. Cancel does not open the config, and nothing is shown. The question and the trust are
  described in the [trust section of logvu](logvu.md#trust).

## Browser

The first tab is the browser. It is labelled with its folder, such as `docs/`, and it cannot be closed. It keeps
its folder, cursor, marks and history while you work in documents. Closing the last document selects it.

| Key or gesture | Action |
|---|---|
| Enter or double-click | Open the file, or enter the folder |
| Ctrl+Enter | Open with: choose the editor for the file under the cursor, from a menu beside its row |
| Right / Left or Alt+Up | Enter the folder / go up; on a file, Right shows its preview |
| Space, while a preview shows | Show or hide the cursor in the preview |
| Up / Down, PgUp, PgDn, Home, End, wheel | Scroll the preview; with the cursor, move it |
| Ctrl+F, F3, Shift+F3 | Find in the previewed text |
| Ctrl+C, while the cursor shows in a preview | Copy the selection |
| Enter, while a preview shows | Close the preview and open the file |
| Esc, while a preview shows | Close its find bar, then the preview |
| Alt+Left or Backspace, Alt+Right | Back, forward |
| Letters | Jump to the name that starts with them |
| Ctrl+L | Type a path. Tab completes a name, Enter goes there, Esc restores the path |
| Ctrl+F | Find by name in the folder and below, by fuzzy match (see Find below). Enter moves to the results, Esc closes the search |
| Alt+F | Find in files: the text in the files in the folder and below (see Find in files below). Ctrl+F switches back to the name find |
| Left / Right, in the results | On a folder row: collapse it, or go to the row above it, and expand it, or go to its first row. On a file, Right shows its preview. Neither changes the folder |
| Right / Enter, in the results, on a line row | Right shows the file's preview at the match. Enter opens the file at the line |
| Enter, in the results, on a folder row or a folder | Search that folder again with the same words. The find stays open, and the status says `in` the folder |
| Alt+Left or Backspace, Alt+Right or Shift+Backspace, in the results | Search the folder searched before, or after, in this find |
| Ctrl+D, in the results, on a folder row or a folder | Hide that folder, and what is below it, from the rest of this find |
| Space, Insert, Ctrl+click | Mark or unmark an entry |
| Shift with the arrow keys, PgUp, PgDn, Home, End or a click | Mark a range |
| Ctrl+A | Mark all |
| Ctrl+N | New file or folder: a prompt with File as the default. Enter creates the file, which opens in its editor |
| Ctrl+Shift+N | The same prompt with Folder as the default. A terminal that cannot send Ctrl+Shift+N sends Ctrl+N: choose Folder in the prompt |
| Ctrl+R or F2 | Rename |
| Delete | Move the marked entries, or the one under the cursor, to the Trash (Recycle Bin on Windows), or delete them permanently |
| Shift+Delete | The same, with Delete permanently as the default |
| Alt+C / Alt+M | Copy / move them: to the other side of a split, or else to a folder you type |
| F6 | Split the browser in two, or close the side you are not in |
| Tab, in a split's list | Go to the other side |
| F5 | Refresh |
| Click a column header | Sort by it, and again to reverse |
| Right-click a Size, Modified or Mode header | The format of that column |
| Right-click, Shift+F10 or Ctrl+F1 | Menu of the browser's commands |
| Shift+F1 | Copy a path of the entry under the cursor |
| Esc | Stop or close a search, then clear the marks, then return to the last document |

When entries are marked, commands act on the marked entries only. Marks end when you go to another folder or
start a search. The menu also has Open with, New file, New folder, File types, the format items and the terminal actions. A typed path may be
relative to the folder shown, or start with `~`. Deleting a link deletes only the link. Entries open in a tab,
and folders that contain one, cannot be renamed, moved, deleted or overwritten. On a narrow terminal the columns at the right are
left out. The browser's state lasts for the current process. Recent files are stored separately for termex.

On Linux the list shows the mode and the owner of each entry. In the owner, the user and the group are coloured apart:
your own user and the groups you are in are in the normal colour, another user or group is orange, and root is red.
On Windows a Blocked column appears when a file in the folder is marked as downloaded from the internet. The name column is as wide as the longest name on screen,
plus a margin, so the other columns stay where they are while the list scrolls.

Some terminals send Ctrl+Enter as Enter. There, use the right-click menu's Open with… instead.

### Find

Ctrl+F finds by name below the folder. The words are separated by spaces, and each word must match the name of a file
or folder: its letters must occur in that name in the same order, with other characters between them, so `alp` finds
`alpha.txt` and `docs/alpha.txt`, and `dx` finds `dog-x.txt` but not `docs/x.txt`. The folders above an entry do not
count, so every word must match the same name: `docs x` does not find `docs/x.txt`. A folder whose name matches is
found as well. The matching is fzf's: it ranks a match at the start of a word above one in the middle of a name, and
a word with an upper-case letter matches only that case. The best 1,000 matches are kept; the status says
`first 1,000` when there are more. The search starts when typing pauses (150 ms), not on every keystroke.

On Windows, when Everything (voidtools) is installed and running, Find takes the names it searches from Everything's
index instead of walking the folder, and the status says `via Everything`. This applies when the folder is on a volume
that Everything indexes. A folder on a volume it does not index, such as a network share, is walked, and so is any
search while Everything is not running. The matches are the same either way, since the matching and the ranking are
termex's own. Two differences remain: a file that Everything has not indexed yet is not found by an index search, and a file deleted a
moment ago may still be listed until the index catches up. Where Everything cannot give a name's attributes, the name is
shown as a file that is not a link. An
index search takes at most 100,000 names, and the status says `first 100,000 candidates` when there were more.

The results are grouped by folder, in the order of the best match of each group, and the matches of a group by
score. A folder with three or more matches is a row of its own, marked ▾ when it is open and ▸ when it is closed,
with its matches below it, indented. A folder with one or two matches is not a row: its matches show the part of
the path below the search, such as `sub/deep/x9.txt`. A folder with no matches of its own, and one folder with
three or more matches below it, is one row, such as `src/Lib`. A folder whose own name matches is its row, or,
when it has none, a result like a file. The matched characters are bold and in orange, the folder part of a name
is in the folder colour, and the file name in the file colour.

A folder row is an entry: marks, copy, move, rename and delete act on it as on any entry. In the results, Left
and Right move through the tree and never change the folder, and Alt+Up does nothing. Enter on a folder narrows
the search to it: the same words are searched in that folder, and the status says `in` the folder. Alt+Left and
Alt+Right go back and forward between the folders that this find has searched. Ctrl+D hides a folder from the
rest of the find. Esc closes the find.

### Find in files

Alt+F finds text in the files below the folder. It is the other mode of the find: Ctrl+F and Alt+F switch between
the two, and the text typed in each is kept while the browser lives. The find area takes the two rows directly below
the path row, above the results, in place of the name row:
- `Text:` the text, with the toggles `Aa` (match the case), `Word` (whole words) and `.*` (a regular expression);
- `Files:` the globs of the files to include, `Not:` the globs to leave out, and `Ignored`, which includes the files
  that git ignores.

Alt+C, Alt+W, Alt+R and Alt+I flip the toggles while a field has the focus, and a click flips a toggle too. Tab and
Shift+Tab move between the three fields. Typing and flipping a toggle do not search: Enter in a field runs the search
with the text, globs and toggles as they are, and the focus stays in the field. Down goes to the results. An empty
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
and Right expands it. Enter on a folder narrows the search to it, Alt+Left and Alt+Right go between the folders
searched, and Ctrl+D hides a folder, as in the name find. Enter on a file row opens the file.

Right on a line row shows the file's preview with the query in its find bar, the match selected and the cursor on it. F3 and
Shift+F3 go to the next and the previous match, as in the preview. A match beyond the first 1 MB that the preview shows says
so in the message line, and the preview shows the end of the part instead. Enter on a line row opens the file: the text
editor and Markdown put the caret on the line, at the match, and the other editors open the file as Enter on a file row does.

The status says `N lines in M files`, then `in` the folder searched, and `searching…` while the search runs. An
invalid pattern is shown as `invalid pattern` in place of the counts. A regular expression that takes too long stops
the search, and the status says `pattern too slow`; the results then are not complete. The search keeps 10,000
matching lines. When there are more, it stops and the status says `first 10,000 lines`. A shown line is cut to 500
characters around its first match.

### Preview

Right on a file shows its text in place of the list, read-only and word-wrapped to the width of the pane. The path row
becomes a header on the bar colours: the file's full path, with its name in the active tab's yellow. The status
says `preview`, then the position (`Top`, `Bot`, `All` or a percentage, or the line and column with the cursor) and the
number of lines. Without the cursor the arrows scroll and Left closes the preview. Space shows the cursor, and Ctrl+C
copies a selection. Esc closes a find bar first, then the preview; Ctrl+L closes it and types a path. Enter closes the
preview and opens the file, as Enter in the list does. F5 reads the file again. A file that changed on disk is read again
when the browser is shown, and a file that is gone closes the preview.

Only a regular file that is text can be previewed: UTF-8, or UTF-8 or UTF-16 with a byte order mark, and without NUL
characters. Other files are refused with the reason on the message line, as the text editor refuses them. A file larger
than 1 MB shows its first complete lines inside 1 MB, and its status says `first 1 MB`. A line over 4,000 characters is
shown in pieces of at most 4,000 characters, and the status counts the lines of the file. Devices and pipes are not read. The commands that change the list do not act while a preview shows.

### Columns and formats

The Size, Modified and Mode columns each have a format. Right-click the column's header, or choose Size format…,
Date format… or Mode format… from the menu (Ctrl+F1 lists them too). The current choice has a dot.

- Size: Automatic, which picks the unit that keeps the number under 1,024, or a fixed unit: B, KB, MB or GB.
- Modified: Automatic, one of the presets, or Custom…, which takes a .NET date format such as `dd.MM.yyyy HH:mm`.
  Each preset shows how 31 December of this year is written in it. A format that .NET does not know, or that has no
  date or time in it, is refused and asked again.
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

### Copy, move and delete

These run in the background, one at a time, so you can go on editing. The right end of the tab row shows the
progress on every tab. Click it, or use the F10 menu, to cancel. Quitting asks first, and then stops the work.

When a name is already taken, termex asks whether to skip the item, overwrite it or keep both, for that item or
for all the rest. Two folders with the same name are merged. A folder is never overwritten. Questions and problems
appear only on the browser tab; on other tabs the tab row says that something waits. Esc leaves a question for later.

A copy into the same folder gets a new name, such as `notes (2).txt`. A link is copied as a link. Copies keep the
modified time and, on Linux, the permissions, but not the owner or extended attributes. A cancelled or failed
move never loses a file: each is complete in the old place, the new place or both.

Delete moves the marked entries, or the one under the cursor, to the Trash. A folder goes there as one item. The
confirmation names what will go, and says which items cannot go to the Trash, such as an item on a drive with none.
It offers Move to Trash, Delete permanently and Cancel. Shift+Delete offers the same, with Delete permanently as the
default. When the job ends, termex asks once about the items that could not go to the Trash: delete them
permanently, or leave them where they are. On Linux the Trash is the freedesktop.org one: `~/.local/share/Trash`, or
`.Trash-<uid>` at the top of another file system.

## Text editor

The text editor supports selection, clipboard, undo and redo, and literal tabs. Ctrl+F opens search,
F3 / Shift+F3 find the next / previous match, Ctrl+R replaces (Ctrl+H does too, but is not shown, as many
terminals send it as Backspace) and Ctrl+G goes to a line. Ctrl+Z and Ctrl+Y undo and redo. Ctrl+F1 opens
the command palette, which lists these keys. The bottom rows show the key hints, and above them a message
line with the encoding, the newline convention, the caret's line and column, and the line count. The search
bar opens above the message line. Text files are limited to 16 MiB and must decode
as UTF-8 or BOM-marked UTF-8 / UTF-16 without NUL characters. New files use UTF-8 without a BOM.
Existing encoding, BOM and line endings are retained. Disk changes are checked on activation and save,
with choices to reload or keep your work.

Text is coloured by language: C#, C and C++, Go, Java, JavaScript, Python, PowerShell, VB, SQL, HTML, CSS, XML, JSON (with
comments, and JSON5), YAML, TOML, `.env`, shell scripts and Markdown. The language comes from the file name, or from the `#!` line
of a script without a known extension. Files over 2 MB (2,097,152 characters), or with a line over 20,000 characters, are
shown without colours.

For editor-specific controls and format limits, see the linked editor guides above.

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
`src/Termex/bin/Release/net10.0/<rid>/publish/`. `./publish.ps1` publishes and installs dbx and termex
for the current platform. Use `-NoInstall` to publish without installing. See the [installation
instructions](../README.md#install) for other options.
