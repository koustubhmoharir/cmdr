# Scratchpad design

A scratchpad is a file of blocks on an endless two-dimensional canvas: notes, lists and small grids, placed freely. termex opens it
in an editor of its own and saves every change by itself. The file is ordinary AsciiDoc, so any AsciiDoc viewer shows its content.

Status: built. What is left for later is at the end.

## File format

```asciidoc
= Ideas
:termex-scratchpad: 1
:hardbreaks-option:

.Release plan
[x=0,y=0,w=30]
****
Ship *Friday*, see `notes.txt`.
Second line.
****

.To do
[x=-44,y=12,w=30]
* first *bold*
** nested

.Parts
[%header,x=33,y=0,cols="12,5,7"]
|===
|Name |Qty |Price

|*Nut* |4 |3
|===
```

- **Header.** An optional title, then attribute entries. `:termex-scratchpad:` holds the version of the format, 1.
  `:hardbreaks-option:` keeps the line breaks of the text as they are typed, here and in other viewers.
- **Blocks.** A flat list, with blank lines between. The type follows from the construct; there is no attribute for it.

  | Block | Construct | Content |
  | --- | --- | --- |
  | Text | Sidebar, `****` | Any AsciiDoc. The delimiter is longer than any such line in the content |
  | List | Bullet list | Items with inline formatting and line breaks, nested |
  | Grid | Table, `\|===` | Cells with inline formatting and line breaks. A `\|` in a cell is escaped by the editor |

- **Place.** `x` and `y` are the column and row of the block's top left corner, `w` and `h` its size. All four include the
  border. Coordinates may be negative. Without `w` or `h` the block is as large as its content and caption. A given size is at least 3.
- **Caption.** The block title (`.Release plan`).
- **Grid columns.** `cols` holds the width of each column's text in cells, without the lines between them, or `~` for a column
  as wide as its text. The width of a single column is written `1*12`. Other viewers read the numbers as
  proportions. `%header` makes the first row a header.
- **Colours** are roles on a part of a text, `[.red]#late#`: red, orange, yellow, green, teal, blue, purple or gray. Each is a text colour with a
  background of its own, so that it looks the same on dark and light terminals. The names are fixed and the colours belong to the
  editor, so they can change without a change of the file. The innermost one counts.
- **Text that AsciiDoc would read as structure or drop** in an item, cell or caption is written with `{empty}`: in front of an
  empty line or one that starts like a list item, a block or a directive, behind a line that ends in a blank, and after a `::`
  that would make a term. The editor does not show it.
- **Limits.** Coordinates lie within ±1,000,000 and sizes within 10,000. A scratchpad has at most 1 MB.
- **Order.** A later block is in front of an earlier one where they overlap.

### Strictness

A file is a scratchpad only when the editor can keep everything in it. Any other content (a paragraph or a comment between
blocks, a block without a place, an unknown version) means the AsciiDoc editor opens the file, with a message that names the
line and the reason. An unknown attribute of a block is kept as it is.

An edit rewrites the source of the changed block only. Every other byte of the file stays.

## The cursor

The cursor is always at one of these places. Enter goes one level in and Esc one level out.

| Place | Arrows | Shift+arrow | Alt+arrow | Ctrl+arrow |
| --- | --- | --- | --- | --- |
| Canvas | One cell; held down, 4 columns or 2 rows | | | Nearest block |
| On an edge | Along the edge, onto the block, or off it | Resize: the edge moves, and the cursor with it | | Nearest block |
| On a block | To the edge on that side | Move the block | | Nearest block |
| On a list item | Up, Down: other items. Left: parent. Right: first child | Select several items | Up, Down: move the item. Left, Right: its level | Nearest block |
| On a grid cell | Other cells | Select several cells | Move the row or column | Nearest block |
| Inside text, an item or a cell | Text cursor | Select text | | Left, Right: by word |

- **Held arrows** go faster on the canvas only, and stop at the edge of a block, so that none is jumped over. This needs a
  terminal that reports repeated keys (kitty keyboard protocol). Elsewhere every arrow goes 4 columns or 2 rows, and Alt+arrow
  goes one cell.
- **Crossing a block** takes the cursor from the canvas to the edge, onto the block, to the opposite edge and off it. On the
  block it keeps the row and column it came by: from the left on row 5, Right leads to the right edge at row 5, and Up to the
  top edge at the column it came by.
- **Edges.** Shift with an arrow across the edge moves the edge; with an arrow along it, nothing happens. On a corner the
  cursor is on both edges, and each arrow moves the one it crosses. Resizing sets `w` or `h`. "Fit to content" removes them.
  Shift+Enter on a right edge fits the width to the content, and on a bottom edge the height at the block's width; on a corner
  the width comes first. A size up to 120 columns or 40 rows follows the content again; a larger one is set to 120 or 40, and
  the content wraps or scrolls in it. The cursor stays on its edge, and it is one step of undo. On a left or top edge it does
  nothing.
- **Overlaps.** The block the cursor is on is drawn in front and keeps the cursor while it is on any cell of the block, its
  edges included. Off the block, the cursor is on whatever is in front there.
- **Inside** a list or grid, moving past the start or end of an item or cell goes on in the next one, still inside. Up and Down
  do so from the first and last line, and keep the column. A selection of text stays within one item or cell.
- **Selecting cells** keeps the cell where it started as the current one: Shift and a drag move the opposite corner, typing goes
  into the start, and the next arrow without Shift goes on from there, as in csvedit. Ctrl+A keeps the current cell too.
- **Pasting on cells** takes the text as a block of values with tabs and line breaks, as spreadsheets copy it. It starts at the top
  left selected cell, which becomes the current one, adds the rows and columns that the grid lacks, and leaves the block selected. A single value fills the
  selected cells. csvedit and dbx's table designer do the same. Inside a cell a paste is text.
- **Leaving.** From inside, and at the first and last item or cell, arrows do not leave the block.
- **Nearest block.** Of the blocks that lie in the direction, those that overlap the current row or column range come before
  others; the distance counts a row as two columns. The cursor lands on the block. The opposite arrow leads back.
- **Tab, Shift+Tab** outside of items, cells and text step through all blocks, those hidden behind others included.

## The mouse

| Place | Click | Double click | Drag |
| --- | --- | --- | --- |
| Canvas | Cursor there | Menu of new blocks | Moves the view |
| Edge | Cursor there | | Moves the edge; on a corner both |
| Block | Onto the block; when the cursor is on it already, in | Into the text there | Moves the block |
| Item or cell, with the cursor in the block | Onto the item or cell | Into its text | Selects items or cells |
| Text, with the cursor inside one | Text cursor there | Selects the word | Selects text |

- The place under the pointer decides, as Shift+arrow does by the place of the cursor. One drag is one step of undo.
- A click on formatted text finds the same character in the source, by the offsets that mdedit's layout keeps.
- **Right click** puts the cursor there and shows the commands of that place in a menu. A selection under the pointer stays.
- **The wheel** moves the view, with Shift or a horizontal wheel sideways. The cursor stays; the next key brings it back into view.
- The view does not follow the cursor for the mouse, so that what is under the pointer stays there. While an edge or block is
  dragged to the border of the view, or a selection past it, each motion moves the view by one cell.

## Editing

| Place | Enter | Shift+Enter | Tab, Shift+Tab | Alt+; | Delete |
| --- | --- | --- | --- | --- | --- |
| Canvas | | | Next, previous block | Menu: text, list, grid | |
| On an edge | Onto the block | Right or bottom edge: fit to content | Next, previous block | | |
| On a block | In | | Next, previous block | | Remove the block |
| On a list item | In | | Its level | New item below | Remove the item and those under it |
| On a grid cell | In | | Next, previous cell | New row below | Clear the text |
| Inside text | New line | New line | Indent, outdent | | |
| In a list item of a text block | New item | New line | Its level | | |
| Inside an item | New item | New line | Its level | | |
| Inside a cell | Cell below | New line | Next, previous cell | New row below | |

- **Rows and columns.** Alt is for rows and Ctrl for columns, as in csvedit. Alt+; and Alt+Shift+; add a row below and above,
  Ctrl+; and Ctrl+Shift+; a column right and left, also from inside a cell. On a cell, Alt+Delete removes the selected rows and
  Ctrl+Delete the selected columns; the last row and column stay. Inside a cell, Ctrl+Delete deletes a word.
  The keys with a semicolon need the kitty keyboard protocol; the palette has these commands too.
- **Alt+Shift+;** on an item adds one above.
- **Bold, italic and colours.** Ctrl+B, Ctrl+I and Alt+B format a selection or set the style for subsequent typing.
  On items and cells they change the whole text of the selected ones. Each colour in the menu previews its foreground and background.
- **Inline code.** Ctrl+' (and Inline code… in the palette and menu) makes the selection inline code, as mdedit does. On items
  and cells it makes the whole text of the selected ones code. With no selection inside a text it asks for the code, and writes
  it at the caret, or over the code the caret is in. The marks are the ones the code needs, and the result is read back before
  it is kept. The caret goes after the code, and what is typed next is plain text.
- **Source and formatted text.** Text stays formatted when the cursor enters a block, item or cell. Alt+E toggles its source.
  Left and Right cross hidden delimiters at the same screen column. An underline marks the active phrase. Completing markup
  creates a separate undo step so the first undo restores the literal characters. Autosave reads the current serializable pad.
  A cursor can hold a styled run with trailing spaces across autosaves. The next word extends that run,
  including its colour. Leaving the run, explicit save or switching to source accepts the current projection.
- **Typing** on the empty canvas starts a text block with its first character at the cursor. Pasting there does the same. On a grid cell it replaces the text, as in csvedit. On a list item
  and on a block it does nothing, so that a stray key does not wipe out text.
- **F2** on a block edits its caption in a field on the block's top border, with the text selected. Enter or Tab writes it,
  Esc keeps the old one, and clicking elsewhere writes it too. The canvas scrolls to show the field, and comes back after Enter, Tab or Esc.
- **Lists in a text block.** Formatted list lines behave as in mdedit, by the same code (`AsciidocStructure`). Enter adds an item
  and on an empty one ends the list; Backspace at an item's start moves it a level out or makes it a paragraph. An empty item is
  `* {empty}` in the source, and typing replaces the `{empty}`. The caret does not stop inside a marker.
- **Formats and lines.** Enter or Shift+Enter inside bold, italic, code or coloured text closes the format before the new line and
  opens it again after it, so both parts keep it. In a heading, Enter splits it as mdedit does.
- **Rows while editing.** The text the cursor is in uses mdedit's editable layout, with a row for every blank line and a place for
  the caret after a full row. So a text with blank lines can be taller while the cursor is in it.
- **Deletion and lines.** A line break counts as one character, for words too. Deleting one next to the delimiter of a table or
  listing, or in front of a list or heading that would become part of the text, does nothing. Nor does deleting a selection
  that takes in only a part of such a block.
- **Enter in an item** splits it at the cursor. In an empty nested item it takes the item one level out. Backspace at the start
  of an item joins it to the one before. An item with items under it gets the new one as the first of them.
- **A text block or list left empty** and without a caption is removed when the cursor leaves it.
- **Esc keeps the changes**, which are saved already. Ctrl+Z takes them back.
- **Undo.** A run of typing, moving or resizing is one step. Undo is saved like any change. It ends when the tab closes.
- **Removing** does not ask. Ctrl+Z brings the block back.
- **Menu and palette:** column width, new and removed rows and columns, header row, fit to content, and a new line in an item
  or cell, for terminals that report Shift+Enter as Enter.
- **Context menu.** The right button and F10 open a menu of what acts on the place under the pointer or the cursor: the
  copies, the formats, the rows, columns or items there, and Undo and Redo. It has no moves of the cursor or a block, and no
  Save, Browse files, Outline, Close or Quit. The palette has every command, and Context menu too.
- **Copy.** Ctrl+C copies the text as it is shown, without its markup, and Alt+C the source, as mdedit does. Pasted text is
  read as source, so a plain copy that looks like markup becomes markup, as in mdedit. Cut takes the source. A block copies its shown content, without its caption, as text.
- **Duplicate rows.** Ctrl+D copies the selected rows of a grid, or the row of the cell that the caret is in, below them. The
  cursor and the selection stay. The header row cannot be copied: the copy is refused with a message, as in mdedit.
- **Growing.** A block that grows overlaps its neighbours. It never moves them.

**A new scratchpad** comes from "New scratchpad…" in the browser, or from `termex --as pad notes.adoc`.

## Look

```
╭ Release plan ──────────────╮   ╭ Parts ─────┬─────┬───────╮
│Ship Friday, see notes.txt. │   │Name        │Qty  │Price  │
│Second line.                │   ├────────────┼─────┼───────┤
╰────────────────────────────╯   │Nut         │4    │3      │
                                 ╰────────────┴─────┴───────╯
```

- Every block has a rounded border, dim by default. The caption is in the top border; a long one ends in `…`.
- The border shows where the cursor is: one coloured edge when it is on that edge, two on a corner, all four when it is on the
  block or inside it. The lines of the block are then in a softer shade; the edge the cursor is on, the notches and the thick
  lines of a cell are in the full colour.
- **On a block** a notch on each edge marks the cell an arrow leads to. The side ticks reach half a cell outside, to look as
  long as the others (a cell is twice as high as wide). Where a line of a grid meets the edge, the notch keeps it (`┽┾╀╁`); a
  character of the caption or of `▾ 3 more` stays and is reversed.

  ```
   ╭──┸───────╮
  ╺┥Ship it.  ┝╸
   ╰──┰───────╯
  ```

- **On an item** its bullet is highlighted, and those of all selected items.
- **On a grid**, on a cell and inside one, all lines of the grid are coloured. Those around the current cell are thick up to
  the junctions. The rest of the outline of a selection is thick too, in green, and also without the junctions.

  ```
  ╭────┬───╮
  │Name│Qty│
  ├────┼━━━┤
  │Nut ┃4  ┃
  ╰────┴━━━╯
  ```

- The terminal's cursor blinks on the canvas, on an edge and inside text. Elsewhere the drawing alone shows the cursor.
- Text wraps at `w`. Content that does not fit the height is marked on the border (`▾ 3 more`) and scrolls while the cursor is inside.
- Resizing a grid changes how much of it shows, not its columns.
- The view follows the cursor.
- Each block is formatted on its own, so a cross reference to another block shows its id.

**Outline.** Alt+O lists the captions, from top to bottom and then left to right. Choosing one moves the view there and puts the
cursor on the block. Blocks without a caption are not listed.

## Links

Links in the text are followed as mdedit follows them (see `docs/mdedit.md`, Links).

- **Ctrl+Enter** follows the link under the caret. Ctrl+J does the same, for terminals that send Ctrl+Enter as a line feed.
  The caret is on a link when the character after it is in the link, so a caret just before the link's first shown
  character is on it. In an item or cell with one link, the key follows that link. With several, a menu lists their URLs.
  Elsewhere the key does nothing.
- **Ctrl+click** on a link follows it. The press and the release place the cursor as a plain click does.
- The message line shows `→` and the URL while the caret is on a link, unless a message is shown.
- A file link (`other.adoc#plan`) asks the host to open the file, relative to the scratchpad's folder, at the fragment.
  The host keeps this place in the history, so Alt+Left in the opened file goes back to the same cursor and view.
  A scratchpad's own Alt+Left moves the block or item left, so it does not go back from a scratchpad.
- A URL is copied, with the same message as Copy. An empty link says so.
- A fragment (`#id`, `<<id>>` or `xref:id[]`) goes to the first anchor or heading with that name in the file's order, in a
  text, an item or a cell. The cursor goes to the block, or into the item or cell with the anchor.
- **`<<Caption>>`** goes to the block whose caption is that text. The comparison ignores case and the blanks at the
  ends, so `<<Release plan>>` finds the block captioned `Release plan`. An anchor with the same name wins over a caption.
- A fragment that nothing has says `No heading #name` on the message line, and the cursor stays.
- Follow link is in the palette and in the context menu, only where it would do something.

## Search

- **Ctrl+F** opens the search bar above the canvas, with the focus in its field. It works on the canvas, on a block, an item, a
  cell and in a text. An open caption is written first. Enter goes to the first match after the cursor and gives the focus back
  to the canvas. F3 and Shift+F3 go to the next and previous match, with a message when the search wraps. Esc in the field
  closes the bar. On the canvas, Esc closes an open bar before it does anything else.
- The bar and its messages are mdedit's: the same options (Alt+C, Alt+W, Alt+R), the same history and the same no-match message.
- A match is in what is shown. Markup is not searched, so a match can cross bold or link text. A caption is searched as plain
  text, and the header of the file is not searched. A match never spans two texts, and a line break ends one.
- The texts are searched in the order of Tab: each block's caption, then its text, its items or its cells row by row. A search
  from the cursor goes on from there. From the canvas or an edge it goes on from the next block in that order.
- A move puts the cursor into the text, with the match selected and the caret at its start. A match in a caption puts the
  cursor on its block. The view follows, also into a text that is taller than its block. Moves make no undo step.
- Every match that shows is highlighted, the active one in another colour, in formatted and source rows and in captions.
- An edit, or a change from outside, searches again and drops the active match. The cursor does not move.
- The palette has Find, Find next and Find previous. The hints of the canvas and of a block end with `^F Find`.
- **Ctrl+R** replaces, with the questions of mdedit's replace: Replace next, Replace all or Cancel, then the replacement. The
  search is the one of the bar; without a query the bar says so. Replace next takes the first match at or after the cursor, else the
  first one. Replace all takes every match in captions, texts, items and cells, and is one undo step. A match whose source is
  what it shows is replaced in the source, so the markup around it stays (bold, code, colour, a link's label). The result is
  parsed once and must show the old text with the matches replaced; blanks are not compared. Any other match, such as one over the
  edge of bold, is replaced as a paste over it, and loses that markup. Markup characters in the replacement are source, as in mdedit:
  `*x*` gives a bold x. A replacement that would change the text around it, such as `]` in a link's label, is refused. A part of a generated text (a reference to an attribute) and
  text of an included file, or an include line, are left, and the message says why ("Replaced 4 of 5 matches: ..."). The cursor goes into the replaced text
  after the replacement; after Replace all it stays where it was. A pad that changed while the questions were open is not written.

## Saving

- Every change is written at once, in the background and atomically (`AtomicFile`). While a write is running, only the newest
  state waits. Closing the tab waits up to 3 seconds for the last write; after that it asks, as for unsaved changes.
- A new scratchpad is written as soon as it is made.
- The new text is read back as a scratchpad with the expected blocks before it is written. If that fails, nothing is written and
  the tab shows the error.
- A failed write leaves the tab marked `*` with the reason. It is tried again at the next change and at intervals.
- **Changes from outside.** With nothing waiting to be written, the file is reloaded, as a step that Ctrl+Z takes back. Otherwise saving pauses, and a question asks
  which version to keep. A file that is no longer a scratchpad pauses saving, and the AsciiDoc editor is offered.
  A deleted file pauses saving too, and a question offers to keep the scratchpad, which writes it again, or to close it.

## Projects

- **Scratchpad.Core:** the format (reading, and writing one block), the canvas model, cursor movement and undo. No Terminal.Gui.
  Formatted text comes from Mdedit.Core's AsciiDoc parser.
- **Scratchpad.Tui:** the canvas view, the window and `ScratchpadEditorFactory` (id `pad`), registered before the AsciiDoc
  factory. A matcher reads the start of the file for the attribute, and the whole file only when it is there.

mdedit's table view joins the lines of a cell into one, so grid cells need a layout of their own.

## Later

Copying blocks, remembering the view, blocks inside items and cells, and csvedit's
formulas in grids.
