# mdedit implementation tracker

This file tracks the work for [mdedit-design.md](mdedit-design.md). Work goes in milestone order, and each milestone ends
with at least one commit prefixed `mdedit:`, or `core:` for shared code.

**When an item is done, tick it and name the commit.**

Items marked *(Windows)* can only be verified by the user on Windows. Every item follows the design's "Engineering rules".
The first version is M0–M3.

## M0. Shared file layer

- [x] `SourceText` moved to Shared.Core; `TextFile` (format-neutral disk layer) and `TextFileException`; cfgedit's
      `DocumentFile` delegates, with its behaviour and messages unchanged. (ef6f97b)

## M1. Scaffolding

- [x] `src/Mdedit.Core`, `src/Mdedit` (`mdedit` executable), `tests/Mdedit.Core.Tests`, `tests/Mdedit.Tests`, all in
      `Cmdr.slnx`, with the Terminal.Gui fork reference set up like cfgedit's. (0fa6de1)
- [x] The Markdig pipeline (`MdPipeline`) with the extensions of the design. (0fa6de1)
- [x] `mdedit --version`, plus usage for bad arguments, with Program tests. (0fa6de1)
- [x] `publish.ps1` publishes and installs `mdedit`. (0fa6de1)

## M2a. Render core (Mdedit.Core)

- [x] Blocks and runs with source offsets, per the Renderer table (escapes, entities, soft and hard breaks, code spans,
      autolinks, inline HTML; prefixes are built by the layout). (62a8036)
- [x] Per-block layout with wrapping by `DisplayWidth`, never splitting a grapheme; the layout cache by (block text, width). (75a88aa)
- [x] Document layout (visible blocks, line index) and the source map (cell → offset, offset → cell or the next mapped one). (75a88aa)
- [x] Table column sizing (natural, minimum capped at 24, shrink widest first, horizontal overflow) and cell wrapping. (530724d)
- [x] Code blocks: `ICodeColorizer`, the info-string alias table, wrapping with `↪` markers. (4d1b230)
- [x] Fold units (sections, code blocks) and folded layout (summary lines). (4d1b230)
- [x] Copy: plain text and Markdown of a source range. (374f68b)
- [x] Search in the rendered text. (374f68b)
- [x] Heading outline. (374f68b)

## M2b. Viewer

- [x] Program and host: picker, Ctrl+O with the file dialog, recent list (`mdedit/recent.json`), load errors. (95f222e)
- [x] Main window: rendered view, title, message line, hints line. (95f222e)
- [x] Cursor, scrolling, reflow on resize keeping the cursor's screen row. (95f222e)
- [x] Selection (Shift+movement, drag, double-click). (1e35cbd)
- [x] Search (SearchBar) in the rendered text. (1e35cbd)
- [x] Copy as plain text and as Markdown (`y`, `Y`, Ctrl+C, right-click menu). (1e35cbd)
- [x] Mouse: wheel, click. (95f222e)
- [x] Mouse: drag, double-click, right-click menu. (1e35cbd)
- [x] `docs/mdedit.md` started; README links it. (1e35cbd)

## M2c. Rich view

- [x] Horizontal scrolling of tables (`<`/`>`, Shift+wheel, edge markers), the cursor's cell kept visible. (b015473)
- [x] TextMate colorizer adapter; plain code without the native library. (b015473)
- [x] Folding: Space, `*`, `-`, `1`–`6`, `0`, glyphs and summaries, mouse. (b015473)

## M3. Editor

- [x] Shared source buffer (`TextDocument`) and one undo history across modes. (7d5da4e)
- [x] Edit mode: `TextArea` with Markdown highlighting, word wrap (Alt+Z), Tab inserts, the file's line ending. (7d5da4e)
- [x] Ctrl+T both ways keeping the cursor; Esc in edit mode. (7d5da4e)
- [x] Search in the source. (7989645)
- [x] Editor folds sharing the view's fold state. (7989645)
- [x] Save, unsaved-changes flow (quit, Ctrl+O), new-file flow (a path that does not exist), external-change check
      (reload, Keep mine, deleted). (3e1d609)
- [x] Large files (over 2 MB) open in edit mode. (7d5da4e)
- [ ] Windows acceptance pass. *(Windows)*

## Feedback on the first version

- [x] The recent-files picker says "files" (and its load-error box "Open file"). (bb5263a)
- [x] A folded code block is a caret stop, so the keyboard can unfold it. (bb5263a)
- [x] A two-column fold gutter in the view, so fold glyphs never line up with text. (ea9f36b)
- [x] Folding in edit mode: the editor's fold gutter, the `… n lines` summary, Alt+F. (591fd7f)

## M4. Navigation

- [x] Core: links per block, link classification, heading anchors. (66438b4)
- [x] Links in the view: `→ url` on the message line, Tab / Shift+Tab, Enter and Ctrl+click follow (anchor, file with the
      back stack and Alt+Left, external copy). (911742f)
- [x] Outline dialog (Alt+O in both modes, `o` in view mode). (4e4de52)
- [ ] Windows acceptance pass. *(Windows)*

## M5. Table editing

- [x] Core: `TableSource` (the table as written, aligned or not) and `TableEdit` (cell text, rows, columns, alignment, with
      verification). (3a08348)
- [x] View: the inline cell field (F2, Enter), Alt+arrows, the table menu (Alt+T, right-click). (c96a8b5)
- [ ] Windows acceptance pass. *(Windows)*

## M6. Rendered-view editing

- [x] M6a: the key remap; typing, Backspace, Delete and selection replacement inside a block, with verification and
      pending insertions; undo grouping. (ed7d11e, 175e2b6)
- [x] M6b: Enter, Backspace at a block's start, Delete at its end. (14f2b36, a3112e0)
- [x] M6c: typing in table cells, paste as Markdown, deleting a selection across blocks. (3a7a0db, d76ea77, 212f056)
- [ ] Windows acceptance pass. *(Windows)*

## Feedback: large files, screen and navigation

- [x] Copy from the source view reaches the system clipboard (OSC 52 from the shared `TextArea`). (c152c23)
- [x] Large documents: the hidden source editor does not wrap (Terminal.Gui.Editor's wrap is quadratic in a line's
      length), and bulk fold changes reach the editor once (Ctrl+T on 1 MB took minutes). (a442a88, 944f9fe)
- [x] No pane border; a title bar with the file name, the position and the line count. (1eb8edd)
- [x] Ctrl+Up / Ctrl+Down scroll one row keeping the cursor, in both modes. (0332bdb)
- [x] Line numbers in both modes, Alt+L, on by default, kept for the run. (3ecd2a1)
- [x] Ctrl+G go to line, in both modes. (3f82438)
- [ ] Windows acceptance pass. *(Windows)*

## Read mode

- [x] A file opens read-only (`[view]` tag): Ctrl+R from either mode, `e` to the editable view, Ctrl+E to edit mode. The
      bare keys of `ReadKeys` run their commands, and every edit is refused with `Read-only: e to edit`. The hints row and
      the palette come from the same table. A plain click follows a link.
- [x] The run's choice (`DisplayOptions.ReadMode`) carries the mode over to the next file, through Ctrl+O, links and
      Alt+Left / Alt+Right. Forward history: Alt+Right, cleared by a new link and by Ctrl+O.
- [x] Startup: read mode by default; `-e` / `--edit` opens the editable view and `-s` / `--source` edit mode, with or
      without a file; two flags or an unknown option is a usage error.
- [x] Shift with h/j/k/l/w/b selects; Ctrl+J / Ctrl+K scroll without moving the caret; Back and Forward move to Ctrl+H
      (with Backspace as its alias, since Unix terminals send Ctrl+H as Backspace) and Ctrl+L.
- [ ] Windows acceptance pass. *(Windows)*

## AsciiDoc

- [x] `IDocumentSyntax`, the seam for a second markup language; a language whose view cannot be edited has read mode and edit mode.
- [x] Own parser with Asciidoctor as the reference; includes as links (AsciiDoc files) or in place (other files).
- [x] Source highlighting for AsciiDoc and an own grammar for Markdown, with one quiet colour for code.
- [x] Opens in termex (`.adoc`, `.asciidoc`, `.asc`, `--as adoc`); "AsciiDoc files" in the browser's file types.
- [x] Ctrl+' writes inline code with the markup it needs, in Markdown and AsciiDoc.
- [ ] Typing in the rendered view.
- [ ] The fold gutter of edit mode shows its arrows on the wrong rows when lines above the screen are wrapped, in Markdown too. The
      gutter is that of the Terminal.Gui.Editor package.
- [ ] Windows acceptance pass, with includes: a device name or a pipe as the target must not be read. *(Windows)*
