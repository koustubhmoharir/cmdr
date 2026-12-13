# cfgedit

A terminal editor for configuration files that shows the file as a tree and edits one key, value, element or
attribute at a time. You type the value as it should be; cfgedit writes it with the right quoting and escaping. Everything
you did not edit stays byte-for-byte as it was: comments, blank lines, indentation, quote styles, number spelling,
encoding, byte order mark and line endings.

Reads and writes XML, JSON, JSON with comments (JSONC), JSON5, `.env` files (dotenv), TOML and YAML files. Runs on Linux and Windows. Built from this
repository alongside cmdr; see the main [README](../README.md#install) for the .NET 10 SDK and the Terminal.Gui submodule.

```sh
dotnet run --project src/Cfgedit -- path/to/appsettings.json
dotnet publish src/Cfgedit -c Release -r win-x64      # or linux-x64 → cfgedit(.exe)
```

`./publish.ps1` publishes cmdr, logvu and cfgedit for the current platform and puts them on the PATH (see the README).

## Usage

```sh
cfgedit <file> [--format xml|json|jsonc|json5|env|toml|yaml] [--schema <path|url> | --no-schema]
cfgedit --check <file> [--format …] [--schema <path|url> | --no-schema]
cfgedit
cfgedit --version
```

The format comes from the extension: `.json` and `.jsonc` are JSONC (comments and trailing commas are accepted when the
file has them, and never added), `.json5` is JSON5, and `.xml .config .csproj .props .targets .xaml .resx .nuspec .xsd
.xslt .svg` are XML. A file named `.env`, `.env.<anything>` (`.env.local`) or `<anything>.env` is a `.env` file. A known
extension wins, so `.env.json` is JSONC. A `.toml` file is TOML 1.0 (`.env.toml` is TOML too, as the extension wins). A `.yaml`
or `.yml` file is YAML (see [YAML files](#yaml-files)). Any other file is recognised by its first character (`<` is XML, `{`
or `[` is JSON5). `--format` overrides this; `--format json` is strict JSON and refuses comments.

A path that does not exist asks whether to create it; a new XML file asks for the name of its root element, and a file
whose format is not known from its name asks for the format (`.env`, `.toml` and `.yaml` are among the choices). The file is written
on the first save.

`cfgedit --check <file>` parses the file and, when it has a schema (see [Schemas](#schemas)), validates it: it prints
nothing and exits 0 when all is well, and prints `path:line:col: message` for a parse error, or
`path:line:col: error: message` / `…: warning: message` for each schema problem. It exits 1 for a parse error, a schema
error or a schema that cannot be loaded; warnings alone exit 0. `--check` never downloads anything: a remote schema that
is not in the cache is reported as not checked.

Every file opened is remembered in `%LOCALAPPDATA%\cfgedit\recent.json` on Windows and `~/.local/share/cfgedit/recent.json`
on Linux (`$XDG_DATA_HOME/cfgedit/recent.json` when set). `cfgedit` without arguments shows that list: Enter opens the
selected file, a number selects by position, Del removes an entry, Ctrl+O opens a file through a file dialog
that starts in the selected file's folder, or the current directory when the list is empty (its last row lists ← Up, Alt+←/→ back/forward, Ctrl+N new folder, Ctrl+R rename and Del delete), Esc or Ctrl+Q quits.

## Screen

```
web.config ▾ [xml]
  <?xml version="1.0" encoding="utf-8"?>
▾ <configuration>
    <!-- application settings -->
  ▾ <appSettings>
      <add key="Environment" value="Production"/>
      <add key="ConnectionTimeout" value="30"/>
    </appSettings>
  ▾ <system.web>
      <compilation debug="false" targetFramework="4.8"
                   batch="true"/>
/configuration/appSettings/add[1]/@value  attribute  Production
a/i Add  d Dup  t Type  T Table  / Find  c Copy  ^E Text  Tab Next …^F1 Commands  ^Q Quit
```

Each row has one or more parts: a JSON key and its value, an XML element name and each attribute's name and value, a
text value, a comment. The cursor is on one part at a time, drawn in reverse video. The line under the tree shows the
part's path (`$.Servers[1].port` for JSON, an XPath-like path for XML), its kind and, when the schema describes it, its
description on one line (`$.port  number — The port the server listens on.`). The value is not on this line: it is in
the tree, and `c` copies it. The description is the value's own when the value is one of the schema's allowed values
that has a description (the `enumDescriptions` or the XSD documentation of that value), and otherwise the description
of the key or element. In a table, the line shows the focused cell's value as well. The line is cut at the width with
an ellipsis. Messages such as "Saved" or an error appear there too, and a problem with the row replaces the
description. The last line lists the main keys; `^F1 Commands` and `^Q Quit` stay at its right edge (only `^Q Quit` while a field is open).

Values are shown as they are, without quotes or escapes: a line break shows as `⏎`, a tab as `→`, other control
characters as `·`. An empty JSON string shows as a dim `""`. XML attributes that do not fit on the line wrap under the
first attribute. The title bar on the first row shows the file name, then `[format]`, the mode and the schema. A name ending in `*` means there are unsaved changes. Hosted in termex there is no title bar: the tab shows the name, and the format, the mode and the schema are at the right of the detail line.

## Keys

| Key | |
|---|---|
| Up/Down, k/j | Previous / next row |
| Left/Right, h/l | Previous / next part on the row; Left on the first part goes to the parent |
| Home/End, 0/$, PgUp/PgDn, g/G | First / last part, page, first / last row |
| Space, `z` | Fold or unfold; on a leaf, fold its parent |
| `*` / `-` | Unfold the whole subtree / fold the parent |
| Alt+0 | Fold every node, so that only the top level shows, when any node is open; otherwise unfold every node |
| Enter, F2 | Edit the part. On `true`, `false` or `null`, choose the type instead |
| Tab, Shift+Tab | Next / previous editable part |
| `a` / `i` | Add after / before. On a container's `{…} (n)` or `[…] (n)`, add inside it (`a` last, `i` first). An empty XML element shows `(0)` after its tag, and `a` / `i` on it add a child. On the `$` marker of a JSON document, add a comment after / before the root. Next to a similar sibling the new entry copies its shape (`<add key="" value=""/>`); otherwise a dialog asks what to add |
| `A` / `I` | Add a child last / first, from any part of an XML element or a JSON object or array |
| `+` | Add an attribute to the element |
| Delete | Delete the node, or the attribute under the cursor (undo restores it) |
| Alt+Up/Down, K/J | Move the node among its siblings, with its comments |
| Alt+Shift+Up/Down | Move the node into the object, array or element just above it (as its last child) / just below it (as its first child). When the node is first / last in its parent, it moves out, before / after the parent. Next to a value that holds nothing, it moves one step, like Alt+Up/Down. An array item going into an object asks for its key; a member going into an array loses its key; a key already taken there gets the next number (`port2`) |
| Alt+Left/Right | Move the attribute |
| Ctrl+F1 | Open the command palette (see Command palette). Not while a field is open |
| Shift+F1 | Open the file path menu under the file name: `Copy` and a path of the file, for the path relative to the outermost git repository that holds the file (or else to the current directory when the file is inside it), the absolute path (with `/`) and the file name, such as `Copy docs/app.json`. Typing filters the items by the whole path; a path too wide for the screen is shown cut in the middle. Enter copies the chosen item (OSC 52 and the clipboard) and says `Copied …`; Esc closes. A click on the clickable part of the title bar (the file name, its unsaved `*` and the `▾` glyph after them) does the same; the `[format]`, the schema and the position are not clickable. Hosted in termex, the workspace shows the menu under the tab instead |
| `t` | Change a JSON value's type. Changing to array wraps the value: `"a": 1` becomes `"a": [1]` (a null becomes `[]`). A one-element array changed to its element's type unwraps: `"a": [1]` becomes `"a": 1` |
| `d` | Duplicate the node. The copy goes right after it, with its attached comments, and the cursor moves to the copy. A copied key gets a number: `port` gives `port2`, `server1` gives `server2`, then the next free number |
| `T` | Open the table editor |
| `/`, Ctrl+F | Find in keys, names and values; n / F3 next, N / Shift+F3 previous. Enter goes to the next match; Esc closes the search |
| `c` / `Y` | Copy the value / the path to the clipboard |
| Ctrl+Z, `u` / Ctrl+Y | Undo / redo |
| Ctrl+E | Switch between the tree and the text |
| Ctrl+S | Save |
| Ctrl+O | Open another file |
| Ctrl+Q | Quit |

**Editing a value.** Enter opens a field over the part with its current value, as wide as the value (at least 10
columns); it grows as you type. Enter saves the change into the document, Esc cancels, Tab saves and moves to the next part. If the value is not valid (a number that is not a number, a key that
already exists, a name XML does not allow), the field stays open and the message says why. A value with line breaks opens
in a multi-line editor (F4 switches to it from the field); OK or F2 commits, Esc cancels. Nothing is written to disk
until Ctrl+S.

**Saving.** Ctrl+S writes the file in place, keeping its permissions and owner. If the file was changed by someone else
since it was opened, cfgedit asks whether to overwrite it, reload it, or cancel. Quitting or opening another file with
unsaved changes asks whether to save, discard or cancel; the default is Save.

**Changes on disk while it is open.** cfgedit checks the file once a second, so a change made by another program shows
up without a save. A change to a file with no unsaved edits reloads it. The reload is an undo step: Ctrl+Z goes back to
the text before it, and a message says the file was reloaded (there is no message when there was nothing to undo). A
change to a file with unsaved edits asks whether to reload it or keep your changes; the default is Keep mine. Reloading
keeps your edits as an undo step, except in text mode, where it discards the text you typed. Keep mine leaves your
document as it is, and Ctrl+S then overwrites the file without asking again; it stays marked unsaved while it differs
from the file on disk, even if you undo all your edits. If the file is deleted or moved, cfgedit asks whether to keep
the document, which then becomes an unsaved new file that Ctrl+S creates again, or to close it.
Close discards unsaved changes and returns to the recent-files list. The check waits while an inline editor, a dialog or
the picker is open, and is done as soon as they close.

## Schemas

A file can have a schema: a JSON Schema for JSON, JSONC, JSON5, YAML and TOML files, an XSD schema for XML files. With
one, cfgedit marks problems, completes keys and values, and shows the schema's help. A schema only advises: it never
stops an edit, a save or a quit. `.env` files have no schema.

**Which schema.** The first of these that gives one:

1. `--schema <path|url>` or `--no-schema` on the command line.
2. Your pick for the file, made with Ctrl+K (stored in `settings.json`, see below).
3. A reference in the file: a top-level `"$schema": "<url or path>"` in JSON; a
   `# yaml-language-server: $schema=<url or path>` comment or a top-level `$schema` key in YAML; a `#:schema <url or path>`
   line before the first key or a top-level `$schema` key in TOML; `xsi:noNamespaceSchemaLocation` or `xsi:schemaLocation`
   on the root element in XML. A relative path is taken from the file's folder. The top-level `$schema` key is not
   checked as data.
4. A catalog listed in `settings.json` (SchemaStore's format: `name`, `fileMatch`, `url`, and `xmlNamespace` for XML).

JSON Schema drafts 4, 6, 7, 2019-09 and 2020-12 are supported (a schema without `$schema` is read as draft 7), and XSD 1.0.
The cmdr and logvu config schemas are built in (their `$schema` URLs work offline).

**Problems.** The title shows the schema and the number of errors (`✗`) and warnings (`!`):
`app.json [json] schema: app ✗ 2 ! 1`. Rows with a problem have `✗` or `!` in a column on the left (a dim `•` on a folded
row with a problem inside), and the value or name at fault is drawn in red or yellow. On a row with a problem the line
under the tree shows the message instead of the path, with `(+n)` when there are more.

| Key | |
|---|---|
| F8 / Shift+F8 | Next / previous problem (unfolds what hides it) |
| `!` | List all problems; Enter goes to one |
| F1, `?` | Help for the key, value, element or attribute under the cursor, in a dialog: its description, type, allowed values with their descriptions, default, examples, limits and where the schema says it. A `pattern` shows its visible characters written out, and an "In the pattern:" list names the escapes that remain (such as `\u00a0  no-break space`). On an allowed value that has a description, the value and that description. Up/Down, PgUp/PgDn, Home/End scroll a long help; Esc, Enter, F1, `?` or `q` close it. `?` is text while a field is open |
| Ctrl+K | Choose the schema: Automatic, None, a file, a catalog entry, a recent one or a URL |

**Lists.** The lists that a schema gives (the keys to add, the kinds of item, the XML elements and attributes, the allowed
values of a value) are dialogs with one short row for each choice: the name (a required name is marked `*`), a variant's
title, or a value. A pane beside the list shows the highlighted row's description; for a key or an element it also shows
the type, the default and the flags. The pane goes under the list when the screen is narrower than 63 columns, and the
dialog is at most 90 columns wide. Typing filters the list to the rows
whose text contains what you type, ignoring case. `Other key…`, `Edit as text…` and the like are always shown, whatever
the filter. Up/Down, Page Up/Page Down, Home and End move in the list, Enter picks a row and Esc cancels. A list too long
for the screen scrolls, with a scroll bar.

**Completion.** Adding (`a`, `i`, `A`, `I`) to an object that the schema describes lists the keys it allows and the
object does not have yet, required ones first; `Other key…` adds any key when the schema allows it. The chosen key is
added with the schema's default (or its first allowed value, or an empty value) and the members it requires, as one undo
step; the required members come in the order the schema declares them (a cmdr command's `name`, then its `program`).
A key whose schema allows one kind is inserted at once, its value in the editor; `null` does not count beside another
kind, so a `["string", "null"]` key (a cmdr command's `description`) is inserted at once as `""`, and `t` changes its
kind afterwards. A key with two or more non-null kinds opens the Add dialog with the kinds limited.
Adding to an array whose items can be one of several kinds lists those kinds (for a cmdr config: Command or Group). In
XML, the list has the elements allowed at that place, in the order the schema wants them, and `+` lists the missing
attributes. Enter on a value that the schema limits to a set of values lists them, each with its description in the pane;
`Edit as text…` types something else. In the value field, Ctrl+Space lists the allowed values, examples and the default,
and a problem with what you are typing shows under the field as you type. `t` lists the types the schema allows first.

**Remote schemas.** A schema at an `https` URL is downloaded only with your consent: the first time a host is needed,
cfgedit asks `Fetch the schema from <host>?` (Fetch, Not now, Never for this host). The answer for the host is kept, and
downloaded schemas are cached and checked again after a week. Only `https` is used, with redirects only to `https`.

**Application checks.** A cmdr or logvu config file that names its app's schema (the cmdr and logvu schema URLs above) also
gets the app's own checks: the rules the app enforces when it loads the file and the schema does not state, such as two
groups with the same name, a log path used by two commands, or an unknown time zone. Their problems appear with the
schema's, in the same places and the same lists, and their messages start with `cmdr:` or `logvu:`. logvu reports one of
its problems at a time (the first one it finds). `--check` prints them too (`path:line:col: error: cmdr: …`). They run
only for a JSON-family file (JSON, JSONC, JSON5) and only when the file's schema is the app's, so `--no-schema` or another
schema turns them off.

**Settings.** `settings.json`, next to `recent.json`, holds your schema picks, catalogs, recent schemas and the
per-host answers. cfgedit edits it the way it edits any file, so comments you add there are kept, and it has a schema of
its own, so opening it in cfgedit gives completion and help.

## Command palette

Ctrl+F1 opens the command palette over the tree, the table editor or the text: the commands of that mode, each with its
key at the right, under a filter field. A click on `^F1 Commands` at the right of the hints row opens it too. The tree's
list follows the place and the document: Show as table where `T` applies, the problem commands while there are
problems, Help where F1 has something to say, and the attribute commands in XML. A hosted editor lists no Schema or Open
file, and its last command goes back to the host. The palette is not offered while a field is open. Opened from the search field, it lists the commands of the content the search acts on, and runs the chosen one there; Esc gives the focus back to the field.

| Key | |
|---|---|
| Typing | Filters the list: a command stays when every word typed occurs in its name or its key, ignoring case |
| Up / Down, PgUp / PgDn, Home / End | Move the selection in the list |
| Enter, or a double-click | Run the selected command, as its key would |
| Esc, Ctrl+F1 or click X beside the filter | Close the palette |

## Table editor

`T` on a list shows it as a table: a JSON array whose items are all objects (one column per key) or all plain values, a TOML
array of tables (`[[items]]`) or inline array whose items are all inline tables or all plain values, or an XML element
with repeated child elements of the same name (one column per attribute, per single text-only child element, and for the
text). In TOML, the rows are the items, and the columns are their keys in the order they first appear; a subtable or an
array in a cell shows its count, `{…} (n)` or `[…] (n)`. A YAML sequence whose items are all mappings, or all scalars, opens the same way:
the rows are the items, the columns are the keys in order of first appearance, and a nested mapping or sequence shows its count.
An alias in a cell shows its name (`*b`) and is read-only. Esc returns to the tree.

| Key | |
|---|---|
| Arrows, hjkl | Move between cells |
| Enter, F2 | Edit the cell; editing an empty cell (`·`) adds that key or attribute to the row |
| Delete | Clear the cell (remove the key or attribute); on the `#` column, delete the row |
| `d` | Duplicate the row: the copy goes right after it, and the cursor moves to the copy in the same column |
| `a` / `i` | Add a row after / before, shaped like the current one |
| Alt+Up/Down | Move the row |
| Enter on `{…} (n)`, `[…] (n)`, `<…>` | Open that nested value in the tree |

## Text mode

A file that does not parse opens as plain text, with the cursor at the error and the error shown under it. Fix it and
press F5 to see the tree. Ctrl+E switches between the tree and the text at any time, keeping the cursor on the same place.
Ctrl+S on text that does not parse asks before saving it anyway.

Text mode shows the file's text exactly as it is, line endings included, and saving writes back only what you changed.
The text is coloured for the file's format, except in files over 2 MB or with a line over 20,000 characters.
Enter and paste insert the file's own line ending (CRLF in a CRLF file). A file that mixes line endings is editable
too: its other lines keep theirs, and new line breaks use the one the file uses most. Tab inserts a tab character, drawn
four columns wide.

## `.env` files

Each line is `NAME=value`, with the usual comments, `export` and quotes. A name is split on `__`, as ASP.NET Core splits
its environment configuration, so `Logging__LogLevel__Default` is shown as `Logging` › `LogLevel` › `Default`. A group is
every name that shares a prefix, and it shows where its first entry is, with all its entries below it in file order.
Grouping is case-sensitive, and the lines of a group do not have to be next to each other.

- **Values** are written in the plainest form that every common loader reads the same way: unquoted, else in single
  quotes, else in double quotes. An edit keeps the quote style when it still fits. `${VAR}` is shown and kept as written;
  cfgedit never expands it. A value in double quotes that contains `$` or `\` shows a note, because loaders may expand
  `$` or read `\` differently there.
- **Renaming** a group renames every key under it, as one undo step. A new name may not add or remove a `__`, and may not
  merge with a sibling.
- **Adding** inside a group writes `Group__Key=`. The dialog offers an entry (its key, with an empty value) or a comment.
- **Deleting** an entry deletes its line and the comments shown with it. Alt+Up/Down moves an entry among its siblings;
  the move is refused when either sibling's lines are not next to each other. Alt+Shift+Up/Down moves an entry or a group
  into the group above / below, or out of its group, by renaming its keys (`A__x` moving into `A__B` becomes `A__B__x`).
- **Types and tables:** every value is a string, so `t` says so and `T` has no table editor for `.env`.

## TOML files

A TOML table is shown by its meaning, not by how the text spells it: `[a]`, `[a.b]`, `a.b.c = 1` and an implicit `a` made by
`[a.b]` are one table `a` with its members, and a table's members are listed in the order they first appear. An array of
tables (`[[items]]`) is an array whose items are tables; an inline array or inline table is shown the same way. Scalars show
their value as JSON scalars do (strings without quotes), and the detail line names the TOML kind: `string`, `integer`,
`float`, `boolean`, `offset date-time`, `local date-time`, `local date` or `local time`.

- **Values** are written as typed for numbers and dates. A string keeps its form when that form can hold the new text
  (literal, or multi-line for a value with line breaks); otherwise it is written in basic quotes.
- **Renaming** a table renames its key in every place that names it, including headers below it (`[a.b]`) and dotted keys,
  as one undo step. A rename onto an existing sibling is refused.
- **Adding** `a` on a table, or on the root, offers string, integer, float, boolean, date-time (asks for its text), table,
  array and comment, and asks for a key. Where the text goes follows the table: a key/value after the table's last one in
  its section, a `[parent.key]` header for a new table in a header-defined table, a dotted key in a dotted table. `a` on an
  item of an array of tables copies its shape, with empty values.
- **Types:** `t` opens the type menu (string, integer, float, boolean, date-time, table, array). A date-time asks for its
  text. Changing to array wraps the value (`a = 1` becomes `a = [1]`), and a one-item array changed to its item's type
  unwraps (`a = [1]` becomes `a = 1`); a table with children changed to anything else asks before they are dropped. A table defined by a header or by dotted keys cannot change type: delete it instead.
- **Deleting** a table deletes every piece that defines it, its subtables included. Alt+Up/Down moves a key/value, an item or
  a sibling header section; a move is refused when the units are not next to each other.
- **Moving into and out of tables:** Alt+Shift+Up/Down moves a key/value into the table above / below or out of its table, and
  items and members between inline arrays and inline tables. A key/value always goes before the table's subtable headers. A
  header table moves with its subtables, and their headers are renamed (`[a.b]` moving into `x` becomes `[x.b]`). Refused,
  with a message: tables defined by dotted keys or only by their subtables, a header table going into an inline table or an
  array, and an entry with comments going into an inline table or array.
- **Tables:** `T` on an array of tables, or on an inline array of inline tables or of plain values, opens it as a table
  (see Table editor). A table cell is edited like a value, and a missing cell is added with the most common kind of its
  column. `a`, `i`, `d` and Alt+Up/Down add, duplicate and move rows as they do in JSON, and Delete deletes a row.
- **Text mode:** a file that is not valid TOML 1.0 opens in text mode at the error. Two valid constructs that the second
  parser (Tomlyn) misreads are refused with a message and open in text mode: a `[x.sub]` header, or a new `[[x]]` item,
  when another table follows an array of tables `[[x]]`.

## YAML files

cfgedit reads the config subset of YAML 1.2: block and flow mappings and sequences (including sequences that are not indented
under their key), the five scalar styles (plain, single and double quoted, literal `|` and folded `>`), comments, `---` and `...` markers
with several documents, `%YAML` and `%TAG` directives, anchors, aliases, tags and merge keys (`<<: *base`). A file that uses
anything outside this subset, or that YAML itself rejects, opens in text mode at the error, with the reason. The reasons
include complex keys (`? `), keys that are collections, aliases or block scalars, and keys that span lines. A few valid
shapes that YamlDotNet, the second parser cfgedit checks against, reads differently are refused too: a tab on a blank line
between entries, a block scalar whose content ends in spaces or blank lines with no final line break, and a block scalar without
`-` chomping that ends the file
with no line break. The message for the last one says to add a line break at the end of the file, and adding it lets the
file open as a tree.

- **Rows:** a file with one document shows that document's root as `$`. A file with several documents shows each one as a
  row `---[0]`, `---[1]` and so on. A mapping member is `key: {…} (n)` and a sequence member `key: […] (n)`, and an item is `0: …`.
  A scalar shows its value without quotes, an empty string as `""` and a null with no text as `null`. The detail line
  names the YAML kind: `null`, `boolean`, `integer`, `float` or `string` (quoted and block scalars are strings).
- **Anchors, tags and aliases** are shown on their row, between the key and the value (`base: &b {…} (3)`, `port: !!str 80`,
  `use: *b`). They cannot be edited. An alias is shown as written and is not expanded. A merge key is an ordinary member
  whose value is an alias.
- **Values** keep their style when the style can hold the new text. A plain value that is changed to `true` is written
  `'true'` (single quotes), so that it stays a string. A value with line breaks is written as a literal block. A new empty
  string is written `''`, and the text typed into it keeps that style.
- **Keys** are written plain when that is safe and quoted when it is not. A rename onto an existing sibling is refused.
- **Adding:** `a` on a mapping adds a `key: value` member after the entry it follows, with the key the dialog asks for, and
  `a` on a sequence adds a `- value` item. The kinds are string, number, boolean, null, mapping, sequence and comment. A
  new item next to a sequence item copies its shape, so a sequence of mappings gets a compact `- name: ''` item. Adding to
  an empty `{}` or `[]` turns it into block style. An empty `{}` that is a sequence item becomes a compact mapping on the
  dash line. Flow collections take JSON-style commas.
- **Types:** `t` opens the type menu (string, number, boolean, null, mapping, sequence). Changing to sequence wraps the value:
  `a: 1` becomes `a:` with the item `- 1` below it (in a flow collection, `[1]`); a null becomes `[]`. A one-item sequence
  changed to its item's type unwraps (`a:` with `- 1` below becomes `a: 1`). A mapping or sequence
  with children changed to anything else asks before they are dropped. An alias can only be wrapped in a sequence. A block
  scalar with an indentation indicator (`|2`) cannot be wrapped.
- **Deleting** a node deletes it with its comments. An anchor that an alias still refers to cannot be deleted; the message
  names the alias, as in `*b refers to it`.
- **Moving:** Alt+Up/Down moves an entry or an item among its siblings. A document can be moved the same way, and a
  document can be deleted, but adding a document is refused (`adding a document is not supported`). Alt+Shift+Up/Down moves a
  node into the mapping or sequence above / below, or out of its parent, within its document; a member going into a sequence
  becomes a `- ` item and an item going into a mapping asks for its key. Refused, with a message: a block value going into a
  flow collection, a plain scalar that flow syntax would read differently (quote it first), a merge key (`<<`) going into a
  sequence, and a move after which an alias would come before its anchor or refer to another anchor.
- **Tables:** `T` on a sequence whose items are all mappings, or all scalars, opens it as a table (see Table editor). A missing
  cell is added with the most common kind of its column (integers and floats count as numbers; a tie gives a string), and a
  cell is edited like a value, keeping its style. `a`, `i`, `d` and Alt+Up/Down add, duplicate and move rows as in JSON, and Delete deletes a row. A sequence
  with an alias item, or with items of mixed kinds, is not a table. An alias cell cannot be edited or cleared in the table.

## What is kept

cfgedit edits the file's text, not a reformatted copy of it. Saving without changes writes the same bytes. An edit
changes only the edited value or name; a new entry copies the indentation, quote style and separators of its neighbours;
a deleted entry takes its comments with it. Every edit is checked: the new text is parsed again and must contain exactly
the intended change, so a fault in cfgedit can refuse an edit but never corrupt the file.

XML is checked by .NET's XML reader. A value containing an entity declared in the file's DOCTYPE is shown and edited as
raw text (marked `raw`). Files whose entities contain markup open in text mode only.
