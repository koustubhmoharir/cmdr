# termex design

> The editors, cmdr and logvu have no executables of their own: termex shows them all. The parts below about standalone
> commands, windows and pickers record the original design. [termex.md](termex.md) describes the current behaviour.

**Implementation and user guide:** [termex.md](termex.md). This document records the design and proposed acceptance criteria. Windows terminal handoff remains untested.

termex opens Markdown, configuration, delimited data and ordinary text side by side in one terminal.
Each tab holds a live editor. Opening another document, browsing a directory or running a program leaves
the current document in memory, including unsaved work, undo history and the user's place.

For example, open a project's README, press Ctrl+O, enter the data folder and open a CSV. Add a formula
column. Press Ctrl+O again and the browser returns to the CSV row in the data folder. Open a sibling
JSON file, run a command in its directory, then return to the CSV. The formula and selection are still
there. If the command changed the CSV, the grid asks before replacing work.

Keep mdedit, cfgedit and csvedit as standalone commands. Each command and termex use the same editor
implementation. The substantial work is in the UI lifetime and file workflows. The format models,
Markdown renderer, config diagnostics and CSV paging engine can stay in their existing Core projects.

## Starting and opening

| Invocation | Result |
| --- | --- |
| `termex` | Start fresh and browse the launch directory. |
| `termex --restore [directory]` | Restore and save the default workspace, or the workspace for the existing starting directory. |
| `termex folder/` | Start fresh and browse that directory. `termex .` starts a fresh browser in the launch directory. |
| `termex file …` | Start fresh, open in argument order, select the first successful tab and seed the browser at that file. |
| `termex --as text file` | Start fresh and explicitly select an editor for one file. Also accept `md`, `adoc`, `cfg`, `csv`, `cmdr` and `logvu`. |

Accept a directory only as the sole operand. Resolve relative command-line paths against the launch
directory. Browsing never changes the process working directory. Report individual open failures and
keep successful tabs. With no successful opens, select the browser tab. A missing file in an existing folder
offers Create or Cancel. For a missing command-line file, create an in-memory document and write only on
explicit save. If the target appears meanwhile, check for conflicts first.

The browser's New command creates an empty file or a folder immediately and reveals the new entry in its
parent directory. Opening the entry is a separate action. New, Copy and Move share a path prompt with folder
completion and an opt-in checkbox for creating missing directories. Copy and Move create missing destinations
in the background job after checking the destination against the sources.

### Choosing an editor

Register built-in editors at startup, in this order: Markdown, AsciiDoc, cmdr, logvu, the configuration editor (cfgedit),
csvedit and Text. Give each a stable ID, display name, filename matcher and open/create factory. The browser's
**Open with** and the command line use the same registry. Match filenames without regard to case. Apply explicit
choices first, then these defaults.

The default editor of a path is the first factory, in registration order, whose matcher accepts the path, or Text
when none does. Each matcher is asked in turn and the asking stops at the first that accepts, so a file is read only
as far as that takes. A file that is opened with no explicit choice opens in its default editor, without a question.
Only **Open with** asks for an editor.

**Open with** is a menu of every editor. The default editor comes first, then the others in registration
order. The browser opens it beside the cursor's row, from Ctrl+Enter or the context menu, and centred after a
failed open of the file. From the browser, the menu of a file (also a link to one) has **Run command…** after the editors
and before Go to link target. It opens the same field as the other Run command….

| Match | Editor |
| --- | --- |
| `.md`, `.markdown`, `.mdown`, `.mkd` | mdedit (Markdown) |
| `.adoc`, `.asciidoc`, `.asc` | mdedit (AsciiDoc) |
| A JSON file whose `$schema` names cmdr's schema, in its first 4 KB | cmdr (Commands) |
| A JSON file whose `$schema` names logvu's schema, in its first 4 KB | logvu (Logs) |
| A match from `Cfgedit.Core.Model.Formats.ForPath`, including `.env.local` and XML project files | cfgedit |
| `.csv`, `.tsv`, `.tab` | csvedit |
| Remaining supported text, including `.txt`, source code and extensionless files | Text |

A cmdr or logvu config is also a cfgedit match, so it is the cmdr or logvu editor by default, and cfgedit only through
Open with. Use the existing format rules inside a selected editor. A CSV dialog's inclusion of `.txt` is useful for
manual opening, but too broad for automatic selection. A file starting with a brace need not be config. Overlapping
matchers are settled by registration order, not by a question. Preserve cfgedit's repair mode for malformed config.
On a failed open, keep the previous view and offer the error and Open with. A cancelled CSV layout
dialog creates no tab. Never silently reinterpret a failed load and save through another editor.

One open document per path. Check this before loading, including for links, recent files and pending
opens. Use absolute paths with platform comparison and Shared.Core's PhysicalPath to recognize aliases.
Keep a path key even when a file disappears. Where available, use FileIdentity.TryGet to detect additional
aliases of existing files. Focus the existing tab and show the path it saves to. Recheck identity after
atomic replacement or reload. An explicit request for another editor on an open path explains how to
close and reopen it. This avoids two independent writers and implicit conversion of unsaved data.

## Workspace

Use a single dbx-style tab row with a full-width rule under it (row 1, shared with dbx), the active editor from row 2 and the editor's status and hints at the bottom.
Show the full path and editor mode in the active document's detail area. The window has no frame, and hosted editors have no title bar: the tab shows the name and the star, and the editor's status line shows the rest at its right. Use the basename on tabs,
adding the shortest distinguishing parent suffix for duplicates. Show `*` for unsaved file changes.
Keep the selected tab visible on resize. A searchable tab list shows full paths even when labels truncate.

Use regular-weight keys and labels on subtle hint buttons. Choose the light or dark palette against the
view background, using the terminal background when the view inherits it. Use the dark palette when
neither is known. Keep divider colours independent of the hint buttons.

| Action | Proposed binding or gesture |
| --- | --- |
| Toggle the temporary browser or focus a permanent browser list | Ctrl+O |
| Previous / next tab, wrapping | Ctrl+PgUp / Ctrl+PgDn |
| Activate tab | Left-click its header or choose it in the tab list |
| Close tab | Ctrl+F4 |
| Copy a path, Close, Close others, Close all | Right-click a header, targeting it without selecting it |
| Copy a path of the active file | `Copy file path…`, in a menu under its header |
| Save active document | Ctrl+S |
| Workspace menu including tab list, browser, recent files and terminal actions | Click the `termex ▾` title on the tab row or press Alt+T |
| Quit workspace | Ctrl+Q |

Offer all tab commands in the workspace menu for terminals with limited key reporting. Keep Alt+digits
for Markdown folds and Ctrl+W for word deletion in TextArea. Never treat an indistinguishable Esc as
a tab switch. Check the proposed keys against all editor modes during extraction.

A modal dialog or popup receives input first. Otherwise the host handles workspace keys once, then the
active editor handles its own keys. Esc stays local. Each editor can finish or reject a pending inline edit
before leaving. Invalid input keeps focus and shows the reason. Switching tabs never asks to save the file.
Remember the focused child, selection, scroll, mode and local search state for each tab. On close select
the tab to its right, or the one to its left if last. Closing an inactive tab preserves the active tab.
Closing the final document selects the browser tab.

### Dialogs in a tab

A dialog that a tab's content opens is modal only within that tab: the other tabs, the tab bar and the workspace keys stay
usable while it is open. The Workspace marks each tab root (each document's view and the browser) as a `DialogScope`
(Shared.Tui). `DialogScope.Show(app, from, dialog, closed)` hosts the dialog in a transparent full-size layer over the tab of
`from`, not with `app.Run`. The layer takes every click outside the dialog and every key the dialog leaves unhandled, so nothing
reaches the content beneath. The exceptions are Tab, Shift+Tab, F6, Shift+F6, F5 and Ctrl+Z, which keep their application
bindings. Esc cancels the dialog. The result arrives in the `closed` callback, so the code that opens a dialog continues in that
callback and nothing after the `Show` call depends on the answer. The answer can come after other work has run (process output,
timers, file jobs), so the callback checks again any state it depends on. A scoped dialog implements `IScopedDialog`, closes
itself with `RequestStop()` and routes that through `DialogScope.Stop`. Questions and error boxes use `Confirm.Ask`, `Choose`
and `Error` with a `from` view; a validation error raised by a scoped dialog passes the dialog as `from` and stacks over it.

A dialog runs app-modally, as before, when its tab is not usable: the tab is hidden, the tab area is disabled during a close
or quit, or no scope is marked (dbx, the apps' tests). So a close flow never waits on a dialog that nobody can see. Closing
or quitting first cancels a target's open dialogs, as Esc does, which ends each flow by its normal cancel path; when a
callback opens another dialog, the close stops with that tab selected. Workspace-level dialogs stay app-modal because they
belong to no single tab: the close-document and quit questions, `IEditorRunningWork.AskToClose`, the open-with choice, the
open errors and a factory's question before its tab exists (Create the file?). Menus and the command
palette are popups, not dialogs, and stay app-modal.

Code that checks whether a dialog is open over its own content uses `DialogScope.Of(view)?.HasOpenDialog` besides
`App.TopRunnableView`.

### Closing safely

Use one close operation for a tab, a set of tabs, and quit. Capture stable tab IDs in visual order.
Finish pending edits and check busy editors before prompting. Give a busy editor time to finish or let
the user cancel the close. Never block the UI thread waiting for a CSV save.

1. Ask Save, Discard or Cancel for each dirty target, identifying the full path. Use the editor's own
   conflict handling. Await each requested save and stop on failure or cancellation.
2. Keep every tab alive until all agree. A discard is provisional. If a later decision cancels, the
   earlier discarded buffers are still intact. Successful saves remain on disk. Return to the tab
   needing attention.
3. Ask each session with running work (`IEditorRunningWork.AskToClose`, titled Quit or Close) before
   anything is stopped. A session that refuses releases the sessions that said yes, and its tab is
   selected. On quit, a running file job is then asked about, and its cancel releases every session
   that said yes. Finish the sessions in turn (`FinishClose`) once the job has ended. A session that
   keeps its tab releases the sessions not finished yet and is selected. A session finished before
   that stays open with its commands stopped. Every path that abandons the close releases each asked
   session exactly once, including Esc while the job stops.
4. Prevent competing commands during this operation. Recheck that each approved document still has
   the approved revision. On quit, capture the final workspace after all vetoes and before disposal. Then detach
   and dispose the targets once.

CSV formulas are [session-only](csvedit-formulas.md). Keep them across switches and terminal runs.
They do not set the file's dirty flag. Warn before a close or reload would drop populated formula
columns, even after Save. Include this warning in the close decision so that Save never promises
to preserve formulas.

### Restoring the workspace

Only launches with `--restore` persist a workspace. Without a directory it selects the default workspace,
independent of the current directory. With `.` or an existing directory it selects the independent workspace
keyed by that normalized physical starting folder. Files and `--as` cannot be combined with `--restore`.
A per-workspace lock prevents concurrent ownership, with an error on standard error and a nonzero exit.
The Alt+T menu identifies the workspace.

Store workspaces in SQLite `workspaces.db` beside settings and recent files. Queue a background save as soon as
the set of tabs changes. Update only changed rows and coalesce position changes for up to five seconds.
Flush pending changes on quit. A crash can lose recent changes. Restore browser folders, split sides and
positions, existing file tabs with their chosen editors and supported view state, the selected tab and last used permanent browser. Save only permanent browsers. Use normal editor prompts and trust checks, avoid duplicate
path aliases and leave recent files unchanged. Missing folders fall back to the launch directory. Missing files
are skipped and a missing selected tab falls back to a surviving document or browser. Do not save unsaved
content, closed file history, undo history, transient tools or running actions.

## Directory browser tab

Status: implemented. Its Windows behaviour is not verified yet.

The browser is a tab of the workspace, built as our own view. The file pickers of the standalone apps stay
on the fork's FileDialog. The two have different jobs: a picker returns one path, the browser manages files
and will keep gaining features. Share components between them, never one class with browser and picker modes.

### The tab

There is always at least one browser tab, and the browser tabs come before the documents. Its label is the name of
the displayed folder with a trailing separator, such as `docs/`, so that it does not look like a document.

Several browser tabs (decided 2026-12-19): Shift+F6 opens one before the others, so that a Find in files can stay open
while the user browses or searches elsewhere. The new tab copies the folder, cursor, sort and file type, and no find.

- **Closing:** the last browser tab stays. Close others from a document and Close all keep the first one.
- **Jobs:** a file job belongs to the browser tab that started it, and its questions and problems show only there, so that no
  question is asked twice. When that tab is closed, the job goes to the browser tab used last.
- **Labels:** with more than one browser tab, the label has the text of a Find in files, cut so that the closing quote
  shows, since tabs on the same folder would look the same.

| Action | Result |
| --- | --- |
| Ctrl+O | Toggle an independent temporary browser above the document at the current file. In a permanent browser, focus its list. |
| Ctrl+P | Open the command palette. Find and recent files is in the workspace menu. |
| Ctrl+T | Move the temporary pane to a new leftmost permanent browser tab, preserving its history, search, preview and other state. |
| F6 or click | Move focus between the temporary browser and editor. Drag the divider to resize them, with its position remembered for the run. |
| Shift+F6 | Open a new browser tab before the others, and go there. |
| Ctrl+PgUp / Ctrl+PgDn | Cycle through all tabs, including the browser. |
| Enter on a file | Open its tab, or select it when already open. |
| Esc | Cancel the innermost state first, then dismiss the temporary browser. An idle permanent browser does nothing. |
| Ctrl+F4, Close others, Close all | Never close the last browser tab. Closing the last document selects a browser tab. |
| Ctrl+Q | The regular quit path. Esc no longer exits termex. |
| Alt+T | The workspace menu, as on every tab. |
| F10 | The context menu of the item. |
| Right-click or the context menu key | Commands for the selected entries: Open with, rename, delete and so on. |
| Space, Insert, Shift+movement, Ctrl+A, Ctrl+click, Shift+click | Mark entries. Commands act on the marked entries, or on the cursor's entry when none is marked. Marks survive sort and refresh, and end with the folder. |
| Right-click on the browser tab | Copy the folder's path, Refresh, Close, Close others, Close all. |
| Item menu, palette | Copy a path of the selected entry. |

After closing a document, select a neighbouring document while any remain. Closing the last document selects the last used permanent browser. Opening a file or switching tabs dismisses the temporary browser. It supports navigation, New file, New scratchpad and Open with. File management and browser splits belong to permanent browsers. Open shell here and Run command use the browser folder when the browser is selected, otherwise the document parent.

The browser locator sits above the separator and shows the nearest Git branch or detached short commit ID, in parentheses, including for a submodule. The status follows the path, and is at the right edge while the path is typed, since the completion's border is drawn after the caret. Ctrl+G in browser and reference previews goes to an original file line within the 1 MB preview limit.

There are no OK or Cancel buttons. The tab has a path row, a find row while finding (directly below the path row, above the list), the list, and a hints row. The name find and Find in files both sit there, at the top (decided 2026-12-18). Retain path entry with
completion, search, sorting, file types, icons, modified times, and Left, Right, Alt+Left and Alt+Right.

With file operands the browser tab is present but not selected, and it lists its folder only when first
selected. It then shows the first opened file's folder with that file selected.

Searches, marks and folder history live in the view for the current process. Re-read the folder when the tab is selected and
after external commands, keeping the selection by name, then by nearest row. If the folder is gone, use the
nearest readable ancestor, then the launch directory, and say so.

### Code

| Project | Part |
| --- | --- |
| Shared.Core | Folder listing, sort order, per-platform details, and copy, move, rename, delete and new folder. No UI. |
| Shared.Tui | `FileListView`: one folder as rows it draws itself, with configurable columns, marks, selection memory, history, search, and our colours and icons. Knows nothing about tabs, documents or dialogs. |
| Termex | `BrowserView`: the path row, one or two file lists, hints and commands. |

The browser is not an IEditorSession, because it has no document to save. The workspace holds its list of browsers
next to its list of documents rather than behind a common tab contract. No document is
active while the browser is shown, so saving, closing and link history never touch a hidden one.

List folders away from the UI thread and discard results for a folder that is no longer shown. Fill in slow
details after the rows appear. Both lists of a split, and any later picker, must work as independent instances.

Carry over every hardened behaviour of the current browser, with its tests, before deleting it: selection
and scroll memory per folder, fallback for vanished folders, search cancellation and its result limit, not
following links in a recursive search, one unreadable entry not hiding the rest, hidden files listed, name
checks on rename and new folder, and refusal to rename or delete open documents or their parents.

### Features on top

- **Details:** permissions and owner on Linux, blocked status on Windows. Show only columns the platform has.
- **Formats:** Size, Modified and Mode each have a format (`FileListFormats`, Shared.Tui), chosen from the column's header
  menu or the view menu. The choices are saved in `settings.json` beside the recent-files store (`TermexSettings`). A
  missing or unknown member is the default, and a save changes only the members whose format changed, keeping the rest
  of the file. A file that is not a settings object is never overwritten, and a choice that cannot be saved still applies.
- **Column fit:** the name column is as wide as the widest name on screen plus a margin, so scrolling does not move the
  other columns for a name a little longer than those seen.
- **Extension colours and sort:** the extension of a name is in the colour of its category (`FileCategories` and
  `FileCategoryColors`, Shared.Tui), so there is no Type column. Alt+S, or a right-click on the Name header, opens the sort
  menu of Name, Type, Size and Modified (`FileListView.SortBy`, which the header click also uses). Sorting by Type shows as
  `Name (Type)` in the header, and a name find is not sorted.
- **Split:** two file lists side by side in one tab, each with its own folder, history and search. F6 opens the second and
  goes there, and F6 again closes the active one, so that F6 twice gives back the first as it was.
- **Copy, move and delete:** copy and move go from one list to the other, or to a typed folder. The workspace owns the running operation, so it continues
  while the user edits. Show progress on every tab and offer cancel. Ask about conflicts before overwriting.
  Quit asks when an operation is running. Apply the open-document check to the source of a move and to every
  overwritten target. A cancelled or failed move must never lose the source.
  Delete goes to the Trash by default (Recycle Bin on Windows, the freedesktop.org Trash on Linux); Shift+Delete deletes permanently.
  An item that cannot go to the Trash is named before the job and asked about once at its end.
- **Extract:** Alt+X unpacks the archive under the cursor into a folder the user chooses, in one of the layouts the dialog
  shows first. It runs as a file job that moves the finished result into place, and unsafe entries are left out and reported.
  The design, the rules for entries and the job are in [archive-design.md](archive-design.md).
- **Archive tab:** an archive opens as an editor tab, not as a folder of the browser. Entries are previewed, opened read-only and copied out.
  Changes to a zip, tar or tar.gz are pending until Ctrl+S, which writes a new archive and swaps it in. See the same document.

### Browser conflict handling

The job owns conflict decisions. The UI receives a snapshot of the source and destination entries and returns
decisions keyed by source path. Two marked search results can have the same destination name, so a destination
path alone cannot identify a decision. Reserve names for the whole selection, including entries with no conflict.

Check immediate destination names before making changes. Ask once for a rule when the user selected multiple
items. When reviewing a rename, show the proposed names and refuse a suffix that collides with any existing
entry, incoming name or other proposed name. Never silently number a conflicting rename. Ordinary copies into
the source folder retain their separate numbered-copy behavior.

Traverse a merge as part of execution. Transfer free entries, descend through matching directories and collect
unresolved conflicts. An explicit recursive overwrite rule covers eligible files in that merge. Otherwise an
unresolved move keeps its source until the user decides. The originating tab can present a batch for review
while the job waits, and other tabs remain usable. A pending batch accepts a subset of decisions. Keep the rest
and collect any new conflicts encountered while applying those decisions. Initial cancellation can leave all
entries untouched. Later cancellation cannot reverse completed work.

Recheck protections before acting on a decision. Renaming an existing entry to make room must use a free
name. If placing the incoming entry fails, attempt to restore the original name only when that name is free.
Report failures and preserve the paths needed to recover both entries.

### Find in files

Status: implemented. Its Windows behaviour is not verified yet (see [termex-tracker.md](termex-tracker.md)).

Alt+F in the browser finds text in the files below the folder. It is a mode of the find row, so narrowing (Enter on a
folder), Alt+Left and Alt+Right, and hiding a folder (Ctrl+D) work as in the name find. Ctrl+F and Alt+F switch
between the two modes, and the text typed in each is kept for the find session.

**Engine.** A search of our own in Shared.Core, not ripgrep. A probe (2026-12-17, 8 cores, warm cache) matched ripgrep's
counts exactly. Literals ran within about 2x of ripgrep on source trees (tens of milliseconds) and as fast on a 1.7 GB tree
of mostly binary files. Regex ran 4 to 10 times slower, under half a second on a 500 MB tree. We chose it because:
- it uses the matching of `SearchPattern`, so the preview and the editors highlight exactly what the search found;
- termex needs no extra program to be installed;
- it can reuse the find session that the name find already has.

- **Walk and read:** a parallel walk with one worker per core. On Linux it lists folders and reads files with
  `opendir`/`readdir` (`d_type`) and `open`/`pread`, because the managed APIs make several extra system calls per entry
  and per file, which halved the speed in the probe. Elsewhere it uses `FileSystemEnumerable` and `RandomAccess`. Links
  are not followed, and `.git` is never entered.
- **Text:** a file with a NUL in its first 256 KB is binary and skipped, as ripgrep does. A file that starts with a UTF-16
  byte order mark is decoded and searched as text. Other files are searched as UTF-8 bytes, and invalid bytes do not stop
  the search; a line that is shown is decoded leniently. The search is line by line, so a match never spans lines and `^`
  and `$` are the start and end of a line.
- **Matching:** each line is matched with the `SearchPattern` of the query (case, whole word and regex, as in the
  editors). A prefilter on the bytes finds the candidate lines. It may pass lines that do not match, but it must never
  drop one that does:
  - For a literal, the prefilter is the needle's UTF-8 bytes. For a case-insensitive literal, it is a byte search that is
    exact when every character the regex engine treats as equal to a needle's character is ASCII. This is derived from
    the engine once per search; otherwise the chunk is decoded and searched as text.
  - For a regex, the prefilter is a required literal taken from the pattern when one can be proven, and none otherwise.
- **Results:** files are ordered by their relative path, and each file lists its matching lines with the line number,
  the text and the match positions. There is a cap of 10,000 matching lines; when it is reached the search stops and the
  status says `first 10,000 lines`. A shown line is cut to at most 500 characters around its first match.

**Which files.** By default the search honours `.gitignore` files: those in the searched folder and below it, those
above it up to the repository's root, `.git/info/exclude`, and the global excludes file (`core.excludesFile`, or else
`$XDG_CONFIG_HOME/git/ignore`, or else `~/.config/git/ignore`). A toggle in the find row includes the ignored files.
Two fields take comma-separated globs in `.gitignore` syntax:
- Files to include: when one is given, a file must match one of them.
- Files to exclude: a file or folder that matches one is left out.

A glob without a `/` matches a name at any depth. One with a `/` is anchored to the searched folder. Hidden files are
searched, as the browser lists them.

**Rows.** The find area has two rows:
- `Text:` the field, and the `Aa`, `Word` and `.*` toggles;
- `Files:` the include globs, `Not:` the exclude globs, and the `Ignored` toggle.

Tab moves between the fields. The search starts only on Enter in a field, not while typing: editing the text, the globs or a toggle changes nothing shown until the next Enter, and Enter with the same query searches again. Enter leaves the focus in the field; Down goes to the results. The results are folder rows (as in the name find, grouped by `PathTree` but ordered by
path), file rows with their match count, and below each file its line rows: the line number and the text, with the
matches in the find colours. A line row stands for its file in marks and file commands. Left collapses a file row.
The results have no columns: while a content search shows, the list draws neither the column header nor the Size,
Modified, Mode and Owner cells, and the rows take the full width and the header's row. The name find keeps its columns.
- Right on a line row shows the preview, and Enter opens the file, at the match (decided 2026-12-18): its row is in the
  middle of the text rows, as far as the text allows, the find bar holds the query without the focus, and the match is
  selected. The preview opens without the cursor, as any preview does, and Space puts it on the match; Enter there opens
  the file at the selected match. A match beyond the 1 MB the preview shows says so in the message line.
- The text editor and mdedit go to the match (`ILineNavigation.GoToMatch`). csvedit, cfgedit and logvu open the file as
  Enter on a file row does.

**Code.**

| Project | Part |
| --- | --- |
| Shared.Core | `GlobRules`: the glob and `.gitignore` matcher. `ContentSearch`/`ContentSearchRun`: the walk, read, prefilter and match, with snapshots taken while it runs, like `FolderSearchRun`. |
| Shared.Tui | `FindRows` with file and line rows. The content mode of `FileListView`. |
| Termex | The find area's second row and toggles in `BrowserPane`, opening the preview and the editors at a line. |

### The name find and the recent files

Decided 2026-12-18: the recent files are part of the name find, not a mode or a popup of their own. Ctrl+F with an empty
field lists the recent files. With words it lists the recent files that match, then a `Found in <folder>` header and the
results of the search. Find and recent files in the workspace menu opens the same find in the current permanent browser or in a temporary browser above a document, with an empty field when it comes from a document.

**One meaning per key.** A key does the same on every row, whichever part the row is in: Space marks, Del moves to the
Trash, Ctrl+R renames. Pinning has its own key, Ctrl+B (Alt+P is a Zellij key), and so has removing a file from the
recent list, Ctrl+X, which is the list's only: in the field it is Cut. Keys that depend on the row were considered and rejected. The exception is the header rows, which are never
marked, hidden or given to a file operation, so that Del on `Found in` cannot delete the folder searched.

**One way to match.** The words match the names of the recent files as they match the found ones (`FuzzyQuery`,
`FuzzyMatch`), so narrowing, hidden folders and the file type apply to both parts too. A file that is a recent row is left out of the found rows and of their count.

**Sections.** `Recent in <folder>`, `Recent in <repository>`, `Recent elsewhere` and `Found in <folder>` are header rows
at depth 0, with their label bold in the level 2 heading blue of mdedit. `Recent elsewhere` has no folder, so its row has
no entry.

**Empty field: a tree.** `RecentTree` folds the folders with `PathTree` (folders with fewer than three files folded into
the one above, a folder whose only child is a folder merged with it, pins first).

**With words: the order of the score.** Grouping the results as a tree put weak matches above strong ones of another
folder, and a flat list scattered the files of one folder among equal scores. So the items of a section are in the
order of their score, and only neighbours are grouped (`PathRuns`): three or more items in a row below one folder become
a group, also inside a group. It is one pass with a stack of the open folders, and it never changes the order, so a
folder can have several groups; a group is identified by its folder and its ordinal. The order of equal scores decides
how well the groups come out, so it is files before folders, then the path part by part: neighbours in the tree are then
neighbours in the list. Find in files keeps its tree, as its files are in the order of their paths.

**Rows.** `RecentRows` (Termex, pure) and `FindRows` (Shared.Tui) turn the trees and runs into rows:
- A pinned file or folder has its name on a block of its own colour. The current row has an arrow and a band instead of a block. A missing file, and a missing pinned folder, is drawn faint.

**List.** The name find of `FileListView` (Shared.Tui) takes rows from its owner (`GivenSource`) and lists them above its
results. They are asked for when the words, the scope, the hidden folders or the filter change, and not as results
arrive, so the rows above do not move while a search runs. A folder can have a row in both parts, so the cursor and the
collapsed rows are kept per part. The cursor starts on the first match. The collapsed folders of the empty find are the
owner's set, kept for the process; a find with words starts with every folder expanded.

**Folders.** Enter on a folder shows it when the field is empty, and narrows the find to it when there are words, also
when it is outside the browser's folder. The groups are relative to the document's folder (Find and recent files) or the browser's, and
the search always runs below the browser's folder; the headers name both.

**The list follows the files.** A rename or move in the browser keeps the entry's place and pin, and a delete removes it.
A file removed elsewhere stays, faint.

**Paths.** Wherever a path is shown, only its last part is in the folder or file colour; the rest is in the normal
foreground.

### The fork

The browser draws its own list, as the grids of the other apps do, and adds nothing to the fork. Terminal.Gui's
TableView was rejected: its type-to-jump base class is internal, its multi-selection always includes the cursor's
row, and a long name pushes the other columns off the screen. The fork's FileDialog keeps only the changes
the pickers use.

Later, the pickers can be rebuilt on FileListView, which would let the fork drop its remaining FileDialog
changes. Keep FileListView fit for that, but add nothing to it for a picker until then.

## Hosting architecture

One Terminal.Gui application runs one workspace window. A tab contains an ordinary child View. Only the
active view participates in layout, focus and key dispatch. The browser is one of these tabs. Only genuine
modal dialogs may cover the workspace. No editor starts another application or nests a document window inside a tab.

| Component | Responsibility |
| --- | --- |
| Shared.Core | Existing text, file identity, atomic write and recent file support, plus folder listing and file operations |
| Shared.Tui | Shared tab row, file list, picker and small editor contracts, plus existing text and search controls |
| Mdedit.Tui, Cfgedit.Tui, Csvedit.Tui, Cmdr.Tui, Logvu.Tui | Document views, editor factories and standalone window adapters. cmdr and logvu are hosted as tabs too. |
| Termex | Entry point, registration, workspace, browser tab, generic text editor and foreground program runner |

Move [TabBar](../src/Shared.Tui/TabBar.cs) and [TabBarLayout](../src/Shared.Tui/TabBarLayout.cs) and their
layout tests into shared code. Use the existing modified markers, hit testing, scroll behavior and
context event in both apps. Keep dbx's connections, QueryTab, execution and close policy in dbx.

### Minimum contract

The following are proposed responsibilities. Keep the public API small until two editors exercise it.

- **Editor factory** takes a path, open or create intent and host services. It returns a ready session,
  cancellation or a diagnostic. Release partially constructed resources on cancellation or failure.
- **Editor session** owns its view and document. Expose path, dirty state, revision, busy state and
  any session-only loss warning. Notify the host when these change. Keep format-specific state private.
- **Lifecycle** includes activate, prepare to leave, deactivate, check disk, save and dispose. Save
  completes with saved, cancelled or failed only when the underlying operation has finished. Allow
  the host to await preparation and save while the UI continues pumping events.
- **Running work** (`IEditorRunningWork`, optional) is work that goes on while the tab is hidden, such as cmdr's
  commands. The host asks the session about it when the tab is closed or termex quits, and finishes or cancels it
  (see Closing safely). A session that has none is never asked. Hidden sessions are never busy: a program can run in
  the terminal while they keep their work.
- **Host services** provide UI dispatch, requests to open or navigate, close requests and status
  reporting. The host owns tab selection and prompts spanning documents. The editor owns validation,
  format dialogs, actual writes, reloads and disk conflict choices. No common mutable text buffer is
  required. A paged CSV must stay paged.

Keep inactive views mounted but hidden. Stop their UI timers and global input handlers. Let necessary
background work, such as CSV indexing, complete against the owning session. Dispatch by session ID and
generation, ignore stale callbacks and defer prompts until activation. Check the disk on activation and
before save, using each editor's existing change detection. Never reload over pending work silently.
Closing cancels outstanding work and releases timers, subscriptions, handles and temporary generations.
Memory budgets currently apply per document. Measure several large open grids together before deciding
on a workspace limit. Never evict a dirty tab to reclaim memory.

A future editor supplies a factory, a session and tests for these rules, then registers in Termex.
No runtime plugin loader or special cases in tab navigation are needed.

### Prerequisite changes by editor

All three MainWindow classes currently derive from Window. Separate their document controls and commands
from window start/stop, top-level focus checks, application-wide events and quit logic. Move timer setup
from window run events to explicit activation. Retain thin standalone windows that translate the same
requests into today's picker, replacement and quit flows. Keep CLI parsing and process exit codes in the
executables. Move internal test access with the extracted code.

**cfgedit.** Start here because Cfgedit.Tui already exists. [HostedEditor.Edit](../src/Cfgedit.Tui/HostedEditor.cs)
runs a nested window until it returns a saved result. It also pins a host schema, disables network access
and hides file and schema choices. Keep that contract for cmdr and logvu using the extracted view.
termex uses the standalone schema policy, including schema selection, remote consent and the same
registered cmdr/logvu checks. Give each tab its own SchemaSession and diagnostics. Share settings
coordination so one tab cannot write stale schema choices over another's. Preserve tree, table and
text modes, including invalid text under repair.

**mdedit.** The editor code lives in src/Mdedit.Tui. [MdeditHost](../src/Mdedit.Tui/MdeditHost.cs) currently
runs successive windows for visits. Keep that loop for standalone use. In termex a local document link
requests an open or activation, then navigation to the fragment in the live document. Same-file links
stay local. Keep a workspace history of successful Markdown link jumps with tab IDs and return positions.
Back and Forward restore those positions, skipping closed tabs. Ordinary tab changes leave link history
alone. Preserve existing handling of external URLs. Keep display mode, folds and source/rendered caret
mapping per tab.

**csvedit.** The editor code lives in src/Csvedit.Tui. Split [CsveditHost](../src/Csvedit.Tui/CsveditHost.cs)
layout negotiation from running a window. Share LayoutMemory across tabs and keep the existing layout
store. Give each grid its own CsvDocument, formula state, undo log and background jobs. Adapt the
continuation-based [save guard](../src/Csvedit.Tui/MainWindow.Save.cs) to the host's completion result.
Route file deletion and layout changes through the affected session. A cancelled layout change leaves
the original grid available. Keep disk polling and job callbacks separate so a hidden save can finish.

### Generic text

Build the first termex-owned editor with Shared.Tui.TextArea, SearchBar, Shared.Core.TextFile and
SourceText. Support selection, clipboard, undo/redo, literal tabs, find/next/previous, replace, go to
line, save and external-change handling. Display line, column, encoding and newline convention.
Highlight the syntax with Shared.Tui.SyntaxHighlighting, chosen by file name or `#!` line.

Decode strict UTF-8 or supported BOM-marked UTF-8/UTF-16. Reject invalid sequences and decoded NULs
with a clear error. Check size before reading a whole file and enforce the bound during reading too.
Start with a proposed 16 MiB text limit and measure the editor's memory footprint. This limit applies
only to the generic editor. Offer Open with for large delimited data. Keep original BOM, encoding,
existing line endings and final newline. Use the dominant newline for new breaks. New files use UTF-8
without BOM. Verify mixed-ending round trips against the actual control. Keep the saved baseline so
undoing back to it clears the dirty marker. Use TextFile's conflict checks and atomic save path.

## Running programs in the host terminal

Offer **Open shell here** and **Run command…** from both workspace and browser. Use the active document's
parent or the browser's displayed directory. Show the working directory before running. Reject a missing
directory. Run only at the user's request. Unsaved documents stay in memory and programs see disk contents.
Show that distinction when there are pending changes. Never implicitly save. The Run command field may start
with the selected file, quoted for the shell and all selected. The user sees it before it runs.

Where to run is chosen without a setting, in this order:

1. zellij, when `ZELLIJ` is set: `new-pane` with an explicit shell (without a command zellij ignores `--cwd`). For a command,
   wait for text on the screen, about two seconds at most, then type it and Enter. Focus the pane.
2. Windows Terminal on Windows: `wt -w 0 new-tab`, with the profile of `WT_PROFILE_ID`, by the `wt.exe` in the folder of the
   running Terminal, else its `WindowsTerminal.exe`, which takes the same arguments. The running Terminal is the program of the
   window that owns the console, else the nearest ancestor that is `WindowsTerminal.exe` (`RunningWindowsTerminal.Find`). A
   packaged one, and an unknown one, take the app execution alias. PowerShell gets `-NoExit
   -EncodedCommand`. cmd gets `/s /k` and the command with a trailing space, which makes Windows Terminal put the outer
   quotes that `/s` strips.
3. WSL in Windows Terminal: the same, running `wsl.exe ... sh -c`, with the Terminal found through Windows PowerShell
   (`-EncodedCommand`; one `Win32_Process` read, a walk up from the script to a `WindowsTerminal.exe` of at most eight steps
   that did not start after its child, else the one `WindowsTerminal.exe` when all running ones agree). The script writes the
   path as base64 of UTF-8 and nothing else. Its folder goes through `wslpath -u`. A found program is kept while its file
   exists. A packaged one, or any step that fails, times out or gives nonsense, gives `wt.exe` from PATH. The boot line has no double quote and no semicolon and
   decodes the script. `set -m` and a trap let Ctrl+C end the command and keep the shell.
4. The current terminal, which is also what sudo always gets.

The shell is `$SHELL` or `/bin/sh` on Linux, and on Windows the nearest PowerShell or cmd above termex, else the command
interpreter. A launcher that cannot be started, or fails before it opened anything, falls back to the current terminal. A
zellij that does not answer, or a step after the new pane that fails, is an error and nothing else is done, so a command never
runs twice. `wt.exe` still running after about five seconds counts as success. Launchers run off the UI thread with their
streams redirected. Beside termex only the folder is checked, and Open shell asks nothing. A launcher that opens nothing gives its
reason (its exception's message, or its exit code and trimmed standard error), and Open shell's question shows it as `No new tab:`
or `No new pane:` on a line above the working directory. Windows Terminal is not yet tested in a real terminal, on Windows or in WSL.
Open shell was tried once on a standalone Terminal and did not open a tab; the fix is untested. Up does not bring back the first command there.

In the current terminal, Open shell starts the interactive shell. Run command gives the command to the shell with its command
option, without `-i`, since an interactive shell would take the terminal's foreground group from termex, so aliases are not
available. Identify the shell in the prompt. Keep the executable, arguments and working directory separate. Inherit standard
input, output and error. After a one-shot command show exit status and wait for Enter so output remains readable. Leaving an
interactive shell returns immediately. The child cannot change the parent process's working directory.

The current terminal needs exclusive foreground ownership of the real terminal. The managed process machinery in
Shared.Processes serves a different use case. The fork's Driver.Suspend uses Unix job control on Unix.
It does not supply a portable run-child-and-return operation.

1. Finish pending editor input, reject re-entry and defer launch during critical writes. Capture focus
   and browser state. Pause UI polling and queue background notifications without blocking workers.
2. At a safe event-loop boundary, stop the driver's input reader and rendering, disable mouse reporting,
   bracketed paste and enhanced keyboard modes, leave the alternate screen and restore original console
   modes and cursor. Confirm exclusive handoff before starting the child.
3. Start the foreground process and wait for it. Ensure Ctrl+C interrupts the child without terminating
   termex. Verify Unix foreground process groups and Windows console control handling separately.
4. In a finally path after exit, interruption or launch failure, reacquire the terminal, restore the
   driver and input modes once, remeasure the screen, repaint completely and restore focus. Refresh
   the browser, check the active document and mark hidden tabs for a disk check on activation.
   Report launch failures in termex. If release fails, recover the UI and do not start the program.

**Feasibility gate.** Prove a reversible driver pause with a live TextArea and undo history on Linux
and Windows early. Prefer a small scoped release/reacquire API in the pinned fork. Verify that the
input reader can actually be stopped while idle. Disposing and recreating the application risks losing
view-owned undo, selections and pending jobs. If a driver cannot resume reliably, disable these actions
on that driver with an explanation until it can. Avoid embedded terminal emulation, captured output
panes and background process supervision in this version.

## Delivery and acceptance

Each step should be reviewable and leave the existing commands usable.

1. **Validate the two fork boundaries.** Exercise full-screen picker state transfer and terminal handoff
   in isolation. Test resize, repeated entry, failed launch, Ctrl+C and interactive input on real terminals.
   Record any required fork changes and pin them with the corresponding parent commit.
2. **Extract shared UI and the first editor.** Move the tab row with its dbx tests. Introduce the host
   contract through cfgedit. Run standalone and hosted tests, including cmdr/logvu's fixed-schema rules.
3. **Build the workspace with Text and cfgedit.** Test dispatch, path aliases, duplicate names, focus,
   cancelled opens, undo across switches and close-all cancellation after a discard and a successful save.
4. **Extract mdedit and csvedit separately.** Run each standalone suite. Test Markdown links into dirty
   tabs, two config schemas, a CSV save completing off-screen, cancelled layout selection and formula
   survival. Close a busy tab and verify no late callback reaches another tab.
5. **Wire in the browser.** Test repeated visits, back/forward, sorting, search,
   resize, disappearing directories and guarded file operations. Verify existing one-shot pickers.
6. **Integrate terminal actions and ship.** Run a foreground program that modifies one clean and one
   dirty document. Check conflict prompts, scroll, focus, undo and restored mouse and keyboard input.
   Exercise repeated handoffs and normal exit in Linux and Windows terminals. Add termex to Cmdr.slnx
   when its project is created, then include it in publishing, smoke tests and user documentation.

The browser tab then replaces the modal browser in these steps:

1. Folder listing and file operations in Shared.Core, then FileListView in Shared.Tui, with the ported tests.
2. The single-list browser tab. Remove the modal browser, then the browser-only code in the fork.
   Update [termex.md](termex.md).
3. Platform details as columns.
4. The split.
5. Copy and move between the lists.
