# csvedit formula columns (design)

**Status** · Per-cell formulas with explicit Fill Down. Dated decisions record the design review.

## Purpose

A **formula column** is a temporary column of computed values, shown to the right of all file columns. It is never
written to the file and lives only for the session. Its main use: compute values, copy them, and paste them into real
columns. A file cell whose text starts with `=` stays literal text; formulas never reach the writer.

Every grid column is either a **file column** (a field of the records) or a **formula column**. A formula column has
a session-only name and an independent formula or blank in each data row.

### Cell definitions

Each column holds immutable, ordered, non-overlapping runs of rows. A run shares a bound formula across
its inclusive, zero-based data-row interval. Gaps read as blanks. Editing one cell can split a run.
Fill Down reuses the source expression, so each destination evaluates relative offsets from its own row
and keeps absolute row numbers. The size of a filled definition is independent of the number of rows filled.

Inserts leave gaps, deletes remove the corresponding definitions, and moves and duplicates carry the
definitions with their rows. These operations preserve relative offsets and fixed row numbers.

## The ordering rule (no dependency graph)

A formula in view column `c` at row `r` may reference:

- any cell of a view column left of `c` (file or formula column), at any row; and
- cells of its own column `c` at rows above `r`.

Nothing to the right. So the evaluation order is fixed: columns left to right, each top to bottom; no dependency graph.

Checked at entry, on the row the formula is typed on: a reference to a column on the right is refused; an own-column
reference with a relative row must point above (offset ≤ −1), and a range over the own column must have its bottom
endpoint relative and above. An absolute own-column row (`C$1`) is accepted; on rows where it is at or below the current
row it reads as blank (**Assumption**), so evaluation order never breaks.

## Two modes (user, 2026-12-12)

The mode is decided from the size of the document's base when the file is opened, reloaded or saved: up to 64 MB
(`DocumentOptions.MemorySnapshotLimit`, `LayoutGuess.MaxAutoOpenBytes`) is **full mode**, above it **basic mode**
(user, 2026-12-12). A mode change on save or reload reclassifies the formulas (a column that stops being live becomes
stale, see Stored values).

### What every evaluation waits for

Formula values are computed only once the record index is complete (until then cells show a dim `…`), because a
whole-column range or a reference to a row not yet indexed would otherwise give a wrong value under the same document
version. Evaluation reads cells through its own `DocumentSnapshot` / `SnapshotReader` on the background thread
(`IDocumentRows` is UI-thread only).

### Full mode

No restriction on formulas other than the ordering rule. Every formula column is **live**: after any change to the
document or to the formula columns, the values are recomputed.

- **One job at a time** per document: a background task over a snapshot and the formula set, with a key of (document
  version, formula-set revision). A change while it runs cancels it and starts one new job (coalesced, not queued). The
  result is posted to the UI thread and dropped when its key is stale. Cancelled, superseded and failed jobs are
  distinct outcomes; a failure shows its message and the cells show `#NUM!`, never `…` forever.
- **Storage:** an array of values per formula column. **Budget** (**Assumption**): all formula results together at most
  64 MB (strings at 2 bytes per character plus a fixed cost per value). An over-budget job stops and reports the limit.
  The session stays in full mode and formula cells show `#NUM!`.
- **Ranges:** any range, including whole columns (`B:B`) and growing ranges (`B$1:B5`). `SUM` adds the cells in order
  (rows top to bottom, then columns left to right), as sequential addition; the first error in that order is the result.
  Optimisation in the proof of concept: a range whose both endpoints are absolute (or whole columns), not over the
  formula's own column, is summed once per job for the same incoming running total (so `SUM(B:B)` on every row reads B
  once; sequential addition is kept).
  **Work bound** (**Assumption**): a job visits at most 500 million cells; past it, the job stops with
  `Formula too costly for this file` and those columns show `#NUM!`. Faster growing ranges (block sums that keep the
  sequential result and the first error) come later.

### Basic mode (larger files)

Each formula column is classified left to right across all its definitions. One stored formula makes the
whole column stored. Live pages request dependencies only where a definition applies.

- Its **reach** is the largest vertical distance from the row being computed to any cell it needs: for a relative
  reference, its offset; for a live formula column it references, that column's reach added to the offset; an
  absolute single cell (`$B$1`, `B$1`) counts as a fixed read at the reach of the column it reads (user, 2026-12-12: an
  absolute cell stays live); a reference to a stored column (below) counts 0.
- **Live**: reach ≤ 256 rows and no reference to its own column, no range with an absolute row or over a whole column.
  Live values are computed per page of the grid on a background task (the draw path only reads a cache and asks for
  missing pages), cached by (page, document version, formula-set revision), memory within the same 64 MB budget (LRU).
- **Stored** (user: "evaluated on entry and does not remain live"): every other formula. It is evaluated once over the
  whole document when committed (background, progress, Esc cancels), and its values are kept as described below.
  Cancelling calculation on entry keeps the committed definition without values. F9 computes it.

### Stored values (basic mode)

- Kept **by position** (row number) (user, 2026-12-12): in memory within the budget, beyond it in a temp file in the
  document's temp folder read through a small page cache; released when the column is removed or the document closed.
  The disk use counts toward the document's disk budget.
- **Stale values**. Row operations (insert, delete, move, duplicate, or a paste that adds rows), file-column transforms,
  and replacements that change cells invalidate the freshness of retained stores, including when their history steps
  are undone or redone. Ordinary cell edits and replacements that change nothing preserve freshness. Reload and layout
  changes carry the definitions into a new document without values. Row positions past the stored values read as blank.
  Stale or missing stores use `ƒ!` and dim cells. Missing values show `…`.
- A live column that references a stored column reads its values and uses the stale styling while that store is stale
  or missing.
- **Recalculate** (F9, and the palette): one job over one snapshot evaluates every stored column, left to right, and
  publishes all of them or none. The progress message follows the worker's updates. Esc keeps the previously published
  values. A column being recalculated dims its previous values or shows `…` while awaiting its first results.
- Copying from a stale column is refused with `Values are stale: F9 recalculates`. Copying a stored column without
  values is refused with `No stored values: F9 recalculates`.
- The stat of a `FileSource` base is compared before a stored result is published; a change drops it (the
  external-change check reloads).

## Syntax

See the [function reference](csvedit-functions.md) for signatures, conversions, errors and examples.

- A formula starts with `=` (a value typed without `=` is refused with a hint). At most 8,192 characters.
- **References:** A1 style only, with `$` for absolute column and row: `B5`, `$B5`, `B$5`, `$B$5`; ranges `B2:C10` (the
  endpoints in any order; normalised to a rectangle), whole columns `B:B`. No Excel table syntax, no sheet names, no
  names. R1C1 display comes later (user). A range is accepted only as a direct argument in a function position
  that supports ranges. An own-column range needs both row endpoints relative and above.
- **Columns** are lettered by **view** position (A, B, C… over all shown columns, file and formula), so a formula can
  reference an earlier formula column. Letters continue across the divider. Go to matches raw names.
- **Rows** are the gutter's data-row numbers (1 = the first data row; the header is not addressable). A cell above row 1
  or below the last row reads as blank.
- **Storage:** references are bound to column identities (a file column's index, a formula column's id) and rows
  relative or absolute; `$` markers are kept for display. The editor shows the formula rewritten for the row it is opened
  on; if a relative reference would land above row 1 there, it shows the formula as on the nearest row where every
  reference is valid, and the message line says `Formula as on row N`.
- Literals include invariant numbers, strings in double quotes (`""` escapes a quote), `TRUE`, `FALSE`
  and `#REF!` for broken references.
- Operators include unary signs, percent, powers, multiplication and division, addition and subtraction,
  text concatenation (`&`) and comparisons (`=`, `<>`, `<`, `<=`, `>`, `>=`). Parentheses group expressions.
- Function names are case-insensitive. The parser validates arity and reference arguments against
  `FormulaFunctions`, which also supplies completion and signature help in the editor.

### Values

Each expression evaluates to Text, Integer, Decimal, Number, Boolean, Date, DateTime or an error.
Empty text represents blank. File references use the column classification and retain mismatches as Text.
`RAW` bypasses conversion for a file cell. Formula results keep their types through references, caching
and spill to disk. `TYPE` and the type predicates inspect these values directly. `COLUMNTYPE` reads
the selected type or the classification inferred from the first 100 data rows.

## Columns of the view

`ColumnMap` lists the file columns in file order followed by the ordered formula identities from
`FormulaSet`. File columns retain their file indices in the view. The first formula index is the file
column count. A file without fields keeps its synthetic first column.

- **Selection** stays in one area for Shift, mouse dragging, row and header selections and Ctrl+A.
  Ordinary navigation and formula reference picking can cross the divider.
- **Alt+Shift+F** pins or releases the divider independently of the frozen file columns. Its
  cyan double line becomes a solid cyan bar when pinned. Click the divider in either header row
  to toggle it or drag to reposition it. Alt+Shift+Left or Right moves it a column width.
  Rejoining the panes uses the nearest whole-column offset to preserve the cursor's screen position.
  Narrow windows temporarily clamp the divider or suspend it and, if necessary, the file freeze.
- **Map changes** (insert, remove, undo, a column command) remap the cursor, the selected columns and the rectangle by
  identity; a cursor whose column is gone moves to the nearest column to its left, a selected column that is gone is no longer
  selected, and a rectangle that cannot be kept exactly is cleared. An undo or redo that adds or removes file columns clears the
  selection, as it does not say which columns they are.
- **Freeze:** the session and `layouts.json` keep the requested file prefix. (Column widths are not set by
  hand in csvedit today; formula column widths come from a stable default (the name's width, at least 10) and the
  first computed page, never a blocking read.)
- **Find, Count, highlights:** file columns only. The scope is projected to file columns; a scope of only formula columns
  says `Find covers file columns only`. A start in a formula column starts after the last file column. Hits
  are mapped back with the same map revision. Formula cells are never highlighted. A search in flight is restarted when
  the map changes.
- **Replace:** the scope is projected to file columns (formula columns skipped); only formula columns → the same message.
- **Delete** clears formula-only selections in one step.
  **Ctrl+X** refuses any selection containing a formula column before copying.
- **Paste:** refused whole when its footprint (rows × the widest pasted row, from the cursor) covers a formula column.
  Ctrl+V and terminal paste alike.
- **Editing:** a formula column's cells open the formula editor (below); its header cell renames it (also in a file
  without a header). The truncated-cell check and the status line dispatch by column kind.
- **Go to** `:column`: numbers are view numbers; names match the raw names (file header or formula name), the first in
  view order when two are equal.
- **Copy and the value viewer** read the same computed-value interface: pending cells make copy wait (background, with
  progress, Esc cancels; the text is put on the clipboard on the UI thread once, after checking the key); errors copy as
  their text; stale is refused (above).
- **Alignment:** per column, as today: right-aligned when the column's sampled computed values are numbers.
- **Styles:** formula cells in a formula style; errors marked; pending and stale dim; cursor and selection drawn over
  these as for file cells.

### Column commands with formula columns

- **Ctrl+;** inserts after the last target and **Ctrl+Shift+;** before the first. Each adds as many
  empty columns as there are targets. File columns use the document transform. Formula columns use
  a single `InsertEmpty` operation, including on read-only files.
- **Ctrl+Delete** (**Delete columns**) removes the selected file columns with a transform or the selected formula columns
  with one formula history step.
- **References:** a reference to a file column moves with the column; a reference to a deleted file or formula column
  becomes `#REF!` in the formula text. A range whose endpoint is deleted becomes `#REF!`; a range keeps whatever columns
  lie between its endpoints in the view at evaluation time.

## Commands

- **Alt+F** switches between the two areas at the current row, remembering the active column on each
  side. If needed it creates one blank formula column. **Alt+Z** freezes through the current file column.
- **Edit the formula:** F2, Enter, or a typed character on any cell of a formula column opens the inline editor with the
  cell's formula (a typed character replaces it). Committing changes only that cell. A formula that
  breaks the ordering rule or does not parse is refused with the reason on the message line, and the editor stays open.
- **Pointing** starts when the formula editor opens. Arrows insert or replace a reference and move its highlight
  independently of the grid cursor. F2 toggles between
  pointing and moving the text caret. The status line shows the mode.
- **F4** cycles each reference touched by the selection or caret, even in a draft that does not yet parse.
  The order is relative, both fixed, row fixed, column fixed, then relative again. Whole-column endpoints
  toggle their column marker. Quoted text stays literal. A pick remains active across F4.
- **Fill Down** (Ctrl+Enter in a formula column, palette, header menu) fills through the last data row
  or from the top through the bottom of a single-column rectangle. It overwrites existing formulas in one step.
  Ctrl+Enter in a file column still shows the whole value. The palette provides Show value for both kinds.
- **Recalculate formulas** (F9, palette) computes stored columns in basic mode. In full mode the message is
  `Not needed in full mode`.
- **Header marks** sit at the right edge of the column. The mark is `ƒ` or, for stale or missing values, `ƒ!`.

## Undo (user, 2026-12-12)

Every change to the formula columns (insert, edit, rename, remove) is one step in the document's history, interleaved
with the edits, in both modes.

- The formula columns are an immutable **formula set** with a revision. A `FormulaChange` in the overlay's history holds
  the set before and after; Do and Revert install it on the document.
- A row operation records any accompanying formula changes within the same structural undo step.
- A formula step goes through its own entry (`CsvDocument.EditFormulas`), not `Edit`: no snapshot of the file, and it
  drops redo (including future generations) as an edit does. It does not change `Overlay.IsDirty` (which is structural);
  its bytes count in the history estimate but never cause a consolidation by themselves.
- **Generations** record the formula set at their start. Undo that lands at the start of a collapsed generation installs
  that set, and the note counts the formula steps taken back with the edits. A column command's transform installs the
  rewritten formula set with its generation, and undoing it restores the set from before.
- **Stored columns** are undoable too: definitions are in the history; values are a cache. A stored column brought back
  by undo or redo comes back stale, without values, until F9.
- **Save** clears the history and keeps the formula set. **Reload** and a **layout change** keep the formula set and
  show stored columns without values until recalculated. File references then resolve to the columns at their file indexes.

## Code layout

- `Csvedit.Core/Formulas` (no Terminal.Gui): `FormulaLexer`, `FormulaParser` (tree with bound references),
  `FormulaFormatter` (A1 for a row), `FormulaValue`, `FormulaNumber` (parse and format), `FormulaSet` / `FormulaColumn`,
  `FormulaRules` (ordering check, reach, classification), `FormulaEvaluator` (a reference evaluator over a cell source),
  `FormulaEngine` coordinating `FormulaJobs` for full mode, `FormulaPageJobs` for live pages and
  `FormulaStoredJobs` / `FormulaColumnStore` for stored results.
- `Csvedit.Core/Document`: `FormulaChange`, `EditFormulas`, the formula set per generation.
- `Csvedit/Tui`: `ColumnMap`, `CsvGridData` over view columns, the formula editor, commands, refusals, F9, copy.

## Implemented increments

1. `ColumnMap` with the identity map threaded through the window (no formula columns yet; behaviour and tests unchanged).
2. Core expression model: lexer, parser, binding, ordering check, formatter, values, reference evaluator; table tests
   and a naive oracle.
3. Formula set in the history: `EditFormulas`, `FormulaChange`, generations, collapse, save, reload.
4. Full mode: the job, the budget and work bound, publication; the grid, editor, commands, copy.
5. Basic mode: classification and live pages.
6. Basic mode: stored values, stale, F9.
7. Per-cell definitions, Fill Down, and structural row edits with shared undo.

## Testing

- Lexer and parser: tokens, precedence and associativity, `$` forms, ranges and reversed endpoints, `#REF!`, refusals
  (right reference, own column at or below, unknown function, argument count), parse → format round trips for many rows,
  including the `Formula as on row N` case.
- Values: each operator and function against hand-written expected values; text to number with trimming, invariant
  culture and non-finite text; blank, missing and truncated cells; error order; surrogate pairs in the text functions.
- Full mode against a naive recursive evaluator over an in-memory table, on random small documents and formulas; stale
  results dropped and cancellation before publication, with gates instead of sleeps.
- Basic mode: reach and classification per reference kind; live values equal full-mode values on the same document;
  stale per operation in both undo directions; F9 all-or-none.
- History: formula steps among edits, a clean file stays clean, redo truncation, a consolidated boundary, a collapsed
  generation, a column command and its undo, save then undo.
- Window: fake-driver tests for the map (cursor, selection, freeze), inserting, editing, refusals, copy, header marks,
  stored progress, Esc cancellation, and the value viewer.

## Later

- R1C1 display (user). A whole-column copy
  or virtual copy (user). Find / filter over formula columns. Faster growing ranges.
