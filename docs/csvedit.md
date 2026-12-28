# csvedit

A terminal viewer and editor for CSV and TSV files. It shows the file as a grid, with column headers, row numbers and
columns sized to their content, and it opens large files at once: rows appear while the rest of the file is still being
read. Saving writes back every byte you did not change, so a diff of the file shows only your edits.

Runs on Linux and Windows. It is one of termex's editors; see the main [README](../README.md#install) for the
.NET 10 SDK and the Terminal.Gui submodule. Design: [csvedit-design.md](csvedit-design.md).

```sh
termex path/to/data.csv
termex --as csv path/to/data.txt
```

csvedit has no executable of its own. `./publish.ps1` publishes termex, which hosts it (see the README).

> The first version is complete, with replace and column insert / delete; a filter view, then moving and sorting columns, come next (see
> [csvedit-tracker.md](csvedit-tracker.md)).

## Usage

```sh
termex <file>
termex --as csv <file>
```

A file that cannot be opened (missing, a folder, not valid UTF-8 or UTF-16, or an Excel workbook rather than a CSV
file) is reported in termex and does not open. termex keeps the list of recently used files for all its editors (see
[termex](termex.md)).

## Layout

A file's layout is its delimiter, the number of lines to skip before the data (a report title, say), and whether the
first row after them is a header. csvedit works it out when a file is opened for the first time: the delimiter from the
first lines (comma, tab, semicolon or pipe; tab for `.tsv` and `.tab` files), no lines skipped, and a header.

The file opens straight away when that guess looks right: the first 100 rows all have the same number of fields, none of
them is broken (an unclosed quote, say), and the file is at most 64 MB. Otherwise the **Layout** dialog opens first and
says why (`Rows 1–3 have 1 field, row 4 has 9 fields.`). It shows the first lines of the file with their field counts,
the skipped lines dimmed and the header line bold, and they change as you change the settings. OK opens the file with
the layout chosen; Cancel opens nothing.

Alt+L opens the Layout dialog at any time. A layout you choose is remembered for that file, with the frozen columns, in
`layouts.json` in the csvedit folder (`%LOCALAPPDATA%\csvedit` on Windows, `~/.local/share/csvedit` on Linux, or
`$XDG_DATA_HOME/csvedit` when set), so the file opens with it the next time.

The skipped lines are kept in the file as they are; they are not part of the grid.

## Screen

```
orders.csv ▾                                          row 1,204 / 48,311  col 3 / 9
      A Integer │ B            Text │ C     Date ┃ D Number │ E Text  │ F     Text
      id        │ customer          │ date       ┃ amount   │ status  │ note
1203      10442 │ Acme Ltd          │ 2026-11-02 ┃   120.00 │ shipped │
1204      10443 │ Brightside & Co   │ 2026-11-02 ┃    99.50 │ pending │ call↵first
1205      10444 │ Café Nord         │ 2026-11-03 ┃  1450.00 │ shipped │ ·
customer: Brightside & Co
↑↓←→ Move  Alt+F Formulas  Alt+Z Freeze  ^O Browse               ^P Commands  ^Q Quit
```

- **Column headers** show green spreadsheet letters on the left and muted blue-gray column types on the right.
  Yellow column names appear on a second line only if the file has names. Click either line to select a column.
- **Row numbers:** the data rows, from 1, after the header.
- **Cells:** one line each. A line break in a value shows as `↵`, a tab as `→`, other control characters as their symbols
  (`␀`); a value wider than its column is cut with `…`. A row with fewer fields than the others shows `·` in the missing
  cells. Numeric columns are right-aligned.
- **Frozen file columns** — press Alt+Z in a file column or click the separator after it in either
  header row. The yellow `┃` marks the frozen edge. Repeat to release it. If the columns would
  crowd out the scrolling area, csvedit keeps the current layout and reports the problem.
- **Formula area** — Alt+F switches between the file and formula columns. In either header row,
  click `║` to pin it or drag it to a new position. The pinned divider is a bright cyan `█`.
  Clicking or dragging in the data rows never changes either freeze.
- **Message line:** the cursor cell's column name and value, or a message in its place. At its right are the cursor's row
  and the row count, and its column (after `[read-only]` when the file cannot be written). While the file is still being
  read, the count is followed by `… reading`. The tab shows the file name, with a `*` while there are unsaved changes.
- The last line lists the main keys; Ctrl+P lists every command.

## Column types

csvedit checks the first 100 data rows, ignoring blank cells within those rows. It infers Integer, Decimal, Number,
Boolean (`true` or `false`, ignoring case), Date or DateTime when at least 90% of nonblank values match.
Otherwise it uses Text. For numeric data, the type covering the most values wins. Ties favor Integer,
then Decimal, then floating-point Number. Formula columns use the types of the results in the sample,
excluding errors. Changing their column type affects highlighting and `COLUMNTYPE` but preserves each result.

Text uses a neutral foreground. Integers appear in cyan, decimals in teal, floating-point numbers in blue, dates in muted gold and timestamps in
soft violet. Boolean values use muted green for `true` and tan for `false`. Red identifies nonblank values that
do not match the column type, including values beyond the sample.

A date such as `13/02/2026` establishes day-first order for `01/02/2026` in the same sample. If both orders
fit equally well, the column stays Text. Automatic recognition includes year-first dates, compact `yyyyMMdd`, `ddMMyyyy` and `MMddyyyy`,
English month names and timestamps with a space or `T` before the time.

Right-click a header and choose **Set column type** for that column or the selected columns. The command is
also in the palette. For Date and DateTime, enter a .NET custom format such as `d/M/yyyy`, `M/d/yyyy` or
`yyyy-MM-dd HH:mm:ss`. Uppercase `M` means month and lowercase `m` means minute. Choose **Auto** to restore
inference. These choices affect the current view only and leave the CSV values unchanged.

## Keys

| Key | |
|---|---|
| Arrows, PgUp/PgDn | Move the cursor |
| Home / End | First / last column |
| Ctrl+Home / Ctrl+End | First / last row |
| Tab / Shift+Tab | Next / previous cell, on to the next row |
| Ctrl+Up / Ctrl+Down | Scroll one row, keeping the cursor |
| Shift + a move key | Extend a block while keeping the starting cell current. The next arrow without Shift moves from that cell. |
| Ctrl+A | Select every cell in the active area. The current cell stays, and Shift + a move key starts a new block there. |
| Ctrl+C | Copy the selected cells (or the cursor's) as tab-separated text, the way spreadsheets paste it |
| Alt+C | Copy them as CSV, with the file's delimiter and quoting |
| Ctrl+G | Go to a row: `1204`, or a row and a column: `1204:3`, `1204:amount` (by number or name) |
| Ctrl+Enter | Show the whole value in a file column, or Fill Down in a formula column |
| Ctrl+F; F3 / Shift+F3 | Find; next / previous match (see Search) |
| Alt+N | Count the rows that match the search |
| Ctrl+R (or Ctrl+H) | Replace in the selection, the selected columns or all (see Search) |
| Ctrl+Space | Select the cursor's column (or clear it) |
| Ctrl+Delete | Delete the selected columns or the cursor’s column |
| Ctrl+; | Insert columns after the selection in the same area |
| Ctrl+Shift+; | Insert columns before the selection in the same area |
| Alt+F | Switch between the file and formula areas, creating the first formula column if needed |
| Alt+Z | Freeze through the current file column or unfreeze it |
| Alt+Shift+F | Pin or release the formula divider |
| Alt+Shift+Left / Right | Move the divider one column width and pin it |
| Alt+L | Layout dialog |
| `Copy file path…` (palette) | File path menu of the tab, which termex shows: copies the path (relative to the repository, absolute, or the name) |
| Ctrl+P | Open the command palette near the current cell. Click X or press Esc to close it. |
| Ctrl+O | Browse for another file, with termex's file browser |
| Ctrl+Q | Quit |

Copies go to the terminal's clipboard (OSC 52, up to 1 MB) and to csvedit's own; a selection of more than 64 MB is not
copied.

## Editing

Nothing changes until you commit an edit:

- **F2**, **Enter**, a double click, or typing a character opens the cell's field (typing replaces the value with what
  you type). Enter commits and moves down, Tab / Shift+Tab commit and move right / left, Esc cancels.
- A value with a line break opens in the multi-line editor instead (also **Shift+F2** on any cell): Enter starts a new
  line, Ctrl+Enter or Ctrl+S commits, Esc cancels.
- **Ctrl+F2** renames the cursor's column (the header cell), when the file has a header.
- **Del** clears the selected cells, **Ctrl+X** copies and clears them, **Ctrl+V** (or pasting in the terminal) pastes a block
  at the top left cell of the selection, or at the cursor, and leaves the block selected; a single value fills the selection: tab-separated text as spreadsheets copy it, or text in the file's own delimiter. Rows past the last one
  are added, and columns past the widest row appear in the grid.
- Right-click a cell for cell, column and row commands, or a header for column commands. Opening the menu
  leaves your selection in place. Cell actions apply to the clicked cell. Row and column operations use the
  selection when you click inside it, or the clicked row or column when you click outside it.
  Click an option to run it, or click **X** beside the search field or press **Esc** to dismiss the menu.
  Clicking outside also dismisses it without activating what is underneath.
- Right-click an edited cell and choose **Revert to** followed by the original value. The menu previews long
  values on one line. The command restores the full value, including line breaks.
- Right-click a header and choose **Revert column** to restore the edited data cells in that column. The
  column name and other selected columns stay unchanged.
- **Ctrl+Z / Ctrl+Y** undo and redo. Reverting one cell or an entire column takes one undo step.

Revert is available for changed cells that have an original in the current file snapshot. Newly inserted
rows and formula results have no file value to restore. A save or an operation that rebuilds the snapshot
(such as inserting a column) establishes a new baseline.

Edited cells have an amber background until the file is saved; ` *` after the file name says there are unsaved changes.
A row marked `⚠` is broken in the file (an unclosed quote, say): it is shown split as best it can be, and editing it writes
it well-formed. A value longer than 32,767 characters is shown cut and cannot be edited; a row with more than 1,000 fields
shows `+k fields not shown` on the message line, keeps them, and cannot change its field count. Rows you add are marked `+`.

### Rows

| Key | |
|---|---|
| Alt+; / Alt+Shift+; | Insert an empty row below / above the cursor's |
| Ctrl+D | Duplicate the selected rows (or the cursor's) below them |
| Alt+Delete | Delete the selected rows (or the cursor's) |
| Alt+Up / Alt+Down | Move the selected rows up / down |

Each is one undo step. A row with a value longer than 32,767 characters or more than 1,000 fields cannot be duplicated,
since the copy would lose data. **Edit skipped lines** (in the command palette, when the layout skips lines) edits the lines
above the data in the multi-line editor; after a save the layout skips as many lines as you wrote.

### Columns

Press **Ctrl+;** to insert after the selection or **Ctrl+Shift+;** to insert before it. The new columns
are empty and belong to the same area as the selection. A selected block supplies the columns. Otherwise
the command uses the selected headers or the cursor's column. Selecting three columns inserts three in
one undo step. The cursor moves to the first new column, and no header is selected. Only file column
changes rewrite the CSV data.

If your terminal does not send Ctrl+; or Ctrl+Shift+; (it needs the kitty keyboard protocol), use **Insert column right** or
**Insert column left** in the command palette (Ctrl+P) or the header's right-click menu. Both menus
also offer **Delete columns** if your terminal intercepts **Ctrl+Delete**. This shortcut works in both
areas and deletes the selected columns in one undo step.

- An inserted file column is empty, and so is its name in the header row. Every row that reaches the column gets an empty
  field there; a shorter row is left as it is and shows the column as missing.
- For file column changes every row of the file is rewritten, so on a large file this takes a while: the message line shows the progress, and
  Esc stops it without changing anything.
- Fields you do not touch keep their quoting. A malformed row is written well-formed.
- A file with a row of more than 1,000 fields cannot gain or lose columns; csvedit names the row and changes nothing.

Moving and sorting columns are not there yet.

## Formula columns

Formula columns live only for the session. Each cell can have its own formula or be blank. Saving writes only the file
columns. Reloading the same file or changing its layout keeps the formulas and clears the undo history.

- **Alt+F** creates the first empty formula column to the right of all file columns. Press Alt+F again
  to switch areas. Each area remembers its last active column. The row stays the same. The command
  palette and header menu also offer **Formula area**.
- Click the divider in either header row or press **Alt+Shift+F** to freeze or unfreeze it.
  Dragging the divider pins it where you drop it. If the divider is off screen, the keyboard
  command pins it near the middle. The two areas scroll horizontally on their own and share the
  same rows. Frozen file columns stay fixed on the left. Releasing the divider rejoins the areas
  with the active cell as close as possible to its previous screen position.
- In a narrower window, the divider moves just enough to leave at least three character cells in
  each scrolling area. If that cannot fit, the grid temporarily releases the divider first, then
  the frozen file columns if necessary. Widening the window restores the settings automatically.
  Deleting the last formula column removes the divider.
- Arrows and Tab can move between areas. Shift selection, mouse drags, header selections and **Ctrl+A**
  stay within one area. Formula reference picking can cross the divider.
- **Ctrl+;** and **Ctrl+Shift+;** in the formula area add blank formula columns. A new column starts
  unnamed, with `ƒ` at the right edge of the header. Edit the header to name it. Type a formula starting
  with `=` or press F2 or Enter to edit a cell. Esc cancels the edit. Undo insertion separately with Ctrl+Z.
- Formula editing starts in **Reference** mode. Use the arrow keys to pick a cell. More arrows move the
  highlight and update the same reference. Type an operator to start another pick from the formula cell.
  For example, in an empty C2, press F2, Left, `+`, Left, Left to enter `=B2+A2`.
- Press **F2** again to move the text caret with the arrows. F2 switches back to picking references.
  In either mode, **F4** cycles the reference at the caret through `A1` → `$A$1` → `A$1` → `$A1` → `A1`.
  Select part of the formula to cycle all references in that selection. Enter commits and Esc cancels.
- Press **Ctrl+Enter** on a formula cell to **Fill Down** through the last data row. To stop earlier, select a
  single-column rectangle starting with the source formula. Fill Down overwrites the cells below the source in
  one undo step. For example, filling `=A2*B$1` down from row 2 puts `=A3*B$1` in row 3. If your terminal sends
  Ctrl+Enter as Enter, use **Fill Down** in the command palette (Ctrl+P).
- Inserting rows leaves new formula cells blank. Moving, duplicating or deleting rows carries their formulas
  with them. Relative references keep their offsets and fixed rows keep their numbers. Ctrl+Z and Ctrl+Y undo
  and redo the row and formula changes together.
- Use A1 references such as `A1` and `$A$1`. The letters follow the view and the row numbers match the gutter. A formula
  can read any row in a column to its left, and rows above it in its own column. For example, type `=A1*B1` on the first
  data row of a formula column to the right of A and B.
- Press **Ctrl+Space** while editing a formula to pick a function. The status line shows the signature
  of the enclosing call. See the [function reference](csvedit-functions.md) for arguments and examples.
- Use comparisons, percentages and Boolean literals alongside arithmetic and `&` for joining text.
  For example, `=IF(B1=0,"",A1/B1)` skips division when B1 is zero. Use ranges such as `A1:B3` or
  `A:A` in functions such as `SUM`, `MIN` and `COUNTIF`.
- `RAW(A1)` reads the current file text, including leading zeros. `TYPE(A1)` reports the value type and
  `COLUMNTYPE(A1)` reports the column type. For example, `=IFERROR(PARSEDATE(RAW(A1),"dd/MM/yyyy"),"")`
  converts dates in the specified format and shows an empty cell on failure.
- Full mode (files up to 64 MB with the default limit) computes values after the file is read and updates them after edits.
  In basic mode, live values are computed for visible rows and follow edits. The entire column uses stored
  values if any formula has a relative reach above 256 rows, references its own column, or uses a whole-column range,
  a range with a fixed row, or a range outside the live limits. A single fixed cell such as `A$7` can be live.
- Stored columns compute on entry and when you press **F9** or choose **Recalculate formulas** from the command palette.
  An ordinary cell edit leaves their values as computed. Row operations, file-column changes, a Replace that changes
  cells, a reload, and a layout change mark stored results stale. A stale column shows `ƒ!` in its header and dims its
  values. A column without stored values shows `…`. Live columns that depend on stale or missing stored results also
  show `ƒ!`. The status line gives the reason a column is stored and reports its state. Esc cancels recalculation and
  keeps any previous values.
- Use Ctrl+C or Alt+C to copy values in view order and paste them into file columns. A copy can wait for calculation, and
  Esc cancels the wait. Copy refuses stale or missing stored results. **Show value** in the palette shows the whole
  computed value, including a stale value when available. Delete clears selected formula cells. Ctrl+X refuses selections containing formula cells,
  and paste refuses blocks that would cover a formula column. Find, Count and Replace work on file columns only.
- Ctrl+G takes a view column number or a raw header or formula name, such as `3:amount`. Use a number to go to an unnamed
  column.

## Saving

Ctrl+S saves. Every byte you did not change is written back as it was: the quoting, the line endings and the spacing of
untouched rows and fields, the byte order mark, a missing final line break. An edited field keeps its quotes, and a field
that needs quotes gets them. New rows use the file's line ending and, in a file where every field is quoted, quote every
field. The save is checked afterwards: the file on disk must be exactly what was written.

- A large file is still being read when you save: csvedit finishes reading it first (`Reading the file… n rows`; Esc
  stops the save).
- If the file changed on disk since it was read, csvedit asks Overwrite / Reload / Cancel.
- A layout change with unsaved changes asks Save / Discard / Cancel. Quitting termex or closing the tab asks the same
  question about the unsaved changes of the tab.

Large edits are held in memory up to a limit (32 MB); past it csvedit writes the document to a temporary file and goes on
from there (`Making room for more edits…`). Undo still goes back through those edits; when even the older ones no longer
fit, a single undo may take back many edits at once, and the message line says so. Temporary files are deleted when you
close the file.

## Changes on disk

While a file is open, csvedit checks it every second. A file that changed and has no unsaved edits in csvedit is reloaded;
with unsaved edits, csvedit asks Keep mine / Reload. A deleted file with unsaved edits asks Keep / Close: Keep goes on, and
Ctrl+S writes the file again. A deleted file without edits can only be closed, since csvedit reads its rows from the file;
Close closes the file's tab.

A file up to 64 MB whose time stamp changed but whose bytes did not (after `touch`, say) is not a change. A larger file
is compared by its size and time stamp only, so a touch counts as a change there.

## New and read-only files

Opening a path in termex that does not exist asks `Create <name>?`. The new file is UTF-8 with your system's line
ending, comma-separated (tab for `.tsv` and `.tab`), with no header row, and starts with one empty row of one column; it
is written at the first save and then added to the recent files. **Insert column right** (command palette) adds a
second column, as does pasting a wider block. The folder must exist. A file you cannot write opens read-only: the message line says `[read-only]` before the position, and viewing, search and
copy work but nothing can be changed. The file is checked again each second while it is read-only, so when another program
lets go of it (Excel, say, closes it) the mark goes and the message line says `The file can be written again`. A writable
file is not checked for write access, so csvedit does not hold it open for writing.

## Search

Ctrl+F opens the search bar above the grid. It searches the selected columns (click column names, or Ctrl+Space),
or every column when none is selected, with the options of the bar: case, whole word, regular expression. Exact,
starts-with and ends-with searches are regular expressions: `^Paris$`, `^Par`, `ris$`. Enter goes to the next match and
F3 / Shift+F3 to the next / previous one, wrapping at the ends; a match that is off the screen is shown in the middle of the
rows. The search runs in the background over the whole file, and Esc stops it. Alt+N (in the grid or the search bar) or the palette's "Count matching rows" counts the rows that match.

### Replace

Ctrl+R opens the Replace dialog (Ctrl+H does too, in terminals that send it apart from Backspace, as the Windows console
does); so does the palette's "Replace".

- **Find** is prefilled with the search bar's text and options. **Replace with** is the text each match becomes; with the
  regex option on, `$1` is the first group of the match. Alt+C, Alt+W and Alt+R toggle case, whole word and regex. Enter,
  or **Replace all** (the default button), runs it; Esc or **Cancel** changes nothing. An empty Find, or a regex that does
  not compile, keeps the dialog open with its message.
- The Find text and the options become the search bar's afterwards, so F3 finds what was replaced.
- **Scope:** a selection of several cells is its rectangle; otherwise the selected columns (click their names, or Ctrl+Space),
  otherwise every column. Every data row is searched; the header row is never changed. The line under the fields says
  which: `In the selection: rows 3–10, columns 2–4`, `In the columns amount, status`, or `In all columns`.
- **Skipped values:** a value longer than 32,767 characters, and a malformed row (an unclosed quote, say), are never
  changed; a matching one is counted. Fields beyond 1,000 in a row are not searched, so they are not counted either.
- **Message:** `312 replaced in 120 rows`, then `· 2 truncated values skipped` or `· 1 malformed row skipped` when there
  are any; `No matches` when nothing matched. A regex that takes too long on a value stops the replace with `The pattern
  timed out; nothing was replaced.`
- **Undo:** one Ctrl+Z reverts a whole replace, however many cells it changed. A large replace runs in the background
  (`Replacing… 12,000 rows — Esc cancels`); Esc cancels it, and then nothing has changed.
- A file still being read is waited for, as a save waits (Esc stops the wait). A read-only file, or an edit, save or
  another replace in progress, refuses the replace with its message.

## Mouse

The wheel scrolls the rows; a click places the cursor; a drag selects a block of cells and keeps the first one current; a click on a row number selects the
row; a click on a column name selects the column, and a right-click on it offers the column commands; a click on a header separator freezes or unfreezes; the hints line (a click on a hint performs its key)
and the dialogs take clicks.
