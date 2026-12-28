# csvedit design (proposal)

> csvedit has no executable of its own: it is shown in a termex tab. The parts below about its command line, its start screen, its
> recent-files picker and its title bar record the original design. [csvedit.md](csvedit.md) describes the current behaviour.

csvedit is a .NET 10 terminal viewer and editor for CSV and TSV files on Windows and Linux. It is built next to cmdr,
logvu, cfgedit, mdedit and dbx, uses the repository's Terminal.Gui fork, and follows mdedit's patterns: the recent-files
picker, Ctrl+O, the title bar, the hints line and the message line, the command palette, exact saving, the
external-change check and the unsaved-changes flow.

A file opens as a **grid**: column headers, row numbers, one line per record, columns sized from their content. The
cursor is a cell. F2 or Enter edits the cell in place, and nothing changes until the edit is committed. Rows can be
added, duplicated, moved and deleted. Ctrl+S writes the file, copying every byte the user did not change.

It has two references:

- **mdedit** (this repository): the application shell, the file layer, the save and reload rules, the key and mouse
  conventions, the engineering rules, the doc / tracker / milestone workflow.
- **The SheetKraft CSV editor** (`SheetKraftWebV3/Controllers/CsvEditController.cs`, `WebClient/src/views/frames/CsvEdit.tsx`,
  and the `CodeKraft/dotnet/CsvPaging` library with its ~300 tests; commits `306f2cda3`, `bba7a44d6`): the CSV reading and
  writing core, the byte-for-byte preservation rules, the limits that keep memory bounded, the import settings, search /
  count / replace, and the treatment of malformed, truncated and over-wide rows.

What is **not** taken from SheetKraft: everything that exists because it is a web server (sessions, the working copy in
`App_Data`, striped locks, download tokens, file grants), the fixed page of 1,000 rows, the rule "page only when saved",
and rows marked red until Save. A local terminal app can index the file, scroll it freely and keep edits in memory
across the whole file.

Sections marked **Assumption** are my choices where neither reference decides; they are collected again at the end.

## Guiding rule: the file is the document

CSV files are diffed, imported by other tools and re-read by Excel, so csvedit never rewrites what it did not need to.

- Opening a file and saving it without edits writes the same bytes. Saving after edits writes every unchanged record
  byte for byte, and in a changed record every unchanged field byte for byte from its span (quotes, padding and all),
  with the record's own terminator (CsvPaging's `RawRow` / `EditedRow`).
- Inherited from CsvPaging's writer: a bare CR is never merged with a following LF; a record with no text is written as
  `""` so it does not vanish; a file that ends without a terminator still does after an edit of its last row; the
  hidden fields after the field limit and the cut part of a truncated value are copied raw.
- **Assumption — quoting style.** An edited field keeps its original quoting: a field that was quoted stays quoted even
  when the new value would not need it. A field that was bare is quoted only when the value needs it (delimiter, quote,
  CR, LF). New rows follow the file: when every field of the sampled rows is quoted, new fields are quoted; otherwise
  only when needed. (CsvPaging today quotes only when needed; this is an extension.)
- No normalisation of any kind: no trimming, no re-quoting of untouched fields, no newline conversion, no type
  conversion. Every value is text. `007`, `1e5` and `=SUM(A1)` stay as written.
- Saving goes only through `AtomicFile` (see Saving), and the written bytes are verified afterwards.

## What is reused

| From | Used for |
|---|---|
| SheetKraft `CsvPaging` (ported, see below) | Encoding detection and validation (UTF-8, UTF-8 BOM, UTF-16 LE/BE with BOM), newline detection, delimiter suggestion, record reading from byte offsets with field spans and bounded memory, physical lines for the preview, range-replacing writes, search, count, whole-file replace |
| `Shared.Tui.Grid` (`DataGrid`, `GridLayout`, `CursorRow`; dbx's grid, moved in M0a) | The grid: header, gutter with row numbers, column widths, striping, the cursor row, frozen columns with `┃`, column selection by header click, search highlights |
| Shared.Tui | `RecentPicker` (with the Open file dialog), `Confirm`, `HintsLine`/`KeyHints`, `SearchBar`, `CommandPalette`, `FilePathMenu`, `Osc52`, `TextArea` (multi-line cell editor), `RowStripe`, `DisplayWidthSetup`, `BarColors` |
| Shared.Core | `AtomicFile`, `FileIdentity`, `RecentFiles` (store `csvedit/recent.json`), `SearchPattern`/`SearchHistory`, `DisplayWidth` |
| SheetKraft `csvx` (Go) | The check that a file starting with a ZIP (`.xlsx`) or OLE (`.xls`) signature is a workbook, with a message that asks for the CSV file instead of reporting garbage |

### Porting CsvPaging

`CodeKraft/dotnet/CsvPaging` is already .NET 10, has no dependencies, and is the hardened part of the SheetKraft editor.
It is ported into `Csvedit.Core` with **all** its tests (including the differential tests against the reference parser
and the opt-in benchmarks), as dbx ported SheetKraft's secret placeholders. Then these changes, each with tests:

1. **Limits become parameters** (`CsvLimits` → a `CsvReadOptions` record) with the SheetKraft values as the library
   default. **Assumption:** csvedit raises the field count to 1,000 (SheetKraft: 100) and keeps 32,767 characters per
   value and 1 MiB per quoted value.
2. **The writer writes to a `Stream`** instead of a temp file plus `File.Move`, so the save goes through `AtomicFile`
   (cfgedit rule: saving only through `AtomicFile`). The temp-file path stays for the tests that compare the two.
3. **Quoting preserved** for edited fields and new rows (see the guiding rule).
4. **Workbook signature** check, from `csvx`.

The SheetKraft copy stays where it is; the two are not kept in sync automatically. (Licence: no problem, user
2026-12-07.) `CsvSearch`'s matching moves to Shared.Core (see Sharing the grid, search and filter with dbx); the ported
`Scan`, `Count` and `ReplaceAll` use it from there.

### Sharing the grid, search and filter with dbx

Decision (user, 2026-12-07): the grid is reused, and its search (and later its filter) is usable in dbx too.

dbx's result grid already does most of what csvedit's grid needs and carries a lot of reviewed behaviour (widths through
`DisplayWidth`, frozen columns, the cursor row, striping, wheel and click handling, column selection, search
highlights, scroll-to-cursor). Duplicating it would split a hardened piece in two (memory rule: no simplified copies).

Done in M0a: `GridLayout`, `CursorRow`, `GridPosition` and dbx's `ResultGrid` (renamed `DataGrid`) are in
`Shared.Tui.Grid`, behind a data interface; the column selection is `GridColumnSelection`, and the view shows an
`IGridModel` (layout, position, selection):

```csharp
public interface IGridData
{
    int ColumnCount { get; }
    int RowCount { get; }
    string Header(int column);
    string CellText(int row, int column);   // display text before fitting, one line
    string FullText(int row, int column);   // the value viewer and copy
    bool IsDim(int row, int column);        // dbx: NULL
    bool IsRightAligned(int column);        // dbx: numeric
}
```

dbx implements it with `ResultGridData`. Rows are `int`: 2^31 records is a file of 100 GB or more, which csvedit
refuses with a message rather than widen every row index. csvedit adds, when it needs them: per-cell styles beyond
dim (edited, missing, truncated, malformed: `IsDim` becomes a style enum then), a rectangular selection, and a
gutter text supplied by the data (inserted-row and malformed marks).

**Search, shared by both apps** (M0b). Decision (2026-12-07, after reading the code): the matcher stays the shared
`SearchPattern` with the SearchBar's options (case, whole word, regex, with its timeout and linear engine), the same in
every app. SheetKraft's exact / prefix / suffix modes are written as regexes (`^x$`, `^x`, `x$`) rather than added to the
bar of all five apps.

- `Shared.Tui.Grid.GridSearch`: dbx's `GridSearch` moved, over `IGridData`: a cell matches by its full text, and a dim
  cell never matches; the walk checks a `CancellationToken` so that a source reading from disk can run it in the
  background.
- `Shared.Tui.Grid.GridSearchController`: dbx's `ResultSearch` moved, behind a host interface (bar row, focus, message,
  the shown model, highlights, redraw). dbx's results pane and csvedit's window both host it, so the two apps get the
  same keys and options. A background path (the walk off the UI thread, posting the result with the version it started
  for, Esc cancelling) and Count are added when csvedit's document needs them (M4).
- In the CsvPaging port, `CsvSearch` gives way to `SearchPattern` plus a column scope; Replace (M6) adds
  `SearchPattern.Replace`, with `$1` groups for a regex.

**Filter, shared later (after the first version).** A filter shows only the rows that match, as SheetKraft's search
does: an `IGridData` over the source that maps view rows to source rows. The match list is built in the background
and stored in bounded memory (runs of row numbers, written to a temp file past a budget). Editing
in a filtered view edits the source row. Built in Shared.Tui and enabled in both apps in the same milestone.

**Filter (M7): accepted by the user, 2026-12-08.**

- **Turning it on.** In the search bar, Alt+T (now the menu of termex; choose a free key from keybindings.md when this is built) toggles **Filter** (a fourth toggle, shown only by the hosts that enable it:
  csvedit and dbx). While it is on, the grid shows only the rows with a match of the bar's pattern in the search scope
  (the selected columns, or all). The palette has "Filter rows" and "Show all rows". The filter stays on when the bar
  closes; the title says `filtered: 1,204 of 48,311 rows` (`filtering… 310 so far` while it is built). Alt+T again, or
  "Show all rows", ends it, keeping the cursor on the same source row.
- **Building.** A background walk (csvedit: over a document snapshot, like Count; dbx: over the result rows) yields the
  matching source rows in order; the view grows as they arrive, and Esc stops the walk (the rows found so far stay). The
  rows are kept as runs `(first, count)`; past a budget (**Assumption:** 8 MB of runs) they go to a temp file, so memory
  stays bounded on a file where every other row matches.
- **Shared pieces** (`Shared.Tui.Grid`): `RowFilter` (the runs, view row ↔ source row by binary search over prefix
  counts), `FilteredGridData : IGridData` over the source data, and the filter's state in `GridSearchController`. The
  match walk is the host's (an async source of matching row numbers). `IGridData` gains `RowNumber(row)` so that the
  gutter shows source row numbers (1-based, as now) in a filtered view.
- **A snapshot of the matches, as a spreadsheet filter.** An edit that makes a visible row stop matching does not hide
  it; changing the pattern or the scope, Enter in the bar, or the palette's "Refresh filter" runs the filter again
  (not F5, which runs the query in dbx). **csvedit edits in a filtered view:** cell edits,
  Delete, Ctrl+X and paste of one row work on the source rows shown. Insert and Duplicate add the new rows after their
  source row, and they are shown. Delete rows removes them from the view. Move rows (Alt+Up/Down) and a paste of more
  than one row are refused while filtered (which rows they would cross is not visible). Undo and redo of a row operation,
  a consolidation or a reload run the filter again.
- **Within the filter** (user, 2026-12-08: "the rows in the filter" means every row the filtered view holds, the whole
  match list, not the rows on the screen): F3 / Shift+F3 and Count visit the filtered rows only; copy copies the
  filtered rows of the selection (a selection over view rows 1–500 copies those 500 source rows, skipping the hidden rows
  between them); Ctrl+G takes a source row number and says `Row 1,204 is hidden by the filter` when it is not shown;
  Replace covers the filtered rows (the engine gets a row set instead of a range: an extension of `ReplaceScope` and of
  `ReplaceAll`'s record range). A row edited so that it no longer matches stays in the view until the next refresh, and
  these commands still include it.
- **Saving** is unaffected: the filter is a view.

## Projects

| Project | Contents |
|---|---|
| `src/Csvedit.Core` | No Terminal.Gui. The CsvPaging port (`Csvedit.Core.Csv`), the layout settings, the record index, the page cache, the edit overlay and undo, the save plan, search / count / replace, copy and paste formats. |
| `src/Csvedit` | The `csvedit` executable: Program, host, main window, the grid adapter, the cell editors, dialogs. |
| `tests/Csvedit.Core.Tests`, `tests/Csvedit.Tests` | The ported CsvPaging tests, index, overlay, undo and save tests with exact expected bytes; key and mouse handling with the fake driver; host and program tests. |

Changes elsewhere: add the projects to `Cmdr.slnx`, add `csvedit` to `publish.ps1`, link `docs/csvedit.md` from the
README.

## Command line

```
csvedit <file>
csvedit                     # recent-files picker with Ctrl+O Open file
csvedit --version
```

Any file opens; the picker's file dialog lists `.csv .tsv .tab .txt` first, then any file. A path that does not exist
asks "Create <name>?" (Create is the default) and opens an empty unsaved document with one empty header cell; the file is
written on the first save and the folder must exist. New files are UTF-8 without a BOM, comma-delimited (tab for
`.tsv`/`.tab`), with the platform's newline (as mdedit). A file that cannot be read or decoded is reported on stderr
with exit code 1 (from the picker: in the picker). Usage errors exit 2.

**Assumption:** no options for delimiter, header or encoding on the command line in the first version; they are set in
the Layout dialog and remembered per file.

## Opening a file: layout

From SheetKraft's import settings. A file's **layout** is:

- **Delimiter**: `,` `\t` `;` `|` or any other BMP character except quote, CR and LF (ASCII only for UTF-8, as
  CsvPaging requires). Suggested by `SuggestDelimiter` over the first lines; `.tsv`/`.tab` suggest tab.
- **Lines to skip**: physical lines before the data (report titles, export banners), 0 by default. They are kept byte for
  byte and never shown in the grid, only in the Layout dialog's preview (user, 2026-12-07). The palette-only command
  **Edit skipped lines** opens them in the multi-line editor (`TextArea`); committing replaces them as one undo step and
  sets the skip count to the number of lines committed. The text is written as is (no CSV quoting), and the last line
  gets the file's newline so that the data's first record still starts a line. Not offered when the skip count is 0;
  to add lines, raise the count in the Layout dialog first.
- **Header**: whether the first record after them is a header. **Assumption:** on by default. A header's cells name the
  columns and can be edited. The grid always shows spreadsheet letters and column types. A fixed second line
  shows the editable names when the CSV has any.

**When the guess is used without asking** (user, 2026-12-07). A file with a recorded layout (see below) opens with it,
no questions. Otherwise csvedit guesses the delimiter (skip 0, header on) and opens the file with the guess directly
only when both hold:

- the first 100 records read with the guess (all of them, if the file has fewer) have the same number of fields, and
  none is malformed; and
- the file is smaller than 64 MB (**Assumption** for "a reasonable limit"; the same threshold as the in-memory
  snapshot).

Otherwise the Layout dialog opens first, prefilled with the guess, showing the preview with each line's field count so
the problem is visible (for example a title line with one field above a 9-field table suggests lines to skip). OK opens
the file with the chosen layout; Esc goes back to the picker, or exits when the file was given on the command line.
A layout accepted in the dialog is recorded, so the file opens directly the next time.

Alt+L opens the **Layout dialog** at any time: the three settings and a preview of the first 20 physical lines, skipped
lines dimmed and the header line bold (as SheetKraft's preview). OK re-reads the file with the new layout. Changing the layout with unsaved edits asks Save / Discard / Cancel, because
edits are tied to the records as they were split.

**Assumption:** the layout is remembered per file (by full path) in `csvedit/layouts.json`, next to `recent.json`, with
the frozen columns and any column widths set by hand; the last 200 files are kept.

Encoding: UTF-8 (with or without BOM) and UTF-16 with a BOM, as CsvPaging. Invalid UTF-8 or unpaired surrogates refuse
the file with the byte offset of the problem (CsvPaging's message). **Assumption:** no legacy code pages (Windows-1252)
in the first version.

## Document model (Csvedit.Core)

### Record index

The file is never loaded whole. On open a background scan reads it once with CsvPaging's record reader and keeps a
sparse index: the byte offset of every 256th record (8 bytes per 256 records; a 10-million-row file needs ~300 KB). The
grid shows the first page as soon as it is read; the title says `indexing… 1.2M rows` and the scroll position is
approximate until the scan ends. The grid samples the first 100 data rows for column types. Integer and Number values are right-aligned. The scan is cancelled when the file is closed or re-read, and its
results carry the document version (engineering rule: background work posts to the UI thread and stale results are
dropped).

Rows on screen come from a page cache: pages of 256 records, read from the nearest index entry with `ReadRecords`,
least recently used dropped beyond a memory budget (**Assumption:** 64 MB of field text). Row → page is a division,
so scrolling, PgDn, Ctrl+End and Ctrl+G are immediate once the scan has passed the row.

### Snapshot

Edits refer to the bytes of the file as it was opened, so the saving pass must read those bytes even if the file
changes on disk meanwhile. At the first edit csvedit takes a snapshot: it checks that the file's stat and identity are
still those of the scan (otherwise it reloads first, and the edit is not applied), then copies it, into memory up to
64 MB, to a temp file in the user cache folder above that (**Assumption**; deleted on close and at the next start).
From then on reads come from the snapshot. A view-only session never copies anything.

### Edit overlay

The document is the snapshot's records plus an overlay, the shape CsvPaging's `ReplaceRanges` writes in one pass:

- **Row sequence:** a piece list of runs of original records `[a, b)` and inserted rows. Row number → piece is a search
  over prefix counts. Deleting, inserting, duplicating and moving rows split pieces; nothing is copied.
- **Edited cells:** per original record index, a `string?[]` (null = the original field, raw). An inserted row holds its
  values.
- **Missing cells:** a row with fewer fields than the widest row shows the rest as missing (dim `·`, as cfgedit's table
  editor). Editing a missing cell appends the fields up to it, empty between. Rows are never padded otherwise.
- **Malformed records** (an unclosed quote, a quoted value over the limit) are shown as CsvPaging returns them, split as
  a physical line, with a `⚠` in the gutter and the reason on the message line; they are editable, and an edited one is
  written well-formed. **Truncated values** (over 32,767 characters) show `…✂`, are read-only (cfgedit rule: a value an
  editor cannot represent exactly is read-only, with a hint), and are written raw. **Hidden fields** past the field limit
  show `+k` after the last column and are written raw; such a row cannot gain or lose columns.

### Bounded memory under any edits

Decision (user, 2026-12-07): memory stays bounded whatever the edits are, not only whatever the file is. The overlay and
the undo history would otherwise grow with every edit (a replace over 10 million cells, or a million single edits), so
both live in memory only up to a budget and the rest goes to temp files in the user cache folder. (Refined 2026-12-07:
no spill file for values; generations alone keep the bound, see `csvedit-architecture.md`.)

- **Generations.** When the overlay's in-memory structures (piece list, edited-row map, undo steps) pass the budget
  (**Assumption:** 32 MB), csvedit *consolidates*: it streams the current document (base + overlay) into a new base file
  with the save writer, builds its sparse index during the same pass, and starts a new, empty overlay on it. The old
  generation (its base, its overlay and its undo steps, serialised) stays on disk. A consolidation runs in the background
  with a progress message and blocks editing while it runs, never viewing.
- **Bulk operations are generations.** An operation that would change more than the budget allows in one step (a replace
  across the file, a large paste) is executed as a consolidation directly: the source is streamed through the
  operation into a new generation. Its undo step is "go back to the previous generation", so it costs no memory and no
  per-cell bookkeeping. This removes the need for a cap on replace.
- **Undo across generations.** Undoing past a generation's first step reloads the previous generation's overlay from
  disk (it was within the budget when it was written) and switches the base back; redo goes forward the same way.
- **Disk.** The temp files grow with edits. They are deleted on save (the saved file becomes the only base, history
  kept only for the current generation, see Undo), on close and at the next start. **Assumption:** when they pass a disk
  budget (default 4 GB or the free space less 1 GB, whichever is smaller), the oldest generations are dropped and the
  message line says how far back undo now goes.
- **Everything else** is bounded already: the page cache, the sparse index (a few bytes per 256 records per
  generation), the in-memory snapshot (≤ 64 MB). Copy of a selection is capped at 64 MB of text, with a message; a filter's
  match list (later) is kept in runs of row numbers and written to a temp file past a budget.

A property test checks the bound: random operations, including bulk ones, on a generated file run under a process
memory ceiling and must save to the same text as a plain in-memory model.

### Undo

One history for the session, kept until the file is closed or reloaded. Each user action is one step: a cell commit, a
paste of a block, a row operation, a replace, an edit of the skipped lines. A reload from disk while clean is a step
too (as mdedit): the old content stays as a generation on disk. Dirty means the document differs from the file as last
loaded or saved, after undo / redo, not that edits were made. **Assumption:** saving keeps undo within the current
generation only (older generations are deleted), so Ctrl+Z after a save can go back to before it only as far as the
current generation reaches.

### Save plan

Saving turns the piece list into sorted, non-overlapping `CsvRangeEdit`s (runs of untouched records produce no edit at
all, so they are copied as one byte range) and streams the current base through `ReplaceRanges` into `AtomicFile`.
After a consolidation the base is a temp file, so its unchanged bytes are the original file's bytes copied through
the writer; the byte-for-byte guarantee holds across generations because consolidation uses the same writer. After the
save the written file becomes the new base, the overlay is empty and the index is rebuilt from the save's deltas
without a rescan where possible (CsvPaging's `ShiftOffset`).

## Screen

```
orders.csv *                                          row 1,204 / 48,311   col 3 / 9
  #   ┃ id     ┃ customer          │ date       │ amount │ status    │ note
1203  ┃ 10442  ┃ Acme Ltd          │ 2026-11-02 │  120.00│ shipped   │
1204  ┃ 10443  ┃ Brightside & Co   │ 2026-11-02 │   99.50│ pending   │ call ↵ first
1205  ┃ 10444  ┃ Café Nord         │ 2026-11-03 │ 1450.00│ shipped   │ ·
1206 ⚠┃ 10445  ┃ "Unclosed, quote  │ 2026-11-03 │        │           │
…
customer: Brightside & Co
F2 Edit  Alt+; Row  ^D Dup  Alt+Del Delete  ^F Find  ^C Copy  Alt+L Layout  ^S Save  ^Q Quit
```

- **No pane border**, as mdedit: the grid takes every column between the title bar and the message line.
- **Title bar:** the file name, ` *` while dirty. A click on the name opens the file path dialog (`Copy file path…` in the palette), as mdedit.
- **Header row:** the column names, kept at the top. A click selects the column (dbx), which scopes Find and Replace.
- **Gutter:** the data row number, 1-based, after the header and the skipped lines (**Assumption**: data rows rather than
  physical lines; Ctrl+G accepts both, `1204` and `L1210`). `⚠` marks a malformed record, `+` an inserted row.
- **Cells:** one line each. A line break in a value shows as a dim `↵`, a tab as `→`, other control characters as their
  Control Pictures (`␀`); widths through `DisplayWidth`, never splitting a grapheme, long values cut with `…`. Edited
  cells get a tinted background until saved (SheetKraft's yellow, as a theme colour), missing cells a dim `·`.
- **Columns:** width from the sample, capped at 40 (dbx's `MaxColumnWidth`), at least the header's width up to that cap.
  Click a header separator or press Alt+Z to freeze through the current file column.
- **Message line:** the cursor cell's column name and full value (`customer: Brightside & Co`; a long or multi-line value
  is cut, Ctrl+Enter shows it whole), as cfgedit's table editor's detail line. Messages replace it for a few seconds. Its right
  part is the ` [read-only]` mark when the file cannot be written, then the cursor's row and the row count (`indexing…` while
  the scan runs) and its column.
- **Hints line**, per state.

## Keys

The grid always has the focus outside dialogs and editors. **No letter keys act on the grid**, so that typing can start
an edit (see Cell editing).

| Key | |
|---|---|
| Arrows, PgUp/PgDn, Home/End, Ctrl+Home/End | Move the cursor cell; Home/End to the first / last column, Ctrl+Home/End to the first / last row |
| Shift + the moves | Extend a rectangular selection; Ctrl+A selects the active area and keeps the current cell; a click on the gutter selects the row |
| Ctrl+Up/Down | Scroll one row, keeping the cursor (mdedit) |
| Tab / Shift+Tab | Next / previous cell, wrapping to the next row |
| Ctrl+G | Go to row (and optionally `:column`, by number or name) |
| F2, Enter | Edit the cell in its inline field, with the value; double-click too |
| Typed character | Open the inline field with the value replaced by that character (spreadsheet style); nothing changes until Enter |
| Shift+F2 | Edit the cell in the multi-line editor (`TextArea` dialog); also what F2 offers on a value with a line break |
| Ctrl+Enter | Show the cell's whole value (read-only dialog, as dbx's `ValueDialog`) |
| Delete | Clear the selected cells (one undo step) |
| Alt+; / Alt+Shift+; | Insert an empty row below / above the cursor's row |
| Ctrl+D | Duplicate the selected rows below them (SheetKraft's Duplicate) |
| Alt+Delete | Delete the selected rows. Alt is for rows and Ctrl for columns, as in scratchpads |
| Ctrl+Delete | Delete the selected columns or the current column |
| Alt+Up/Down | Move the selected rows (cfgedit's table editor) |
| Ctrl+C | Copy the selection as tab-separated text (Excel's clipboard format; values with tabs or line breaks quoted); OSC 52 and the application clipboard |
| Alt+C | Copy the selection as CSV in the file's delimiter and quoting |
| Ctrl+X | Copy, then clear the cells |
| Ctrl+V, terminal paste | Paste a block at the top left cell of the selection, or at the cursor, a single value into every selected cell, and leave the block selected: tab-separated when the text has tabs, else the file's delimiter; rows beyond the last row are added; one undo step. A paste that would change truncated or hidden fields is refused |
| Ctrl+F; F3 / Shift+F3 | Find (SearchBar) in the selected columns or all; the match's cell is selected and scrolled into view. Runs in the background past the loaded pages, Esc cancels |
| Ctrl+R (Ctrl+H where the terminal tells it from Backspace) | Replace (see Search and replace) |
| Alt+F | Switch areas or create the first formula column |
| Alt+Z | Toggle freezing through the current file column |
| Alt+Shift+F | Toggle the formula divider independently |
| Alt+Shift+Left / Right | Move the divider by a column width |
| Alt+L | Layout dialog |
| Alt+Left/Right | Narrow / widen the cursor's column by one, remembered for the file (**Assumption**: dbx has no width keys) |
| Ctrl+Z / Ctrl+Y | Undo / redo. The cursor goes back to where it was when the change was made; a redo puts it back to where it was before the undo |
| `Copy file path…` | File path menu (mdedit) |
| Ctrl+P | Command palette (every command, as in the other apps) |
| Ctrl+S, Ctrl+O, Ctrl+Q | Save, open another file, quit (unsaved-changes flow) |

Bindings are checked in a real terminal with the pty driver before they are fixed, as for dbx.

### Mouse

Every feature works with the mouse, as in the other apps: the wheel scrolls rows and Shift+wheel or the horizontal wheel
scrolls columns; a click places the cursor, a drag selects a rectangle from the current cell (scrolling past the edges); a double-click edits;
a click on the header selects a column, on the gutter a row, on a header separator toggles freezing; a right-click opens a menu
near the clicked cell or header without moving the cursor or changing the selection. Cells offer cell, column
and row commands in separate groups. Headers offer column commands. A click runs a command, and the X beside
the filter or Esc closes the menu. The hints line, the search bar,
the picker, the dialogs and the Confirm buttons take clicks. Fake-driver tests send a mouse event for each.

## Cell editing

Following the explicit-commit rule (Enter / F2 open editors, data never changes directly):

- The **inline field** covers the cell, widened to the value up to the screen width. Enter commits and moves down (as a
  spreadsheet; **Assumption**), Tab commits and moves right, Esc cancels. Committing an unchanged value is not an edit.
- A value with a line break cannot be edited exactly in a one-line field, so F2 on it opens the **multi-line editor**
  instead (cfgedit's rule). In the multi-line editor Enter inserts the file's newline, Ctrl+Enter commits, Esc cancels.
- A value is any text; the encoder quotes it as needed. A NUL can be typed and saved (CSV allows it). The only refusal is
  a value over the 32,767-character limit.
- The header row is edited the same way.

**Assumption:** in the first version there are no column operations (insert, delete, move, sort). They change every row,
which the overlay does not represent yet; see Later.

### Column commands (user, 2026-12-08)

Chosen over a trailing empty column in the grid, so that a new file can get a second column.

- **Ctrl+;** inserts columns after the selection and **Ctrl+Shift+;** inserts before it.
  Each insertion creates columns in the selected area. The cursor moves to the first of them, and no header is selected. The palette and header menu offer both insertion commands and **Delete columns**.
  Right-clicking outside the selection targets the clicked column.
- **Columns:** those of the selection (a rectangle's, else the selected columns), else the cursor's; an insert adds as many
  as there are, left of the lowest or right of the highest.
- **Rows:** an insert at column c gives every record with at least c fields empty fields at c (the header too, with an
  empty name); shorter records are unchanged and show the column as missing. A delete removes the fields from the records
  that have them. Untouched fields keep their raw bytes; malformed records are written well-formed.
- **Refused** with the row named, nothing changed: a record with hidden fields (over 1,000), or a malformed record with a
  truncated value that would be rewritten.
- **As a generation** (`TransformAsync`): bounded memory, one undo step, progress and Esc. The frozen count moves with
  the command (not back on undo). Moving columns and sort stay Later.

## Search and replace

From SheetKraft's search, on the SearchBar of the other apps:

- **Modes:** contains, exact, prefix, suffix, regex (with the 1-second timeout per value), case sensitivity; SearchBar's
  pattern options and `SearchHistory` where they cover these. **Scope:** the selected columns, or all.
- F3 / Shift+F3 move cell by cell through the matches, reading pages ahead in the background past what is loaded; the
  search covers edited values too (it runs over the document, not the file). Matches on screen are highlighted (dbx's
  `SetHighlight`).
- **Count** (Alt+N in the bar) counts matching rows to the end, in the background, cancellable, cached per document
  version (SheetKraft caches per file version).
- **Replace** (Ctrl+R): in the selection or in the scope across the document, one undo step. A small replace is
  ordinary overlay edits; a large one runs as a consolidation (see Bounded memory under any edits). Truncated values and
  hidden fields are skipped and counted in the message (`312 replaced · 2 truncated values skipped`). SheetKraft's
  whole-file replace that saves at once is left out: here every replace can be undone and none saves by itself.
  Details in Replace (M6) below.

### Replace (M6)

Decided 2026-12-08 (my choices where the references leave it open; the user reviews them when testing):

- **The dialog.** Ctrl+R (and the palette) opens a Replace dialog: *Find* (prefilled with the search bar's text, with its
  history on ↑/↓), *Replace with*, the bar's three options (case, whole word, regex; Alt+C/W/R), a read-only scope line,
  and the buttons **Replace all** (the default) and Cancel. The options set here are the bar's options afterwards, and the
  Find text becomes the bar's query, so F3 finds what was replaced. No replace-one-at-a-time in M6. (Ctrl+H was the plan, but
  Unix terminals send it as 0x08, which the fork reads as Backspace; so Ctrl+R, with Ctrl+H as an alias for the Windows
  console, where it is a key of its own. Decided 2026-12-08.)
- **Scope.** A selection of more than one cell: its rectangle. Otherwise the selected columns (header click), or all
  columns, over every data row. The header row is never replaced (renaming a column is an edit of its own). The scope line
  says which: `In the selection: rows 3–10, columns 2–4`, `In the columns amount, status`, `In all columns`.
- **What matches.** Each value in scope is replaced by `SearchPattern.Replace` (every match in it; `$1` groups with
  regex). A missing cell holds nothing. A truncated value is skipped and counted; a malformed record is skipped and
  counted, as CsvPaging's `ReplaceAll` does (its fields are a best-effort split, so a replace there would guess). Hidden
  fields are not searched (Find does not reach them either), so they are not counted. A regex that times out stops the
  replace with a message and changes nothing.
- **Small and large.** The replace first walks the document in the background (the Find walk over a snapshot), collecting
  the changed cells. While their estimated size stays under a quarter of the overlay budget, the result is applied as one
  overlay edit (`Overlay.SetCellValues`, sparse cells, one undo step; edited cells are tinted as any edit), and the usual
  consolidation follows when the overlay is over its budget. Past that, the walk stops and the replace runs as a
  `TransformAsync` generation through `CsvFile.ReplaceAll` over the scope's rows and columns (a row range is added to the
  ported stream overload), so its undo is the generation boundary. Either way the document is busy from the start: edits,
  saves and other jobs are refused with the progress message (`Replacing… 1.2M rows — Esc cancels`), and Esc cancels with
  nothing changed.
- **The index.** A replace waits for the index to be complete, as a save does (progress, Esc).
- **Quoting across the two paths.** On a clean document both write the same bytes. A cell edited earlier (still in the
  overlay) can come out quoted differently: the small path quotes as the base field was, the large path as the written
  edit was (it rewrites the document with the edits applied). The values are the same; accepted (2026-12-08).
- **The result** is a message: `312 replaced in 120 rows`, then `· 2 truncated values skipped`, `· 1 malformed row skipped`
  when there are any; `No matches` when nothing changed (no undo step).
- The matching, the bar and the walk over rows are the shared pieces of Sharing the grid, search and filter with dbx.

## Saving and external changes

As mdedit, adapted to files that are not held in memory:

- Ctrl+S streams the save plan into `AtomicFile` (keeping permissions, owner, ACL and symlinks). **Shared change:**
  `AtomicFile` gets a streaming write, `WriteExact(path, Action<Stream> write)`, with the same guarantees; the
  postcondition re-reads the file and compares a hash computed while writing (the byte comparison of `WriteExact` needs
  the content in memory).
- Before writing, the file's stat and identity are compared with those of the snapshot; if the file changed, Confirm
  offers Overwrite / Reload / Cancel.
- A one-second idle check compares the stat (length, write time, identity), not the content, since hashing a large file
  every second is not an option. For a file up to 64 MB a changed stat with the same length is confirmed by the content
  hash (SHA-256), as `TextFile` does, so that a touch does not count as a change: the hash of the base is taken in the
  background at open and by the save as it writes, and it is valid only for the stat it was taken with; a touch confirmed
  so takes the new stat. After Keep mine the stat alone decides until the next save. A clean document reloads, keeping the cursor's row and column where they still exist; a dirty one asks Keep mine /
  Reload (Keep mine by default; the snapshot makes Keep mine safe); a deleted file asks Keep / Close when there are
  unsaved edits, and offers only Close otherwise, since a clean document reads its rows from the file (2026-12-08).
- Quitting, Ctrl+O and a layout change with unsaved edits ask Save / Discard / Cancel, Save by default.
- A file that cannot be written opens read-only: editing keys say so on the message line. A read-only file is checked again on
  each tick (after the disk check, and only when nothing else happened), and it becomes writable when it can be opened for
  writing; a writable file is not checked, since the check opens it for writing (another program that opens it then would
  fall back to read-only itself).

## Engineering rules

cfgedit's engineering rules apply unchanged (`cfgedit-design.md`, Engineering rules), with `TextFileException` and a
`CsveditException` (path, row, byte offset) as the error boundary. In particular: untouched bytes; widths through
`DisplayWidth`; saving only through `AtomicFile`; UI state on the UI thread only, background scans posting results with
the version they were started for; Confirm defaults; tests with independent oracles, mutation-checked guards, visible
platform skips, gates instead of sleeps.

Memory is bounded whatever the file holds and whatever the edits are: the per-record limits of CsvPaging, the sparse
index, the page cache budget, and the overlay and undo budget with generations (see Bounded memory under
any edits).

## Testing

- **CSV core (Csvedit.Core.Tests):** every ported CsvPaging test, unchanged except for namespaces, then tests for each
  extension: the limits as parameters, the stream writer (byte-identical to the temp-file writer over the corpus),
  preserved quoting, the workbook signature.
- **Document model:** the index against a full read for files around the 256-record boundary, with quoted line breaks
  across the 64 KB read window, CR-only files and UTF-16; the overlay and undo against exact expected bytes after
  every operation and its undo; a randomised property test (random operations applied to the overlay and to a plain
  in-memory list of rows must save to the same text, and untouched records must be byte-identical); the snapshot rules
  (a change before the first edit reloads; after it, Keep mine saves the old base plus the edits).
- **The corpus:** CsvPaging's, plus the repository's nasty-input corpus (BOM, lone CR, NUL, ZWJ emoji, surrogate pairs,
  very long lines), plus real exports from the SheetKraft repository (NAV scenario inputs, bhavcopies) round-tripped
  unchanged.
- **Csvedit.Tests:** fake-driver key and mouse tests per feature, the unsaved-changes and external-change flows, Program
  arguments, the grid adapter. Layout is checked with the pty driver; idle CPU is measured with pty `cpu` (no redraw
  loop while the scan runs).
- **Large files:** an opt-in test generates a 1 GB file and checks that the first page shows before the scan ends, that
  memory stays under the budget, and that a one-cell edit saves correctly.

## Milestones

1. **M0a Shared grid.** The grid moved to `Shared.Tui.Grid` behind `IGridData`, dbx unchanged in behaviour and tests.
2. **M0b Shared search.** `GridSearch` and `GridSearchController` in Shared.Tui.Grid; dbx's result
   search moved onto them, behaviour and tests kept.
3. **M0c Streaming save.** `AtomicFile` streaming write with its hash postcondition.
   Each M0 step is reviewed and committed on its own (`core:`).
4. **M1 Scaffolding.** Projects, solution, `publish.ps1`, `csvedit --version`, usage; tracker created.
5. **M2 CSV core.** CsvPaging ported with all tests, its matching on `CellMatcher`; the four extensions.
6. **M3 Document model.** Layout, the guess rule and the layout store, background index, page cache, snapshot,
   overlay, generations and consolidation, undo, save plan, the document as an `IRowSource`.
7. **M4 Viewer.** Program and host (picker, Ctrl+O, recent list); main window with the grid, header, gutter, frozen
   columns, message and hints lines; Layout dialog (also shown first when the guess is not used); selection, copy, find,
   go to, palette, mouse. Read-only at this stage.
8. **M5 Editor.** Inline and multi-line cell editing, row operations, paste, Edit skipped lines, undo, save,
   unsaved-changes flow, external changes, new files, read-only files.
9. **M6 Replace**, small and as a consolidation.
10. **M7 Filter**, in Shared.Tui, enabled in csvedit and dbx together.
11. **Later.** Moving columns (insert and delete are done, as generations); sort
    into a new order, explicitly written; legacy encodings; opening a CSV from cmdr / logvu as cfgedit is hosted.

The user guide (`docs/csvedit.md`) is written with each milestone from M4, and the architecture notes
(`docs/csvedit-architecture.md`) per milestone. The Windows acceptance pass (by the user) follows M5.

**First version:** M0a–M5; replace (M6) and filter (M7) follow.

## Assumptions to confirm

1. Edited fields keep their original quoting; new rows follow the file's dominant style.
2. Field limit raised to 1,000 per record (SheetKraft: 100); 32,767 characters per value kept, longer values read-only.
3. The guess check reads the first 100 records; the size limit for using the guess without asking is 64 MB. Header on
   by default; no command-line options for the layout.
4. Columns without a header are named `A`, `B`, …; the gutter shows data row numbers.
5. Whole-file model: sparse background index plus page cache, no fixed pages; edits kept across the file until Save.
6. Snapshot at the first edit (memory up to 64 MB, temp file above) so Keep mine is safe after an external change.
7. Typing a character opens the cell editor with that character (spreadsheet style); Enter commits and moves down.
8. Deleted rows disappear at once (undo brings them back) instead of SheetKraft's red-until-Save.
9. No column operations or sort in the first version (filter: M7, decided).
10. Memory budgets: 64 MB page cache, 32 MB overlay and undo before consolidation; disk budget for old generations
    4 GB (or free space less 1 GB), oldest dropped beyond it; after a save, undo reaches only within the current
    generation.
11. UTF-8 and UTF-16 (BOM) only; invalid bytes refuse the file.
12. New files: UTF-8 without BOM, comma (tab for `.tsv`), platform newline.

## Decisions (user, 2026-12-07)

- The guessed layout is used without asking only when the first records agree on the field count and the file is under
  a size limit; a recorded layout is always used.
- The grid is reused from dbx, and search (and later filter) is shared so that dbx has it too. Filter comes after the
  first version.
- Licence of the CsvPaging port: no problem.
- Skipped lines appear only in the Layout preview; a palette-only command shows and edits them.
- Memory is bounded even with arbitrary edits.

## Open questions

- None beyond the assumptions above.
