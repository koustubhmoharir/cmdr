# Keybindings

Every key with a modifier and every function key of the applications, to see what is taken and what is free. When a key
is added, moved or removed, this file changes in the same commit. `KeybindingTableTests` in `tests/Shared.Tui.Tests`
reads the sources and fails when a column and the code differ. It checks which keys a column has, not the cell text.
It does not check the bare keys at the end.

How to read the tables:

- An empty cell means the application's own code does not use the key. Also look at the `shared` column: those keys are
  handled by `Shared.Tui` (search bar, file list, grid, palette, dialogs, text boxes) and apply where the cell says, in
  whichever application shows that part. Text boxes and lists have further keys of their own, see
  [Keys to avoid](#keys-to-avoid).
- Every editor runs inside termex; dbx and smgr are applications of their own. The termex keys marked `anywhere` are
  taken before the editor in the tab sees them, so they are taken for every editor too. A termex cell names the place
  when the key does not work everywhere: browser, temporary browser, archive tab, preview, document (the text editor),
  code (a document with a language server), references, conflict review.
- The services, processes and cleanup columns are the tabs of smgr, and a service's log there is the logvu timeline. The keys of
  the smgr column are taken before the tab sees them.
- A key that an editor lists in its hints or palette but leaves to termex is in that
  editor's column too.

## Ctrl+letter

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Ctrl+A | Mark all in group | conflict review: check all matching | | Select all | Select all | | | Select all columns (results); transaction logs: mark all shown | | | | | file list: mark all |
| Ctrl+B | | browser list and name find: pin | Bold | Bold | | | | | | | | | |
| Ctrl+C | Stop (run mode) | preview with cursor: copy | Copy text | Copy text | Copy | | | Copy; catalog: copy line; activity: stop session; transaction logs: copy cell; designer: copy cells | | Stop | | | value viewer: copy all |
| Ctrl+D | | browser find: hide folder | | Duplicate rows | Duplicate rows | | | | | | | | file list find: hide folder |
| Ctrl+E | | | | | | | | | | | | | |
| Ctrl+F | Find | browser, archive: find; document, preview: find; conflict review: filter | Find | Find | Find | Find | Find | Find; management lists, transaction logs: filter | | Find | Find | | Open file dialog: find |
| Ctrl+G | New group (edit mode) | document, preview: go to line | Go to line | | Go to | | | activity: go to tab | | | | | |
| Ctrl+H | | | read mode: back | | Replace (alias of Ctrl+R) | | | | | | | | |
| Ctrl+I | | | Italic | Italic | | | | | | | | | |
| Ctrl+J | | | Follow link; read mode: scroll down; fragment editor: apply | Follow link | | | | | | | | | |
| Ctrl+K | | | read mode: scroll up | | | Pick schema | | query editor: toggle comment | | | | | |
| Ctrl+L | Toggle log (run mode) | browser: go to path | read mode: forward | | | | | | | Logs | | | Open file dialog: go to path |
| Ctrl+M | | | | | | | | | | | | | |
| Ctrl+N | New command (edit mode) | browser: new file or folder | | | | | | New query; connections: add | | | | | |
| Ctrl+O | Browse files | anywhere: show or hide the temporary browser | Browse files | Browse files | Browse files | Browse files | Browse files | Connections | | | | Cleanup configs | |
| Ctrl+P | | | | | | | | | | | | | command palette, in every app |
| Ctrl+Q | Quit | anywhere: quit | Quit | Quit | Quit | Quit (nested: back) | Quit | Quit | anywhere: quit | | | Quit | search bar: passes to the window |
| Ctrl+R | Restart (run mode) | browser: rename; document: replace | Replace | Replace | Replace | | | query list, connections: rename or edit | | Restart | | | |
| Ctrl+S | Save | anywhere outside the temporary browser: save | Save | Save | Save | Save | | Save query; designer: export CSV | Clean up disk: save the config being edited | | | | search bar: passes to the window |
| Ctrl+T | | temporary browser, references: move to tab | Table menu | | | | | connections: test | | | | | |
| Ctrl+U | | | | | | | | | | | | | |
| Ctrl+V | | preview: ignored | Paste | Paste | Paste | | | table designer: paste | | | | | |
| Ctrl+W | | | Delete word before | Delete word before | | | | | | | | | text boxes: delete word before |
| Ctrl+X | | browser name find: remove from recent; preview: ignored | Cut | Cut | Cut | | | table designer: cut cells | | | | | |
| Ctrl+Y | | document, archive: redo; preview: ignored | Redo | Redo | Redo | Redo | | activity: copy menu; designer: redo | | | | | |
| Ctrl+Z | | document, archive: undo; preview: ignored | Undo | Undo | Undo | Undo | | table designer: undo | | | | | dialogs: passes to the application |

## Ctrl+Shift+letter

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Ctrl+Shift+A | | conflict review: clear checks | | | | | | | | | | | |
| Ctrl+Shift+B | | browser: pin this folder | | | | | | | | | | | |
| Ctrl+Shift+C | | | | | | | | | | | | | |
| Ctrl+Shift+D | | | | | | | | | | | | | |
| Ctrl+Shift+E | | | | | | | | | | | | | |
| Ctrl+Shift+F | | | | | | | | | | | | | |
| Ctrl+Shift+G | | | | | | | | | | | | | |
| Ctrl+Shift+H | | | | | | | | | | | | | |
| Ctrl+Shift+I | | | | | | | | | | | | | |
| Ctrl+Shift+J | | | | | | | | | | | | | |
| Ctrl+Shift+K | | | | | | | | | | | | | |
| Ctrl+Shift+L | | anywhere: language servers | | | | | | | | | | | |
| Ctrl+Shift+M | | | | | | | | | | | | | |
| Ctrl+Shift+N | | browser: new folder | | | | | | | | | | | |
| Ctrl+Shift+O | | | | | | | | | | | | | |
| Ctrl+Shift+P | | | | | | | | | | | | | |
| Ctrl+Shift+Q | | | | | | | | | | | | | |
| Ctrl+Shift+R | | | | | | | | | | | | | |
| Ctrl+Shift+S | | | | | | | | | | | | | |
| Ctrl+Shift+T | | | | | | | | | | | | | |
| Ctrl+Shift+U | | | | | | | | | | | | | |
| Ctrl+Shift+V | | | | | | | | table designer: paste sample | | | | | |
| Ctrl+Shift+W | | | | | | | | | | | | | |
| Ctrl+Shift+X | | | | | | | | | | | | | |
| Ctrl+Shift+Y | | | | | | | | | | | | | |
| Ctrl+Shift+Z | | document: redo (the text area's own) | | | | | | | | | | | |

## Alt+letter

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Alt+A | | | | | | | | | | | | | |
| Alt+B | | | AsciiDoc: text color | Text color | | | | | | | | | |
| Alt+C | | browser: copy; archive: copy out; find in files: match case | Copy source | Copy source | Copy as CSV | | | catalog: column search | | | | | search bar: match case |
| Alt+D | | browser: go to path | | | | | | Connection menu | | | | | Open file dialog: go to path |
| Alt+E | Run or edit mode | browser: file types | Edit source or view | Show source of the text | | Text or tree mode | | | | | | | search bar: passes to the window |
| Alt+F | | browser: find in files | | | Formula area | | | Freeze columns (results) | | | | | |
| Alt+G | | | | | | | | | | | | | |
| Alt+H | | | | | | | | | | | | | |
| Alt+I | | find in files: ignored files; extract and path dialogs: create directories | | | | | | | | | | | |
| Alt+J | | | | | | | | | | | | | |
| Alt+K | | | | | | | | | | | | | |
| Alt+L | | document: line numbers | Line numbers | | Layout | | | | | | | | |
| Alt+M | | browser: move | | | | | | | | | | | |
| Alt+N | | | | | Count matching rows | | | | | | | | |
| Alt+O | | code: outline | Outline | Outline | | | | | | | | | |
| Alt+P | | | | | | | | activity: pause refresh | | | | | |
| Alt+Q | | | | | | | | | | | | | |
| Alt+R | | find in files: regex | Read mode | | Replace dialog: regex | | | Refresh schema, catalog, lists, transaction logs | | | | | search bar: regex |
| Alt+S | | browser, archive: sort menu | | | | | | Save as | | | Sort menu | | Open file dialog: sort menu |
| Alt+T | | anywhere: workspace menu | | | | | | Open saved query | tab menu | | | | |
| Alt+U | | | | | | | | | | | | | |
| Alt+V | | | | | | | | | | | View menu | | |
| Alt+W | | document, preview: word wrap; find in files: whole word | Word wrap | | Replace dialog: whole word | | | | | | | | search bar: whole word |
| Alt+X | | browser, archive: extract | | | | | | | | | | | |
| Alt+Y | | | | | | | | | | | | | |
| Alt+Z | | code: toggle fold | Toggle fold | | Freeze columns | | | | | | | | |

## Alt+Shift+letter

Only the letters that are taken.

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Alt+Shift+F | | preview: formatted | | | Freeze formula separator | | | | | | | | |

## Alt+digit and Ctrl+digit

Of Ctrl+digit only the one that is taken is listed.

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Alt+0 | Toggle all folds | browser find, references, conflict review, code: toggle all folds | Toggle all folds | | | Toggle all folds | detail: toggle all folds | | | | Collapse or expand all | Expand or collapse all | Open file dialog find: toggle all folds |
| Alt+1 | | | Show headings to level 1 | | | | | Query tab 1 | | | | | |
| Alt+2 | | | Show headings to level 2 | | | | | Query tab 2 | | | | | |
| Alt+3 | | | Show headings to level 3 | | | | | Query tab 3 | | | | | |
| Alt+4 | | | Show headings to level 4 | | | | | Query tab 4 | | | | | |
| Alt+5 | | | Show headings to level 5 | | | | | Query tab 5 | | | | | |
| Alt+6 | | | Show headings to level 6 | | | | | Query tab 6 | | | | | |
| Alt+7 | | | | | | | | Query tab 7 | | | | | |
| Alt+8 | | | | | | | | Query tab 8 | | | | | |
| Alt+9 | | | | | | | | Query tab 9 | | | | | |
| Ctrl+5 | | | | | | | | Next query tab (Ctrl+] on a legacy terminal) | | | | | |

## Function keys

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| F1 | | | | | | Help | | | | | | | |
| F2 | Edit | browser: rename | Edit table cell | Edit caption | Edit cell; formula: point mode | Edit; multi-line editor: apply | | query list, connections: rename or edit; designer: edit cell | | | | | grid cell field: multi-line |
| F3 | Find next | document, preview: find next | Find next | Find next | Find next | Find next | Find next older | Find next | | | | | search bar: next match |
| F4 | Edit config | | | | formula: cycle reference | Embedded: back; field: multi-line | Edit config | Edit config | | | | Edit config | |
| F5 | Run environment scripts again (run mode) | browser: refresh; archive: read again; preview: reload | | | | Text mode: parse | journal: load older | Run; designer: create table | | Refresh | Read again | Check again | dialogs: passes to the application; Open file dialog: refresh |
| F6 | | browser: split or close side; temporary browser, references: switch to and from the document | | | | | | Switch pane; designer: preview SQL | | | | | dialogs: passes to the application |
| F7 | | | | | | | | | | | | | |
| F8 | | | | | | Next problem | | table designer: next problem | | | | | |
| F9 | | | | | Recalculate formulas | | | | | | | | |
| F10 | | browser, archive: item menu; preview: its menu; document: context menu | Context menu | Context menu | | | | Context menu; catalog: table statements; designer: column menu | | Context menu | Item menu | | context menu in text boxes and file lists |
| F11 | | | | | | | | | | | | | |
| F12 | | code: go to definition | | | | | | Show definition | | | | | |

## Shift+function keys

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shift+F1 | | | | | | | | | | | | | |
| Shift+F2 | | | | | Multi-line editor | | | | | | | | grid cell field: multi-line |
| Shift+F3 | Find previous | document, preview: find previous | Find previous | Find previous | Find previous | Find previous | Find next newer | Find previous | | | | | search bar: previous match |
| Shift+F4 | | | | | | | | | | | | | |
| Shift+F5 | | | | | | | | Cancel query; transaction logs: stop after this database | | | | | |
| Shift+F6 | | browser: new browser tab | | | | | | | | | | | dialogs: passes to the application |
| Shift+F7 | | | | | | | | | | | | | |
| Shift+F8 | | | | | | Previous problem | | table designer: previous problem | | | | | |
| Shift+F9 | | | | | | | | | | | | | |
| Shift+F10 | | browser, archive: folder menu | | | | | | | | | | | |
| Shift+F11 | | | | | | | | | | | | | |
| Shift+F12 | | code: find references | | | | | | | | | | | |

## Ctrl+function keys

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Ctrl+F1 | | | | | | | | | | | | | |
| Ctrl+F2 | | | | | Rename column | | | | | | | | |
| Ctrl+F3 | | | | | | | | | | | | | |
| Ctrl+F4 | | anywhere: close tab | | Close | | | | Close query tab | log tab: close | | | | |
| Ctrl+F5 | | | | | | | | | | | | | |
| Ctrl+F6 | | | | | | | | | | | | | |
| Ctrl+F7 | | | | | | | | | | | | | |
| Ctrl+F8 | | | | | | | | | | | | | |
| Ctrl+F9 | | | | | | | | | | | | | |
| Ctrl+F10 | | | | | | | | | | | | | |
| Ctrl+F11 | | | | | | | | | | | | | |
| Ctrl+F12 | | | | | | | | | | | | | |
| Ctrl+Shift+F4 | | | | | | | | Close connection | | | | | |

## Alt+function keys

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Alt+F1 | | | | | | | | | | | | | |
| Alt+F2 | | | | | | | | | | | | | |
| Alt+F3 | | | | | Set column type | | | | | | | | |
| Alt+F4 | | | | | | | | | | | | | |
| Alt+F5 | | | | | Show value | | | | | | | | |
| Alt+F6 | | | | | Fill down | | | | | | | | |
| Alt+F7 | | | | | | | | | | | | | |
| Alt+F8 | | | | | | | | | | | | | |
| Alt+F9 | | | | | | | | | | | | | |
| Alt+F10 | | | | | | | | | | | | | |
| Alt+F11 | | | | | | | | | | | | | |
| Alt+F12 | | | | | Edit skipped lines | | | | | | | | |

## Ctrl with arrows and other named keys

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Ctrl+Up | | document, preview: scroll a row | Scroll a row | Jump up | Scroll a row | | | | | | | | file list: previous match of the typed prefix |
| Ctrl+Down | | document, preview: scroll a row | Scroll a row | Jump down | Scroll a row | | | | | | | | file list: next match of the typed prefix |
| Ctrl+Left | | preview without cursor: close | Word left | Jump left | | | | catalog: scroll left | | | | | |
| Ctrl+Right | | preview without cursor: ignored | Word right | Jump right | | | | catalog: scroll right | | | | | |
| Ctrl+Home | | preview without cursor: top | Document start | Pad or text start | | | | | | | | | grid: first row |
| Ctrl+End | | preview without cursor: end | Document end | Pad or text end | | | | | | | | | grid: last row |
| Ctrl+PgUp | | anywhere: previous tab | | | | | | Previous query tab | previous tab | | | | |
| Ctrl+PgDn | | anywhere: next tab | | | | | | Next query tab | next tab | | | | |
| Ctrl+Del | | | Delete word after | Delete word after; grid: remove column | Delete columns | | | | | | | | |
| Ctrl+Backspace | | | Delete word before; read mode: back | Delete word before | | | | | | | | | |
| Ctrl+Enter | | browser: open with (and run command); conflict review: apply | Follow link; read mode: scroll down; fragment editor: apply | Follow link | Show value; formula column: fill down; value editor: apply | Multi-line edit | | designer: open SQL in a query | | | | | |
| Ctrl+Space | | code: completion | | | Select column; formula: completion | Suggestions | | editor: complete; results: select column; designer: type list | | | | | |

## Ctrl+Shift with arrows and other named keys

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Ctrl+Shift+Up | | | | Jump up, selecting | | | | | | | | | |
| Ctrl+Shift+Down | | | | Jump down, selecting | | | | | | | | | |
| Ctrl+Shift+Left | | | Select word left | Jump left, selecting | | | | | | | | | |
| Ctrl+Shift+Right | | | Select word right | Jump right, selecting | | | | | | | | | |
| Ctrl+Shift+Home | | | | Select to the start | | | | | | | | | grid, file list: extend to the first row |
| Ctrl+Shift+End | | | | Select to the end | | | | | | | | | grid, file list: extend to the last row |
| Ctrl+Shift+PgUp | | | | | | | | Previous connection | | | | | |
| Ctrl+Shift+PgDn | | | | | | | | Next connection | | | | | |

## Alt with arrows and other named keys

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Alt+Up | Move item up (edit mode) | | Move table row up | Move item, cell or block up | Move rows up | Move node or row up | | designer: move row up | | | | | file list: parent folder (nothing in a find) |
| Alt+Down | Move item down (edit mode) | | Move table row down | Move item, cell or block down | Move rows down | Move node or row down | | designer: move row down | | | | | |
| Alt+Left | | browser find: previous folder; code: back | Back; table: move column left | Move left or out a level | | XML: move attribute left | | Previous result | | | | | file list: back |
| Alt+Right | | browser find: next folder; code: forward | Forward; table: move column right | Move right or in a level | | XML: move attribute right | | Next result | | | | | file list: forward |
| Alt+Home | | | | | | | | | | | | | |
| Alt+End | | | | | | | | | | | | | |
| Alt+PgUp | | | | | | | | Previous connection | | | | | |
| Alt+PgDn | | | | | | | | Next connection | | | | | |
| Alt+Del | | | | Grid: remove row | Delete rows | | | designer: remove rows | | | | | |
| Alt+Backspace | | | | | | | | | | | | | |
| Alt+Enter | | | | | | | | | | | | | |
| Alt+Space | | | | | | | | | | | | | |
| Alt+Shift+Up | | | | | | Move node up, into or out of a container | | | | | | | |
| Alt+Shift+Down | | | | | | Move node down, into or out of a container | | | | | | | |
| Alt+Shift+Left | | | | | Move formula separator left | | | | | | | | |
| Alt+Shift+Right | | | | | Move formula separator right | | | | | | | | |

## Shift with arrows and other named keys (selection and more)

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shift+Tab | Previous pane | browser, find fields: previous part or other side | Previous link or cell; outdent | Previous block, level or cell | Previous cell | Previous editable | | Previous pane or cell | | find field: leave | find field: leave | | dialogs, grid field: previous; text boxes: unindent |
| Shift+Enter | | | Line break | Line break; edge: fit block | | | | | | | | | |
| Shift+Up | Extend marks or selection | conflict review: extend; preview: scroll | Select up | Select or resize up | | | Extend selection | | | | | | grid, file list: extend |
| Shift+Down | Extend marks or selection | conflict review: extend; preview: scroll | Select down | Select or resize down | | | Extend selection | | | | | | grid, file list: extend |
| Shift+Left | | preview, references: scroll sideways | Select left | Select or resize left | | | | | | | | | grid: extend |
| Shift+Right | | preview, references: scroll sideways | Select right | Select or resize right | | | | catalog: expand all | | | | | grid: extend |
| Shift+PgUp | Output: extend selection | preview: scroll | Select page up | Select page up | | | Extend selection | | | | | | grid, file list: extend |
| Shift+PgDn | Output: extend selection | preview: scroll | Select page down | Select page down | | | Extend selection | | | | | | grid, file list: extend |
| Shift+Home | | preview: scroll | Select to line start | Select to line start | | | | | | | | | grid, file list: extend |
| Shift+End | | preview: scroll | Select to line end | Select to line end | | | | | | | | | grid, file list: extend |
| Shift+Del | | browser: delete permanently; preview: ignored | | | | | | | | | force to end | | |
| Shift+Backspace | | | | | | | | | | | | | find field: delete |
| Shift+Space | | | | | | | | | | | | | |

## Ctrl and Alt with punctuation

| Key | cmdr | termex | mdedit | scratchpad | csvedit | cfgedit | logvu | dbx | smgr | services | processes | cleanup | shared |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Ctrl+; | | | | New column | Insert column right | | | New entry: connection, table, result draft, list item | | | | | InsertKeys: new column or list entry |
| Ctrl+Shift+; | | | | New column left | Insert column left | | | | | | | | InsertKeys: new column left |
| Alt+; | | | | New row, item or block | Insert row below | | | designer: insert row | | | | | InsertKeys: new row |
| Alt+Shift+; | | | | New row or item above | Insert row above | | | designer: insert row above | | | | | InsertKeys: new row above |
| Ctrl+' | | | Inline code | Inline code | | | | | | | | | |
| Ctrl+/ | | document: undo (the text area's own) | | | | | | | | | | | |
| Ctrl+[ | | | | | | | | Previous query tab | | | | | |
| Ctrl+] | | | | | | | | Next query tab | | | | | |
| Ctrl+Shift+[ | | | | | | | | Previous connection | | | | | |
| Ctrl+Shift+] | | | | | | | | Next connection | | | | | |
| Ctrl+, | | | | | | | | | | | | | |
| Ctrl+. | | | | | | | | | | | | | |
| Ctrl+- | | | | | | | | | | | | | |
| Ctrl+= | | | | | | | | | | | | | |
| Alt+' | | | | | | | | | | | | | |
| Alt+/ | | | | | | | | | | | | | |
| Alt+[ | | | | | | | | | | | | | |
| Alt+] | | | | | | | | | | | | | |
| Alt+, | | | | | | | | | | | | | |
| Alt+. | | | | | | | | | | | | | |
| Alt+- | | | | | | | | | | | | | |
| Alt+= | | | | | | | | | | | | | |

## Bare keys

Letters, digits, punctuation and Space without Ctrl or Alt (a capital is the letter with Shift). They are commands only
where no text is typed. Arrows, Home, End, PgUp, PgDn, Enter, Esc, Tab and Del do what they usually do and are left out, except
where Del has a meaning of its own.

| App and place | Keys |
|---|---|
| cmdr, list | `h` `l` collapse, expand; `j` `k` down, up; `g` `G` first, last; `z` fold; `c` copy; Space mark; `/` find; `n` `N` next, previous match; `+` `=` maximize output |
| cmdr, info and output panes | `j` `k` down, up; `g` `G` first, last; `c` copy; `/` `n` `N` `+` `=` as in the list |
| termex, file list | typed characters jump to a name, and Backspace removes the last one typed (in a name find both go to the find field); Space, Insert mark |
| termex, preview | Space shows or hides the cursor |
| termex, references | letters filter the list |
| termex, conflict review | `o` overwrite; `m` merge; `r` rename new; `R` rename existing; `s` skip; `u` undecided only; Space check |
| termex, conflict rule and create-directories checkbox | Space choose |
| mdedit, view and edit mode | typed text; no commands |
| mdedit, read mode | `h` `j` `k` `l` move; `H` `J` `K` `L` select; `w` `b` next, previous word; `W` `B` select word; `g` `G` start, end; Space page down; `/` find; `n` `N` next, previous; `:` go to line; `c` copy text; `C` copy source; `z` fold; `0` all folds; `1`-`6` headings to level; `o` outline; `e` edit; `<` `>` scroll table |
| scratchpad | typed characters write text; no commands |
| csvedit, grid | a typed character starts editing the cell |
| cfgedit, tree | `h` `j` `k` `l` move; `g` `G` first, last; `0` `$` first, last part; Space, `z` fold; `*` expand below; `-` collapse parent; `a` `i` add after, before; `A` `I` add child at end, at start; `+` add attribute; `d` duplicate; `t` change type; `T` table; `J` `K` move node down, up; `u` undo; `/` find; `n` `N` next, previous; `c` copy value; `Y` copy path; `!` problems; `?` help |
| cfgedit, table | `0` `$` first, last column; `g` `G` first, last row; `a` `i` add row after, before; `d` duplicate row; `c` copy value; `Y` copy path; `?` help |
| cfgedit, help | `q` `?` close |
| logvu, timeline | `j` `k` down, up; `G` end; `l` open; Space pause; `c` copy; `f` filter; `F` clear filter; `=` `+` raise level; `-` `_` lower level; `/` find; `n` `N` older, newer match |
| logvu, detail | `j` `k` down, up; `g` `G` first, last; `h` back; Space, `z` fold; `r` raw text; `f` filter on value; `c` copy; `/` `n` `N` find |
| dbx, catalog | a typed character starts the filter |
| dbx, table designer | a typed character edits the cell; Space toggles Nullable and Key |
| dbx, activity | a typed character goes to the filter |
| dbx, transaction logs | a typed character goes to the filter; Space mark; Del truncate (not in the filter) |
| services | `j` `k` down, up; `g` `G` first, last; `1` `2` `3` view mode; `0` `s` scope (not on Windows); `o` sort; `i` details; `c` copy name; `/` find; other letters type into an open find |
| processes, list | typed characters open Find and go to it; Space mark |
| cleanup | Space tick; on the notice of an elevated smgr, continue |

## Keys to avoid

What a terminal cannot tell apart, or takes for itself:

| Key | Why |
|---|---|
| Ctrl+H | Unix terminals send it as Backspace (it arrives as Backspace or Ctrl+Backspace) |
| Ctrl+I | without the kitty keyboard protocol it is Tab |
| Ctrl+J | a line feed, which cannot be told from Ctrl+Enter |
| Ctrl+M | arrives as Enter |
| Ctrl+Enter | some terminals send it as Enter or as a line feed |
| Ctrl+[ | a legacy terminal sends it as Esc |
| Ctrl+] and Ctrl+Shift+] | a legacy terminal sends both as the same key (Ctrl+5) |
| Ctrl+Shift+[ and Ctrl+Shift+] | need the kitty keyboard protocol or Windows; Kitty's default bindings take them |
| Ctrl+Shift+PgUp and PgDn | Kitty's default bindings take them |
| Ctrl+; and Ctrl+Shift+; (and the other InsertKeys) | need the kitty keyboard protocol; keep a palette command |
| Ctrl+Shift+N | a terminal that cannot send it sends Ctrl+N |
| Ctrl+Shift+V | the terminal may keep it for its own paste |
| Shift+Space | sent as Space |

Keys that Terminal.Gui's own controls bind. An application key with the same chord takes it from the control, or never
arrives while the control has the focus:

| Control | Keys it binds |
|---|---|
| Text field | Ctrl+B, Ctrl+F left, right; Ctrl+E, Ctrl+End end; Ctrl+Home start; Ctrl+Shift+A, Ctrl+Shift+Home select to start; Ctrl+Shift+E, Ctrl+Shift+End select to end; Shift+Up, Shift+Down select; Ctrl+arrows by word, with Shift selecting; Ctrl+K, Ctrl+Shift+K cut to end, to start; Ctrl+W, Ctrl+Backspace delete word before; Ctrl+Del delete word after; Ctrl+Shift+Del delete all; Insert |
| List view | Ctrl+N down (with Shift extending; the applications unbind Ctrl+P, the palette); Ctrl+V page down; Ctrl+A select all; Ctrl+U select none; Shift+Space; Shift+Home, Shift+End |
| Text view | Ctrl+N down (the applications unbind Ctrl+P, the palette); Ctrl+F, Ctrl+B right, left; Ctrl+E end; Ctrl+Space selection mode; Ctrl+K cut to end; Ctrl+Shift+Backspace cut to start; Ctrl+Shift+Del delete all; Ctrl+W cut; Ctrl+Left, Ctrl+Right by word, with Shift selecting; Ctrl+Del, Ctrl+Backspace delete word; Ctrl+L open; Insert; Tab, Shift+Tab |
| Any of them | Ctrl+C copy, Ctrl+X cut, Ctrl+V paste, Ctrl+Z and Ctrl+/ undo, Ctrl+Y and Ctrl+Shift+Z redo, Ctrl+A select all, Ctrl+D delete |

The multi-line text boxes of the applications (`Shared.Tui.TextArea`) come from the `Terminal.Gui.Editor` package and
bind keys of their own; their search keys are unbound.
