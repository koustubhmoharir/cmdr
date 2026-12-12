# termex design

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
| `termex` | Show the full-screen browser in the launch directory. |
| `termex folder/` | Browse that directory. |
| `termex file …` | Open in argument order, select the first successful tab and seed the browser at that file. |
| `termex --as text file` | Explicitly select an editor for one file. Also accept `md`, `cfg` and `csv`. |

Accept a directory only as the sole operand. Resolve relative command-line paths against the launch
directory. Browsing never changes the process working directory. Report individual open failures and
keep successful tabs. With no successful opens, show the browser. A missing file in an existing folder
offers Create or Cancel. New file in the browser takes a name and uses the same flow. Create an in-memory
document and write only on explicit save. If the target appears meanwhile, check for conflicts first.

### Choosing an editor

Register built-in editors at startup. Give each a stable ID, display name, filename matcher and open/create
factory. The browser's **Open with** and the command line use the same registry. Match filenames without
regard to case. Apply explicit choices first, then these defaults.

| Match | Editor |
| --- | --- |
| `.md`, `.markdown`, `.mdown`, `.mkd` | mdedit |
| A match from `Cfgedit.Core.Model.Formats.ForPath`, including `.env.local` and XML project files | cfgedit |
| `.csv`, `.tsv`, `.tab` | csvedit |
| Remaining supported text, including `.txt`, source code and extensionless files | Text |

Use the existing format rules inside a selected editor. A CSV dialog's inclusion of `.txt` is useful for
manual opening, but too broad for automatic selection. A file starting with a brace need not be config.
If future matchers overlap, ask the user to choose. Preserve cfgedit's repair mode for malformed config.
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

| Action | Proposed binding or gesture |
| --- | --- |
| Show browser | Ctrl+O |
| Previous / next tab, wrapping | Ctrl+PgUp / Ctrl+PgDn |
| Activate tab | Left-click its header or choose it in the tab list |
| Close tab | Ctrl+F4 |
| Copy a path, Close, Close others, Close all | Right-click a header, targeting it without selecting it |
| Copy a path of the active file | Shift+F1, in a menu under its header |
| Save active document | Ctrl+S |
| Workspace menu including tab list, browser, recent files and terminal actions | Click the `termex ▾` title on the tab row or press F10 |
| Quit workspace | Ctrl+Q |

Offer all tab commands in the workspace menu for terminals with limited key reporting. Keep Alt+digits
for Markdown folds and Ctrl+W for word deletion in TextArea. Never treat an indistinguishable Esc as
a tab switch. Check the proposed keys against all editor modes during extraction.

A modal dialog or popup receives input first. Otherwise the host handles workspace keys once, then the
active editor handles its own keys. Esc stays local. Each editor can finish or reject a pending inline edit
before leaving. Invalid input keeps focus and shows the reason. Switching tabs never asks to save the file.
Remember the focused child, selection, scroll, mode and local search state for each tab. On close select
the tab to its right, or the one to its left if last. Closing an inactive tab preserves the active tab.
Closing the final tab shows the browser. Esc there exits if there are no documents.

### Closing safely

Use one close operation for a tab, a set of tabs, and quit. Capture stable tab IDs in visual order.
Finish pending edits and check busy editors before prompting. Give a busy editor time to finish or let
the user cancel the close. Never block the UI thread waiting for a CSV save.

1. Ask Save, Discard or Cancel for each dirty target, identifying the full path. Use the editor's own
   conflict handling. Await each requested save and stop on failure or cancellation.
2. Keep every tab alive until all agree. A discard is provisional. If a later decision cancels, the
   earlier discarded buffers are still intact. Successful saves remain on disk. Return to the tab
   needing attention.
3. Prevent competing commands during this operation. Recheck that each approved document still has
   the approved revision. Then detach and dispose the targets once. Quit also closes the browser.

CSV formulas are [session-only](csvedit-formulas.md). Keep them across switches and terminal runs.
They do not set the file's dirty flag. Warn before a close or reload would drop populated formula
columns, even after Save. Include this warning in the close decision so that Save never promises
to preserve formulas.

## Full-screen directory browser

Extend the picker in [OpenFileDialog](../src/Shared.Tui/OpenFileDialog.cs). The existing editors start
with RecentPicker and can invoke that dialog. termex goes directly to the directory listing. Recent files
is a separate command using RecentPicker and a termex-specific RecentFiles store. Record successful
opens and first saves. Choosing a recent file leaves the browser where the user left it.

The browser covers the whole terminal, including tabs and hints. It is one workspace screen with its own
focus. Enter on a directory descends, Left goes up, Alt+Left and Alt+Right navigate history. Enter on a file
opens or activates its tab. Esc returns to the same editor. Ctrl+Q takes the regular quit path. Show all
files initially. Retain the picker's path entry, search, sorting, file types, icons, modified times and
keyboard navigation. Include Open with, New file, Refresh and terminal actions in the browser menu.
Preserve new-folder, rename and delete with existing confirmations. Block rename or delete of open
documents and their parent directories through the browser, with a message identifying the affected tab.

**Persistence means the lifetime of this termex process.** Save state on both accept and cancel. Switching
tabs, opening a link or picking a recent file must not reset it. Provide an explicit Reveal active file
command to navigate to the document's folder and select it. No saved workspace, directory history or
unsaved buffers on disk in the first version.

The current wrapper creates and disposes an OpenDialog per call. The Terminal.Gui fork already remembers
selection and viewport per folder in FileDialog.SelectionMemory and keeps back/forward stacks in
FileDialogHistory. Both belong to the dialog. Merely passing the last directory to Ask loses this state.

- Factor the shared styling into a reusable setup method. Keep existing Ask callers and their one-shot
  behavior. Add an opt-in full-screen mode with workspace actions and a session-owned browser state.
- Add a narrow capture/restore API to the fork for the private navigation state. Store folder paths,
  history entries, selected names with fallback row and scroll offsets, sort direction and column,
  file filter, search text and focus. Capture the current folder too. Store plain data only. Cancel
  outstanding searches when hidden and ignore results from a previous visit.
- Re-enumerate on show and after external commands. Reapply sort and filters before restoring selection
  by name, then fall back to the closest row. Clamp the viewport to the new dimensions. If the directory
  vanished, try the nearest accessible ancestor and then the launch directory. Explain the fallback and
  allow path entry even if neither works. Keep open failures in the browser with its state intact.
- Keep the browser independent of document-specific dialogs such as schema selection. Those dialogs
  must never change the workspace's directory or history.

## Hosting architecture

One Terminal.Gui application runs one workspace window. A tab contains an ordinary child View. Only the
active view participates in layout, focus and key dispatch. The browser and genuine modal dialogs may
cover the workspace. No editor starts another application or nests a document window inside a tab.

| Component | Responsibility |
| --- | --- |
| Shared.Core | Existing text, file identity, atomic write and recent file support |
| Shared.Tui | Shared tab row, picker and small editor contracts, plus existing text and search controls |
| Mdedit.Tui, Cfgedit.Tui, Csvedit.Tui | Document views, editor factories and standalone window adapters |
| Termex | Entry point, registration, workspace, browser session, generic text editor and foreground program runner |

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
No syntax engine is required initially.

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
Show that distinction when there are pending changes. Never implicitly save or substitute filenames
into shell text.

Open shell starts the configured interactive shell, falling back to the platform shell. Run command
passes the user's explicit command to a platform interpreter using its command option. Use POSIX sh
and Windows cmd for command strings and identify the interpreter in the prompt. Keep the executable,
arguments and working directory separate. Inherit standard input, output and error. After a one-shot
command show exit status and wait for Enter so output remains readable. Leaving an interactive shell
returns immediately. The child cannot change the parent process's working directory.

This needs exclusive foreground ownership of the real terminal. The managed process machinery in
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
5. **Wire in the browser.** Test accept and Esc across repeated visits, back/forward, sorting, search,
   resize, disappearing directories and guarded file operations. Verify existing one-shot pickers.
6. **Integrate terminal actions and ship.** Run a foreground program that modifies one clean and one
   dirty document. Check conflict prompts, scroll, focus, undo and restored mouse and keyboard input.
   Exercise repeated handoffs and normal exit in Linux and Windows terminals. Add termex to Cmdr.slnx
   when its project is created, then include it in publishing, smoke tests and user documentation.

The main decisions to review before implementation are session-only browser persistence, the proposed
workspace keys, the generic text size limit and the extra warning for losing CSV formulas.
