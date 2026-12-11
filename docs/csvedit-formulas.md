# csvedit formula columns (design)

**Status** · Implemented through stored values and recalculation in the window. Dated decisions record the design review.

## Purpose

A **formula column** is a temporary column of computed values, shown in the grid between the file's columns. It is never
written to the file and lives only for the session. Its main use: compute values, copy them, and paste them into real
columns. A file cell whose text starts with `=` stays literal text; formulas never reach the writer.

Every grid column is either a **file column** (a field of the records) or a **formula column**. A formula column has
one formula, which applies to every data row (as an Excel calculated column), and a session-only name.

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

Still no restriction on what may be written. Each formula column is classified when it is committed, left to right:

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

## Syntax (proof of concept, user, 2026-12-12)

Formula behaviour is not meant to match Excel exactly; it is specified in more detail later. The first version:

- A formula starts with `=` (a value typed without `=` is refused with a hint). At most 8,192 characters.
- **References:** A1 style only, with `$` for absolute column and row: `B5`, `$B5`, `B$5`, `$B$5`; ranges `B2:C10` (the
  endpoints in any order; normalised to a rectangle), whole columns `B:B`. No Excel table syntax, no sheet names, no
  names. R1C1 display comes later (user). A range is accepted only as a direct argument of `SUM` (the only function
  that takes one in the proof of concept). An own-column range needs both row endpoints relative and above.
- **Columns** are lettered by **view** position (A, B, C… over all shown columns, file and formula), so a formula can
  reference an earlier formula column. While any formula column exists, the header shows each column's letter before its
  name (`C amount`); the raw names stay what Go to matches.
- **Rows** are the gutter's data-row numbers (1 = the first data row; the header is not addressable). A cell above row 1
  or below the last row reads as blank.
- **Storage:** references are bound to column identities (a file column's index, a formula column's id) and rows
  relative or absolute; `$` markers are kept for display. The editor shows the formula rewritten for the row it is opened
  on; if a relative reference would land above row 1 there, it shows the formula as on the nearest row where every
  reference is valid, and the message line says `Formula as on row N`.
- **Literals:** numbers (invariant culture), strings in double quotes (`""` for a quote), and `#REF!` (a broken
  reference, see below; it evaluates to `#REF!`).
- **Operators:** unary `-` and `+`, `^` (left-associative), `*`, `/`, `+`, `-`, `&`, parentheses. Precedence from
  highest: unary sign, `^`, `* /`, `+ -`, `&` (Excel's: `-2^2` is 4).
- **Functions:** `LEN`, `LEFT`, `RIGHT`, `MID`, `SUM`, case-insensitive. An unknown name or a wrong argument count is
  refused at entry.

### Values (proof of concept)

- A value is a number (finite double), text, blank, or an error (`#VALUE!`, `#DIV/0!`, `#REF!`, `#NUM!`).
- **A file cell** is text; an empty field and a missing cell are blank. A truncated value reads as `#VALUE!`. A malformed
  record's fields are used as split (as shown).
- **Text to number** (user, 2026-12-12): the trimmed text parsed with `NumberStyles.Float` in the invariant culture;
  `Infinity`, `NaN` and out-of-range values do not count as numbers. Arithmetic on text that does not parse is `#VALUE!`;
  blank is 0 in arithmetic and empty in text.
- **Number to text** (for `&`, the text functions, display and copy) (**Assumption**): rounded to 15 significant digits,
  shortest form, invariant, no exponent for magnitudes in [1e-6, 1e15), `E` notation otherwise (`0.1+0.2` → `0.3`). It
  does not always round-trip the double; accepted for the proof of concept. A non-finite result is `#NUM!`.
- `LEFT(text, [n=1])`, `RIGHT(text, [n=1])`, `MID(text, start, n)`: counts in UTF-16 code units, truncated to integers;
  a negative count or `start` < 1 is `#VALUE!`. A cut never splits a surrogate pair: the lone half is left out.
- `SUM(arg, …)`: a number, numeric text or blank argument is added (blank as 0, non-numeric text is `#VALUE!`); in a
  range, cells that do not parse as numbers are skipped; the first error in order is the result.
- In an operator, the left operand's error wins. A text result over 32,767 characters is `#VALUE!`.

## Columns of the view

A `ColumnMap` (view column ↔ file column index or formula column id) is the one place that knows the interleaving.
Rendering and navigation work in view columns; every data boundary in the window dispatches through the map.

- **Placement:** a formula column belongs to a **gap**: after file column k (k = −1: before the first). Formula columns
  in one gap keep their order. Insert left/right of a column puts the new formula column in that column's gap, next to it.
  When file column k is deleted, its gap's formula columns join the gap of the nearest surviving file column to its left
  (or the leading gap), after the ones already there. A file with no fields keeps its synthetic first column.
- **Map changes** (insert, remove, undo, a column command) remap the cursor, the selected columns and the rectangle by
  identity; a target that is gone moves to the nearest column to its left, and a rectangle that cannot be kept exactly
  is cleared.
- **Freeze:** the session keeps a view prefix; `layouts.json` keeps its file-column count. (Column widths are not set by
  hand in csvedit today; formula column widths come from a stable default (the name's width, at least 10) and the
  first computed page, never a blocking read.)
- **Find, Count, highlights:** file columns only. The scope is projected to file columns; a scope of only formula columns
  says `Find covers file columns only`. A start in a formula column starts from its gap, in the search's direction; hits
  are mapped back with the same map revision. Formula cells are never highlighted. A search in flight is restarted when
  the map changes.
- **Replace:** the scope is projected to file columns (formula columns skipped); only formula columns → the same message.
- **Delete, Ctrl+X:** a selection with any formula cell is refused whole, before anything is copied or changed.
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

- **Insert column left / right** (file columns) with a selection: the selection's file columns decide position and count
  as today; a selection of only formula columns inserts as many file columns as are selected, at their gap.
- **Delete columns** with a mixed selection: the file columns are deleted by the transform; the formula columns are
  removed in the same history step, when the transform's generation is installed (both or neither; cancel changes
  nothing). Only formula columns: a formula-set step, no transform.
- **References:** a reference to a file column moves with the column; a reference to a deleted file or formula column
  becomes `#REF!` in the formula text. A range whose endpoint is deleted becomes `#REF!`; a range keeps whatever columns
  lie between its endpoints in the view at evaluation time.

## Commands

- **Insert formula column left / right**: palette and the header right-click menu. The formula editor opens at once; Esc
  leaves no column. The name defaults to the formula text.
- **Edit the formula:** F2, Enter, or a typed character on any cell of a formula column opens the inline editor with the
  column's formula for that row (a typed character replaces it). Committing changes the whole column. A formula that
  breaks the ordering rule or does not parse is refused with the reason on the message line, and the editor stays open.
- **Recalculate formulas** (F9, palette) computes stored columns in basic mode. In full mode the message is
  `Not needed in full mode`.
- **Header marks** use `ƒ` before a formula column's name and `ƒ!` when values are stale or missing.

## Undo (user, 2026-12-12)

Every change to the formula columns (insert, edit, rename, remove) is one step in the document's history, interleaved
with the edits, in both modes.

- The formula columns are an immutable **formula set** with a revision. A `FormulaChange` in the overlay's history holds
  the set before and after; Do and Revert install it on the document.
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

- R1C1 display (user). More functions, comparisons, `IF`; the detailed specification of behaviour. A whole-column copy
  or virtual copy (user). Find / filter over formula columns. Faster growing ranges.
