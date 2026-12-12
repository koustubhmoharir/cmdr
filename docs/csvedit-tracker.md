# csvedit implementation tracker

This file tracks the work for [csvedit-design.md](csvedit-design.md). Work goes in milestone order, and each milestone ends
with at least one commit prefixed `csvedit:`, or `core:` for shared code.

**When an item is done, tick it and name the commit.**

Items marked *(Windows)* can only be verified by the user on Windows. Every item follows the design's "Engineering rules".
The first version is M0a–M5.

## M0. Shared pieces

- [x] M0a: dbx's grid in `Shared.Tui.Grid` (`DataGrid`, `GridLayout`, `CursorRow`, `GridPosition`, `GridColumnSelection`)
      behind `IGridData` / `IGridModel`; dbx's `ResultGridData`. dbx unchanged. (8b1a8d1)
- [x] M0b: `GridSearch` (over `IGridData`, cancellable) and `GridSearchController` (behind `IGridSearchHost`) in
      `Shared.Tui.Grid`; dbx unchanged. (c2b849f)
- [x] M0c: `AtomicFile.WriteExact(path, Action<Stream>)`, the streaming save with every rule of `AtomicFile`. (94a1822)

## M1. Scaffolding

- [x] `src/Csvedit.Core`, `src/Csvedit` (`csvedit` executable), `tests/Csvedit.Core.Tests`, `tests/Csvedit.Tests`, all in
      `Cmdr.slnx`, with the Terminal.Gui fork reference set up like mdedit's. (e16306b)
- [x] `csvedit --version`, plus usage for bad arguments, with Program tests. (e16306b)
- [x] `publish.ps1` publishes and installs `csvedit`. (e16306b)

## M2. CSV core (Csvedit.Core)

- [x] CsvPaging ported to `Csvedit.Core.Csv` with all its tests (opt-in benchmarks as visible skips). (e16306b)
- [x] Limits as parameters (`CsvReadLimits` on `CsvFormat`; csvedit sets 1,000 fields in M3a). (19dbc56)
- [x] The writer writes to a `Stream` (for `AtomicFile`), byte-identical to the temp-file writer. (19dbc56)
- [x] Quoting kept: an edited field keeps its quotes; new rows follow the file's style. (448292a)
- [x] Workbook signature (`.xlsx` ZIP, `.xls` OLE) refused with a message. (19dbc56)
- [x] `CsvSearch` replaced by `SearchPattern` plus a column scope. (448292a)

## M3. Document model (Csvedit.Core)

- [x] Layout (delimiter, skip, header), the guess and its acceptance rule (100 records agree, under 64 MB), the layout store. (17d4160)
- [x] Background sparse index, page cache with its budget. (91f8c99)
- [x] Snapshot at the first edit. (b9ffaa1)
- [x] Overlay: piece list, edited cells, missing cells, malformed / truncated / hidden fields; the budget. (94bdd3c)
- [x] Generations and consolidation; bulk operations as generations; disk budget. (1c518ec)
- [x] Undo / redo across generations. (94bdd3c, 1c518ec)
- [x] Save plan through `ReplaceRanges` into `AtomicFile`, verified. (a9d7bc7, b9ffaa1)
- [x] The document searchable in the background (the `IGridData` adapter is in the app, M4). (79506dc)

## M4. Viewer

- [x] Program and host: picker, Ctrl+O, recent list (`csvedit/recent.json`), load errors. (42a3dae)
- [x] Main window: grid, header, gutter, frozen columns, title, message and hints lines, palette. (42a3dae)
- [x] Column widths: also sample the last rows once the index is complete (the first 200 rows alone cut wider values further down). (e59ea14)
- [x] Layout dialog, also shown first when the guess is not used. (15de6dd)
- [x] Selection, copy (TSV, CSV), Ctrl+G, find (background walk, Count), mouse. (9d1cbe0)
- [x] `docs/csvedit.md` started; README links it. (15de6dd)

## M5. Editor

- [x] Inline and multi-line cell editing; the header. (aa9194e)
- [x] Row operations: insert, duplicate, delete, move; paste of a block. (paste: aa9194e; rows: a2c7f52)
- [x] Edit skipped lines (palette only). (a2c7f52)
- [x] Undo / redo, save, unsaved-changes flow, external changes, new files, read-only files. (a2c7f52, e59ea14)
- [ ] Windows acceptance pass. *(Windows)*

## M6. Replace

- [x] Replace in the selection or the scope, small as overlay edits, large as a generation; `SearchPattern.Replace`. Ctrl+R (Ctrl+H is Backspace on Unix terminals). (engine 8e4d68e; dialog: this commit)

## M7. Filter

- [ ] Filter view in `Shared.Tui.Grid`, in csvedit and dbx.

## Feedback on the first version

- [x] A new file has one column and there is no column command yet, so typing a value and Tab cannot start a second
      column (only a wider paste can). Decision: column commands (insert left / right, delete) as generations. (this commit)
- [x] Right-click a cell for grouped cell, column and row commands. Right-click a header for column commands.
- [x] Alt+N (Count) works only with the focus in the grid, not from the search field. (SearchBar.PassThroughKeys)
- [x] Confirm a changed stat by the content hash for files under 64 MB, so that a touch (same bytes) is not a change.
- [x] A clean document whose file changed on disk crashed on the next read of an uncached page (before the one-second check): the row reads as malformed ("The file changed on disk; reloading.") and the check reloads.

## Formula columns

Design: [csvedit-formulas.md](csvedit-formulas.md) (session-only formula columns, full and basic mode).

- [x] F1: `ColumnMap`, identity map threaded through the window. (d71b883)
- [x] F2: Core expression model (lexer, parser, binding, ordering check, formatter, values, reference evaluator). (3421fe9)
- [x] F3: Formula set in the undo history (`EditFormulas`, generations, collapse, save; reload wiring in F4). (84b3bfe)
- [x] F4a: Full mode engine: background job over a snapshot, work bound and result budget, `FormulaEngine` keyed
      publication, the mode from the file base. (ebcc5d4)
- [x] F4b-1: Formula columns in the window: map from the formula set with identity remapping, engine per document,
      rendering (`ƒ`, view letters, computed style), insert left/right, edit with `Formula as on row N`, rename, delete
      (formula-only and mixed), file inserts at a formula gap. (b429714)
- [x] F4b-2: Refusals (Delete, Cut, Paste, Replace, Find scope), copy of computed values and the value viewer, Go to by
      raw names, reload/layout change carrying the set, status line, user guide. (84667e9)
- [x] F5: Basic mode: classification and live pages; copy of live columns page by page. (ca754fa)
- [x] F6a: Basic mode stored values in Core: paged value store spilling to temp files, `StructureVersion`, whole-document
      stored job (evaluation on entry, Recalculate, all-or-none publication), stale states, copy. (ac603ce)
- [x] F6b: Stored values in the window: F9 and palette, Esc, progress, `ƒ!` and stale cells, copy, docs. (this commit)
- [x] F7: Independent formula cells, explicit Fill Down (Ctrl+Enter), sparse definitions and row operations with undo.
- [x] F8: Insertion preview, colored header letters and names, right-aligned formula marks, single-click header menu.
- [x] F9: Arrow-key reference entry, F2 mode switch and F4 cycling at the caret or within a selection.
- [x] F10. Two-row headers, type inference, manual types and date formats, and distinct colors for types, Boolean values and mismatches.
- [x] F11. Typed formula values, [expanded functions](csvedit-functions.md), completion and signature help.
- [x] F12. Separate file and formula areas, area-specific insertion and selection, Alt+F navigation and a pinnable divider with independent horizontal scrolling.
