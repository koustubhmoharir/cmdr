# csvedit

A terminal viewer and editor for CSV and TSV files. It shows the file as a grid, with a header row, row numbers and
columns sized to their content, and it opens large files at once: rows appear while the rest of the file is still being
read. Saving writes back every byte you did not change, so a diff of the file shows only your edits.

Runs on Linux and Windows. Built from this repository alongside cmdr; see the main [README](../README.md#install) for the
.NET 10 SDK and the Terminal.Gui submodule. Design: [csvedit-design.md](csvedit-design.md).

```sh
dotnet run --project src/Csvedit -- path/to/data.csv
dotnet publish src/Csvedit -c Release -r win-x64      # or linux-x64 → csvedit(.exe)
```

`./publish.ps1` publishes csvedit with the other tools (see the README).

> The first version is complete, with replace and column insert / delete; a filter view, then moving and sorting columns, come next (see
> [csvedit-tracker.md](csvedit-tracker.md)).

## Usage

```sh
csvedit <file>
csvedit
csvedit --version
```

`csvedit <file>` opens the file. `csvedit` alone shows the recently used files: Enter opens the selected one, a number
selects by position, Ctrl+O opens a file through a file dialog, and Ctrl+Q quits. A file that cannot be opened (missing,
a folder, not valid UTF-8 or UTF-16, or an Excel workbook rather than a CSV file) is reported as
`csvedit: <path>: <message>` and csvedit exits with status 1; a usage error exits with status 2.

Every file opened is remembered in `%LOCALAPPDATA%\csvedit\recent.json` on Windows and
`~/.local/share/csvedit/recent.json` on Linux (`$XDG_DATA_HOME/csvedit/recent.json` when set).

## Layout

A file's layout is its delimiter, the number of lines to skip before the data (a report title, say), and whether the
first row after them is a header. csvedit works it out when a file is opened for the first time: the delimiter from the
first lines (comma, tab, semicolon or pipe; tab for `.tsv` and `.tab` files), no lines skipped, and a header.

The file opens straight away when that guess looks right: the first 100 rows all have the same number of fields, none of
them is broken (an unclosed quote, say), and the file is at most 64 MB. Otherwise the **Layout** dialog opens first and
says why (`Rows 1–3 have 1 field, row 4 has 9 fields.`). It shows the first lines of the file with their field counts,
the skipped lines dimmed and the header line bold, and they change as you change the settings. OK opens the file with
the layout chosen; Cancel goes back to the recent files (or exits, for a file given on the command line).

Alt+L opens the Layout dialog at any time. A layout you choose is remembered for that file, with the frozen columns, in
`layouts.json` next to `recent.json`, so the file opens with it the next time.

The skipped lines are kept in the file as they are; they are not part of the grid.

## Screen

```
orders.csv ▾                                          row 1,204 / 48,311  col 3 / 9
  #   id     │ customer          │ date       ┃ amount │ status    │ note
1203  10442  │ Acme Ltd          │ 2026-11-02 ┃  120.00│ shipped   │
1204  10443  │ Brightside & Co   │ 2026-11-02 ┃   99.50│ pending   │ call↵first
1205  10444  │ Café Nord         │ 2026-11-03 ┃ 1450.00│ shipped   │ ·
customer: Brightside & Co
↑↓←→ Move  Alt+F Freeze  ^O Open  Alt+L Layout                    ^F1 Commands  ^Q Quit
```

- **Title bar:** the file name (a click opens the file path dialog, as Shift+F1 does), then the cursor's row and the row
  count, and its column. While the file is still being read, the count is followed by `… reading`.
- **Header row:** the column names; without a header, the columns are named `A`, `B`, … `AA` as in a spreadsheet. A click
  on a column's name selects it (Ctrl+Space does the same for the cursor's column).
- **Row numbers:** the data rows, from 1, after the header.
- **Cells:** one line each. A line break in a value shows as `↵`, a tab as `→`, other control characters as their symbols
  (`␀`); a value wider than its column is cut with `…`. A row with fewer fields than the others shows `·` in the missing
  cells. Numeric columns are right-aligned.
- **Frozen columns:** Alt+F freezes every column up to the cursor's, which then stay on the screen while the others scroll;
  a heavy `┃` marks the edge. Alt+F on the same column, or a click on `┃`, unfreezes them. A click on any column separator
  freezes the columns to its left.
- **Message line:** the cursor cell's column name and value.
- The last line lists the main keys; Ctrl+F1 lists every command.

## Keys

| Key | |
|---|---|
| Arrows, PgUp/PgDn | Move the cursor |
| Home / End | First / last column |
| Ctrl+Home / Ctrl+End | First / last row |
| Tab / Shift+Tab | Next / previous cell, on to the next row |
| Ctrl+Up / Ctrl+Down | Scroll one row, keeping the cursor |
| Shift + a move key | Select a block of cells from the cursor |
| Ctrl+A | Select every cell |
| Ctrl+C | Copy the selected cells (or the cursor's) as tab-separated text, the way spreadsheets paste it |
| Alt+C | Copy them as CSV, with the file's delimiter and quoting |
| Ctrl+G | Go to a row: `1204`, or a row and a column: `1204:3`, `1204:amount` (by number or name) |
| Ctrl+Enter | Show the cursor's value whole, line breaks included |
| Ctrl+F; F3 / Shift+F3 | Find; next / previous match (see Search) |
| Alt+N | Count the rows that match the search |
| Ctrl+R (or Ctrl+H) | Replace in the selection, the selected columns or all (see Search) |
| Ctrl+Space | Select the cursor's column (or clear it) |
| Alt+F | Freeze the columns through the cursor's, or unfreeze |
| Alt+L | Layout dialog |
| Shift+F1 | File path dialog: copies the path (relative to the repository, absolute, or the name) |
| Ctrl+F1 | Command palette |
| Ctrl+O | Open another file |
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
  at the cursor: tab-separated text as spreadsheets copy it, or text in the file's own delimiter. Rows past the last one
  are added, and columns past the widest row appear in the grid.
- **Ctrl+Z / Ctrl+Y** undo and redo, one step per edit, paste or clear.

Edited cells have an amber background until the file is saved; ` *` after the file name says there are unsaved changes.
A row marked `⚠` is broken in the file (an unclosed quote, say): it is shown split as best it can be, and editing it writes
it well-formed. A value longer than 32,767 characters is shown cut and cannot be edited; a row with more than 1,000 fields
shows `+k fields not shown` on the message line, keeps them, and cannot change its field count. Rows you add are marked `+`.

### Rows

| Key | |
|---|---|
| Ins / Alt+Ins | Insert an empty row below / above the cursor's |
| Ctrl+D | Duplicate the selected rows (or the cursor's) below them |
| Ctrl+Delete | Delete the selected rows (or the cursor's) |
| Alt+Up / Alt+Down | Move the selected rows up / down |

Each is one undo step. A row with a value longer than 32,767 characters or more than 1,000 fields cannot be duplicated,
since the copy would lose data. **Edit skipped lines** (in the command palette, when the layout skips lines) edits the lines
above the data in the multi-line editor; after a save the layout skips as many lines as you wrote.

### Columns

**Insert column left**, **Insert column right** and **Delete columns** are in the command palette (Ctrl+F1), and a
right-click on a column name offers the three. They act on the columns of the selection, or the cursor's column: with
three columns selected, an insert adds three. Each is one undo step.

- An inserted column is empty, and so is its name in the header row. Every row that reaches the column gets an empty
  field there; a shorter row is left as it is and shows the column as missing.
- Every row of the file is rewritten, so on a large file this takes a while: the message line shows the progress, and
  Esc stops it without changing anything.
- Fields you do not touch keep their quoting. A malformed row is written well-formed.
- A file with a row of more than 1,000 fields cannot gain or lose columns; csvedit names the row and changes nothing.

Moving and sorting columns are not there yet.

## Formula columns

A formula column computes one value per data row and lives only while the file is open in csvedit. Saving writes the file
columns. Reloading the same file or changing its layout keeps the formulas and clears the undo history.

- Use **Insert formula column left** or **right** in the command palette or the header's right-click menu. Type a formula
  starting with `=` and press Enter. To edit the whole column's formula, press F2 or Enter on one of its cells. To rename it,
  edit its header. Remove it with **Delete columns**. Ctrl+Z and Ctrl+Y undo and redo these changes.
- Use A1 references such as `A1` and `$A$1`. The letters follow the view and the row numbers match the gutter. A formula
  can read any row in a column to its left, and rows above it in its own column. For example, type `=A1*B1` on the first
  data row of a formula column to the right of A and B.
- Formulas support numbers, double-quoted text, parentheses, `+`, `-`, `*`, `/`, `^` and `&` (join text). The functions
  are `LEN`, `LEFT`, `RIGHT`, `MID` and `SUM`. Use ranges such as `A1:B3` or `A:A` inside `SUM`.
- Full mode (files up to 64 MB with the default limit) computes values after the file is read and updates them after edits.
  In basic mode, live values are computed for visible rows and follow edits. A formula is stored if its relative
  reach exceeds 256 rows, it references its own column, or it uses a whole-column range, a range with a fixed row, or
  a range outside the live limits. A single fixed cell such as `A$7` can be live.
- Stored columns compute on entry and when you press **F9** or choose **Recalculate formulas** from the command palette.
  An ordinary cell edit leaves their values as computed. Row operations, file-column changes, a Replace that changes
  cells, a reload, and a layout change mark stored results stale. A stale column shows `ƒ!` in its header and dims its
  values. A column without stored values shows `…`. Live columns that depend on stale or missing stored results also
  show `ƒ!`. The status line gives the reason a column is stored and reports its state. Esc cancels recalculation and
  keeps any previous values.
- Use Ctrl+C or Alt+C to copy values in view order and paste them into file columns. A copy can wait for calculation, and
  Esc cancels the wait. Copy refuses stale or missing stored results. Ctrl+Enter shows the whole computed value, including
  a stale value when available. Delete and Ctrl+X refuse selections containing formulas,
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
- Ctrl+Q, Ctrl+O and a layout change with unsaved changes ask Save / Discard / Cancel.

Large edits are held in memory up to a limit (32 MB); past it csvedit writes the document to a temporary file and goes on
from there (`Making room for more edits…`). Undo still goes back through those edits; when even the older ones no longer
fit, a single undo may take back many edits at once, and the message line says so. Temporary files are deleted when you
close the file.

## Changes on disk

While a file is open, csvedit checks it every second. A file that changed and has no unsaved edits in csvedit is reloaded;
with unsaved edits, csvedit asks Keep mine / Reload. A deleted file with unsaved edits asks Keep / Close: Keep goes on, and
Ctrl+S writes the file again. A deleted file without edits can only be closed, since csvedit reads its rows from the file;
Close goes back to the recent files.

A file up to 64 MB whose time stamp changed but whose bytes did not (after `touch`, say) is not a change. A larger file
is compared by its size and time stamp only, so a touch counts as a change there.

## New and read-only files

`csvedit <path>` for a file that does not exist asks `Create <name>?`. The new file is UTF-8 with your system's line
ending, comma-separated (tab for `.tsv` and `.tab`), with no header row, and starts with one empty row of one column; it
is written at the first save and then added to the recent files. **Insert column right** (command palette) adds a
second column, as does pasting a wider block. The folder must exist. A file you cannot write opens read-only: the title says `[read-only]`, and viewing, search and copy work
but nothing can be changed.

## Search

Ctrl+F opens the search bar above the hints line. It searches the selected columns (click column names, or Ctrl+Space),
or every column when none is selected, with the options of the bar: case, whole word, regular expression. Exact,
starts-with and ends-with searches are regular expressions: `^Paris$`, `^Par`, `ris$`. Enter goes to the next match and
F3 / Shift+F3 to the next / previous one, wrapping at the ends; the search runs in the background over the whole file,
and Esc stops it. Alt+N (in the grid or the search bar) or the palette's "Count matching rows" counts the rows that match.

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

The wheel scrolls the rows; a click places the cursor; a drag selects a block of cells; a click on a row number selects the
row; a click on a column name selects the column, and a right-click on it offers the column commands; a click on a separator freezes or unfreezes; the title, the hints line
and the dialogs take clicks.
