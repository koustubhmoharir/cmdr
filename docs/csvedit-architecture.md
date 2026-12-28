# csvedit architecture notes

Implementation notes for [csvedit-design.md](csvedit-design.md), added per milestone.

## CSV core (M2, Csvedit.Core.Csv)

SheetKraft's CsvPaging, ported with its tests (e16306b), then extended:

- `CsvReadLimits` on `CsvFormat.Limits` (default: the `CsvLimits` constants). csvedit's document sets its own (field count
  1,000).
- `ReplaceRanges` and `ReplaceAll` have stream forms (`source` seekable, `target` write-only); the path forms wrap them.
  csvedit always uses the stream forms: saving goes through `AtomicFile.WriteExact(path, Action<Stream>)`, consolidation
  writes a temp file.
- An edited field keeps its quotes; `CsvFormat.QuoteAll` (from `DetectQuoteAll`) quotes every field of new rows.
- `CsvSearch` wraps `SearchPattern` plus a column scope; a timed-out pattern makes the whole-file operations throw
  `CsvSearchTimeoutException`. `SearchPattern` skips empty matches, so `^$` finds no empty cell: a "find empty cells"
  command, if wanted, needs its own matcher.
- A workbook signature is refused by `DetectAndValidate`.

## Document model (M3, Csvedit.Core.Document)

Decision (2026-12-07, refining the design's "Bounded memory under any edits"): **no spill file.** The overlay lives in
memory up to its budget and is then consolidated into a new generation; a single operation that would exceed the budget
is itself a generation. So every in-memory structure is bounded by the budget, and only generation files grow, on disk.

### Pieces

```
CsvDocument (UI thread)
 ├─ Layout          delimiter, skip lines, header, encoding, newline, quote-all, limits
 ├─ Generation      the current one: Base + RecordIndex + Overlay + UndoLog
 │   ├─ Base        IByteSource: the original file, a memory snapshot or a temp file
 │   ├─ RecordIndex pages (start offset, first row, count), built in the background
 │   ├─ PageCache   decoded pages, LRU by field characters
 │   ├─ Overlay     row sequence (pieces) + edited cells + header edit + skipped-lines edit
 │   └─ UndoLog     steps of this generation
 ├─ Older generations, serialised to temp files (base file, overlay, undo log)
 └─ IRowSource      rows of the document (base through the overlay), for the grid and for search
```

All of it is in `Csvedit.Core` with no Terminal.Gui. Background work receives a `post` delegate
(`Action<Action>`, `IApplication.Invoke` in the app; an immediate or queued call in tests) and a generation number;
results of an older generation are dropped.

### Layout (M3a)

- `CsvLayout` (record): `Delimiter`, `SkipLines`, `HasHeader`, plus what is detected and not chosen: `Encoding`,
  `Newline` (`CsvFile.DetectNewline`), `QuoteAll` (`DetectQuoteAll` over the sample). `Format` builds the `CsvFormat`
  with csvedit's limits.
- `LayoutGuess.Guess(stream, length)`: encoding check first (`DetectAndValidate`: an error refuses the file); the first 20
  physical lines (`ReadLines`) give the delimiter (`SuggestDelimiter`; `.tsv`/`.tab` → tab), skip 0, header on. Then up to
  100 records read with the guess: `Accepted` when they all have the same field count, none is malformed, and the length
  is under 64 MB; otherwise `Accepted` is false with a reason for the dialog (`"Rows 1–3 have 1 field, row 4 has 9 fields."`,
  `"Row 12 is malformed: Unclosed quote."`, `"The file is larger than 64 MB."`; the size first, then a malformed record anywhere in the sample, then field counts). An empty file is accepted (one empty
  header cell).
- `LayoutStore`: `csvedit/layouts.json` beside `recent.json` (`RecentFiles.DefaultStorePathFor("csvedit")`'s folder),
  keyed by full path compared as `PathComparison` does, the last 200 by use; per file the layout's three choices, the
  frozen columns and widths set by hand. Written through `AtomicFile`; an unreadable store is ignored (never blocks
  opening) and replaced on the next write.

### Byte sources and the index (M3b)

- `IByteSource`: `OpenRead()` returns a new seekable read-only stream (each reader has its own: the UI's page reads, the
  index scan and searches run concurrently); `Length`. Implementations: `FileSource` (the original file, opened
  `FileShare.ReadWrite | FileShare.Delete` so that other programs can still write it; the external-change check catches
  that), `MemorySource` (a `byte[]`), `TempFileSource` (a generation file, deleted when the generation is dropped).
- Data rows are the records after the skipped lines and the header record. The skipped lines are the byte range
  `[bom, dataStart)` found with `ReadLines`; the header is the first record after them.
- **Pages.** A page is up to 256 records or 1,000,000 field characters, whichever comes first (`ReadRecords` with
  `maxRecords` and `maxChars`), so a page's memory is bounded whatever the records hold. The index is the list of page
  starts: `(long Offset, int FirstRow, int Count)`; row → page is a binary search. It also records the largest field
  count seen (the grid's column count) and whether any record is malformed.
- **Scan.** `RecordIndex.Build(source, format, dataStart, post, cancellation)` runs on a background task: it reads pages
  one after another and posts them in batches (every 50 ms or 1,000 pages) to the UI thread, which appends them; the UI
  sees `RowCount` grow and `Complete` at the end. The first page is posted at once so the grid shows rows immediately.
  Cancelled when the generation is replaced or the document closed.
- **PageCache** (UI thread): page number → decoded `CsvRecord[]`, read synchronously from the UI's own stream on a miss
  (one page is at most 1M characters, read in a few milliseconds), LRU with a budget of 64M field characters.
- **A changed file.** A page of a `FileSource` base that cannot be read in full (the file changed on disk after it was
  indexed) is not thrown on the UI thread: its row is a malformed placeholder with the reason "The file changed on disk;
  reloading.", the placeholder is not cached (the next read tries again), and `CsvDocument.ReadFailed` is set, so the
  window's disk check counts it as a change and reloads. Edits, saves, consolidations and transforms take the snapshot
  of the file first, which throws `FileChangedException` when the file changed, so a placeholder is never written. Other
  sources (memory, temp files) keep throwing: their failure is a real error.

### Overlay and undo within a generation (M3c)

- **Row sequence:** a list of pieces, `Base(firstRow, count)` or `Inserted(InsertedRow[])`, with a prefix-count array
  rebuilt after each change (the piece count is bounded by the budget). Document row → (piece, offset) by binary search.
- **Edited base rows** store the original field count and an array of edits keyed by base row. A null entry
  retains the original field. Column reversion checks these sparse edits against the live pieces, skipping
  deleted rows and recording all changes in one undo step. Inserted rows hold their own `string[]`.
  The header has its own edit and the skipped lines have optional replacement text.
- **Operations** (each one undo step, recorded with what it needs to be undone): set cells (one or a block), insert rows,
  delete rows, move rows, duplicate rows, edit the header, replace the skipped lines. Delete keeps the removed pieces and
  their edits in the undo step.
- **Budget:** the overlay counts its characters and entries (an estimate in bytes: strings × 2 + fixed costs per piece,
  per edited row, per undo step). Past 32 MB the document consolidates (M3d) before the next operation; an operation whose
  own size is over the budget is run as a consolidation.
- `IRowSource` / `IGridData`: `RowCount` (document rows, growing while the scan runs), `Fields(row)` (from the edit, the
  inserted row or the page), cell kinds (edited, missing, truncated, malformed, hidden-field count) for the grid.

### Save, generations and undo across them (M3d)

- **Save plan:** the pieces become `CsvRangeEdit`s in byte order: a run of untouched base rows is no edit; a deleted run
  is an edit with no rows; an edited base row is an `EditedRow`, an inserted one a `FieldsRow`; the header and skipped
  lines likewise. `CsvFile.ReplaceRanges(base stream, target, …)`.
- **Save** and **consolidation** wait for the index to be complete (a progress message; Esc cancels), so the plan always
  knows the base row count. An edited row and an edited header are written with the layout's newline; untouched rows keep their own.
  `AtomicFile.WriteExact(path, target => …)` with the target wrapped in a hashing stream; afterwards the file is
  re-read and its hash compared (the postcondition). Then the saved file becomes the base (a `FileSource`) of a fresh
  generation, indexed in the background from the top (the first page at once), and the overlay, the older generations and
  the undo log are dropped. (Decision 2026-12-07: no old generation serving the grid meanwhile; simpler, and the rows
  reappear as fast as the scan reads.)
- **Snapshot** before the first edit of a `FileSource` base: the stat and identity are compared with those at open (a
  change reloads instead), then the file is copied to a `MemorySource` (≤ 64 MB) or a `TempFileSource`.
- **Content check** (`CheckDisk`): a changed stat with the same length, for a file up to `ContentCheckLimit` (64 MB), is
  confirmed by SHA-256. The base hash is `(stat, hash)`: taken by a background task at open (stat, hash, stat; posted only
  when the stats agree) and by the save from its verified hash; it is used only while its stat is the base's, so Keep mine
  (a new stat) falls back to the stat alone. A confirmed touch takes the new stat and hash. The snapshot and save checks
  stay stat-only.
- **Consolidation** (`ConsolidateAsync`, when `NeedsConsolidation`): the save plan written to a new temp file, indexed
  completely on the same background task, which then becomes the base of a new *Consolidated* generation. Editing is
  blocked while it runs; viewing goes on. The retired overlay's redo steps are dropped.
- **Bulk operations** (`TransformAsync`): a dirty document is first written to a temp file, then the transform writes
  the result, which becomes a *Transformed* generation.
- **Undo across generations** (decision 2026-12-07: nothing is serialised). A generation keeps its base, its index and
  its overlay with its undo log; past and future generations are lists. Every Undo or Redo that returns true changes the
  document: crossing into a Transformed generation (or out of it) is the step itself; crossing a Consolidated boundary,
  which changes nothing by itself, also takes one step in the generation reached. All overlays (past, current, future)
  together stay within twice the budget (64 MB): the oldest past overlay is *collapsed* first (undoing into that
  generation jumps to its start, and `LastNote` says how many edits that took back), then the furthest future generations
  are dropped (`LastNote`: redo shortened).
- **The cursor's place.** Each step, and each Transformed generation, keeps where the view's cursor was on the step's other side
  (`CsvDocument.Cursor` gives it). Undo and Redo swap it with the present place and offer it as `CursorAfterStep`. It is not known
  after a jump over collapsed edits; the cursor then keeps its row and column.
- **Disk budget** (`DiskBudgetBytes`, default the smaller of 4 GB and the free space less 1 GB): past generations' temp
  files beyond it drop the oldest generations entirely (`LastNote`: undo shortened).
- **Dirty** means the current generation is not based on the file as opened or saved, or its overlay is dirty.
- **Temp files** live in a private folder per document directly in the system temp folder (`csvedit-<random>.tmp/`, mode
  0700, files 0600), holding a `lock` file open (`FileShare.None`) for the document's life (`PrivateTempFolder` in
  Shared.Core, which termex's archives use too). Closing deletes the folder; at the next open, folders whose lock file
  can be opened (their owner is gone; a lock under a minute old is not tried), or that have no lock file and are older than
  an hour, are deleted.

### Search source (M3e)

`GridSearch.Find` over the document's `IRowSource` on a background task with its own streams (pages read outside the
cache, edits read from an immutable copy of the overlay taken at the start), the result posted with the generation and
the overlay version it ran on; a stale result is dropped and the search re-run. Implemented as `DocumentSnapshot` (overlay
capture + the index pages so far, cached per version) read through a `SnapshotReader` per thread, and `DocumentSearch.FindAsync`
/ `CountRowsAsync`. A search whose generation was dropped meanwhile fails with `IOException` or `ObjectDisposedException`:
the window treats that as stale and runs it again on a new snapshot.

### Replace (M6)

- `CsvDocument.ReplaceAsync(pattern, replacement, ReplaceScope, progress, cancellation)` → `ReplaceResult` (cells, rows,
  truncated and malformed skipped, whether it ran as a generation). Busy from the call until the task completes; the
  task always completes on the UI thread (the large path posts its result back).
- **Walk** (`DocumentReplace.Walk`, background): over a `DocumentSnapshot` with `RowForReplace` (fields with edits,
  truncated-and-unedited columns, malformed-and-unedited, as `Overlay.Cell` / `MalformedReason`), collecting `CellWrite`s
  while their estimate stays under a quarter of the overlay budget.
- **Small:** `Overlay.SetCellValues` (sparse existing cells, one undo step; shares `SetCells`' planning in `CommitCells`),
  applied only if the document version is still the snapshot's. The window consolidates afterwards when needed.
- **Large:** `TransformAsync` with the stream `CsvFile.ReplaceAll`, which gained a record range (`firstRecord`, `count`,
  counted from the data start, so the header is never reached), `CellsChanged` and a progress callback.
- **Edited malformed records** are written well-formed: `WriteEditedRow` writes an unedited field of a malformed record from
  its value, not its raw span (which may hold the stray quote). Fixed with M6 (2026-12-08).

### Column commands

- `CsvDocument.InsertColumnsAsync(at, count, progress, cancellation)` and `DeleteColumnsAsync(columns, …)` → rows changed.
  Always a `TransformAsync` generation (every row changes; one undo step returns the previous generation), from
  `DataStart.SkippedEnd`, so the skipped lines stay raw and the header is transformed with the rows.
- **Stream form** (`CsvFile.InsertColumns` / `DeleteColumns`, `CsvFile.Columns.cs`, one loop): a record shorter than the
  insert position, or without a deleted column, is copied raw; a changed record keeps each surviving field's raw span and
  its terminator, new fields are empty (`""` under QuoteAll). A malformed record is written well-formed, its fields from
  their values with their original quotes (as `WriteEditedRow`).
- **Refusals**: a record with hidden fields, or a malformed record with a truncated value that would have to be rewritten,
  stops the transform with `CsvColumnsException` (record index from the start, and the problem); the document turns it
  into a `CsvEditException` whose message numbers the row as the grid does (the header is "The header").

## Column headers and types

`GridLayout.HeaderRows` drives drawing, scrolling, mouse hit testing and editor placement. csvedit uses the
first row for letters, types and formula marks. A second row holds names when the CSV supplies any.
Other clients of the shared grid keep a single row by default.

The grid and formula jobs share `FormulaColumnType`, which infers types from the first 100 data rows, independently of the width sample. Blank cells,
missing fields and truncated values are excluded. A candidate needs 90% of the remaining sample.
`CsvDateFormat` scores invariant patterns against the sample and leaves ties unresolved. Formula columns
use available results and refresh on publication. The grid asks `CsvGridData.CellForeground` for a color
against the final cell background, including edits and selections. A mismatch takes the red foreground.
Valid values use the type palette, with separate colors for the two Boolean values. Search results and
formula reference highlights keep their own colors.

`CsvGridModel` keeps manual type and format choices in the view. Surviving columns share their settings
across file and formula revisions so undo and redo recover the correct column assignments. Opening a
new view resets the choices.

## Formula columns

- **Core** (`Csvedit.Core/Formulas/`). `FormulaLexer` and `FormulaParser` build a bound `Formula` from A1 text. References
  carry a file-column index or a formula-column ID and an absolute row or relative offset. `FormulaFormatter` writes A1
  text for the current view and row. `FormulaRewriter` moves or breaks references as columns change. `FormulaEvaluator`
  produces a typed `FormulaValue` as described in the [function reference](csvedit-functions.md).
- **History**. `FormulaSet` is immutable and contains the ordered definitions to the right of the file columns and a
  revision. Each column's `FormulaRanges` maps runs of data rows to bound expressions. Gaps are blank.
  `CsvDocument.EditFormulas` records a cell edit or Fill Down in overlay history without making the CSV dirty.
  Structural row edits remap the runs in the same undo step as the file rows.
  Generations carry their starting sets, and file-column transforms install the rewritten set with the new generation.
- **Evaluation**. Each window owns a `FormulaEngine` for its current document. It waits for the index and runs one
  calculation at a time over a `DocumentSnapshot`. In full mode, `FormulaJobs` computes every column left to right
  and rows top to bottom under work and result-size limits. In basic mode, `FormulaRules` classifies columns in view
  order using all definitions in each column. `FormulaPageJobs` propagates required rows right to left where each
  definition applies, then computes live columns left to right. It merges
  overlapping or adjacent intervals and keeps distant fixed rows in separate intervals. The grid requests 256-row
  pages on demand and the engine caches the results within a least-recently-used memory budget. The key includes the
  document version, structure version, formula revision, mode and immutable `ColumnMap`. The engine cancels superseded work and
  publishes current results on the UI thread.
- **Stored values**. A stored calculation shares the engine's worker slot with live pages and basic-mode copies.
  `FormulaStoredJobs` walks a snapshot in view order, evaluating requested stored columns and the live results they
  need. A `FormulaColumnStore` holds values by row position, using memory up to its allowance and then paged temporary
  files charged to the document's disk budget. The engine checks the captured file stat and publishes the new stores
  together on the UI thread. Cancellation and failure keep the previous stores. Each publication records the
  definition and `CsvDocument.StructureVersion`. Row operations, file-column transforms and applied replacements
  advance the structure version. Ordinary cell edits preserve it. Reopen and undo of a removed definition can leave
  columns without a store.
- **Window**. `CsvGridModel` uses `ColumnMap` to keep positions and selections attached to column identities.
  `CsvGridData.AreaBoundary` exposes the first formula index to the shared grid when formulas exist.
  `GridPosition` keeps the requested file prefix, divider position and separate horizontal offsets.
  `GridLayout.Horizontal` computes the effective regions for the current width. Drawing, hit testing
  and editor placement use the same segments. A resize never overwrites the saved freeze settings. The inline editor can pick references across both areas.
  `FormulaReferences` uses the lexer to locate references in incomplete drafts. The editor converts
  between text-field grapheme positions and the lexer's UTF-16 offsets for caret and selection edits.
  `CsvGridData` shows the engine's result or a pending mark and supplies raw text to the value viewer and bounded
  `CsvCopy` serializers. A waiting copy captures its rectangle, view and versions. In basic mode, the serializer
  streams file cells, private live pages and fresh stored values through `CopyBasicAsync` and stops at the clipboard
  limit. It refuses stale or missing stores and live columns that depend on them. F9 starts a stored job and Esc
  cancels it after any active editor, dialog or waiting copy. The message line follows progress on engine notifications.
  Stored columns show their classification reason and state. Stale or missing stores and their live dependents use
  `ƒ!` and dim cells. Recalculation dims retained values, and cells awaiting values show `…`. Engine publication
  redraws the grid and updates computed alignment. A publication redraw preserves page demand for the same viewport.
- **Commands**. Find, Count and Replace project their scope into file columns. Find maps results through its starting
  map and drops them when the view or document changes. Delete, Cut and Paste check the view before editing. Go to uses
  raw names in view order. A same-file reopen passes the formula set to `CsvDocument.Open`, while Ctrl+O opens a separate
  document with an empty set.
