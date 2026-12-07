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

> This guide follows the work in progress. Viewing works; editing, saving, search and copy are being built (see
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
| Ctrl+Space | Select the cursor's column (or clear it) |
| Alt+F | Freeze the columns through the cursor's, or unfreeze |
| Alt+L | Layout dialog |
| Shift+F1 | File path dialog: copies the path (relative to the repository, absolute, or the name) |
| Ctrl+F1 | Command palette |
| Ctrl+O | Open another file |
| Ctrl+Q | Quit |

Copies go to the terminal's clipboard (OSC 52, up to 1 MB) and to csvedit's own; a selection of more than 64 MB is not
copied.

## Search

Ctrl+F opens the search bar above the hints line. It searches the selected columns (click column names, or Ctrl+Space),
or every column when none is selected, with the options of the bar: case, whole word, regular expression. Exact,
starts-with and ends-with searches are regular expressions: `^Paris$`, `^Par`, `ris$`. Enter goes to the next match and
F3 / Shift+F3 to the next / previous one, wrapping at the ends; the search runs in the background over the whole file,
and Esc stops it. Alt+N (with the focus in the grid) or the palette's "Count matching rows" counts the rows that match.

## Mouse

The wheel scrolls the rows; a click places the cursor; a drag selects a block of cells; a click on a row number selects the
row; a click on a column name selects the column; a click on a separator freezes or unfreezes; the title, the hints line
and the dialogs take clicks.
