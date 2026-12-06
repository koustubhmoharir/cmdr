# dbx design

dbx is a .NET 10 terminal tool for Windows and Linux for exploring databases and running queries, built alongside cmdr
with the repository's Terminal.Gui fork. The long-term goal is the everyday capabilities of SQL Server Management Studio
or pgAdmin. It is built incrementally; this document describes the first cut and the decisions that later work must
keep. Progress is tracked in [dbx-tracker.md](dbx-tracker.md).

## Scope of the first cut

- Named connections in a JSON config file: view (secrets never on screen), add, edit, remove, test and open.
- Each open connection is a tab in the top row; at most one is selected.
- Under it, a row of query tabs belonging to the selected connection. Each query tab is its own database session.
- The main area: the query text on top, the results (usually tables) below.
- Saved queries per connection (parameterised, editable, saved in the config) and built-in queries per provider (tables,
  views, columns, ...).
- Query text is an SQL template (the `ckiecho/sqla` syntax, below).

Later: object explorer tree, GO batch splitting, transaction UI, editing data in the grid, export, more providers
(Oracle, MySQL, SQLite, ODBC, ...), `envScript`. Syntax highlighting and completion are planned below
([Highlighting and completion](#highlighting-and-completion)).

## Command line and config file

- `dbx` opens the default config file: `<ApplicationData>/dbx/dbx.json`, that is `%APPDATA%\dbx\dbx.json` on Windows
  and `$XDG_CONFIG_HOME/dbx/dbx.json` or `~/.config/dbx/dbx.json` on Linux.
- `dbx <config.json>` opens another file. `dbx --version` prints the version.
- A missing file is an empty config. It is created, with the `$schema` member, on the first save.
- The file is JSON with comments and trailing commas allowed (as cmdr reads its config). Member names are
  case-sensitive.

```json
{
  "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json",
  "secrets": { "aws": { "region": "ap-south-1" } },
  "connections": {
    "sk-dev": {
      "provider": "Npgsql",
      "connectionString": "Host=postgres;Database=sk;Username=${aws-secret:dev/db#username};Password=${aws-secret:dev/db#password}",
      "variables": { "schema": "sk" },
      "queries": {
        "Users by type": {
          "sql": "select * from {{.schema}}.{{users}} where {{type}} = {{@rowType}} and {{name}} like %{{@q}}%",
          "parameters": { "rowType": { "type": "text", "default": "admin" } }
        }
      }
    }
  }
}
```

| Member | Meaning |
|---|---|
| `secrets.aws.region` | Optional. The AWS region of secrets given by name (secrets given by ARN use the ARN's region). |
| `connections` | Optional. Connection name → connection. A name is non-empty and has no control characters. |
| `connections.*.provider` | **Required**, no default. The ADO.NET provider invariant name: `Microsoft.Data.SqlClient` or `Npgsql` in the first cut. Matched ignoring case, as SheetKraft does. |
| `connections.*.connectionString` | Required. An ADO.NET connection string in the provider's syntax, as in SheetKraft's `connections.config`; may contain secret placeholders. |
| `connections.*.variables` | Optional. Name → text: the values of the template's `{{.key}}` forms for this connection's queries. |
| `connections.*.queries` | Optional. Query name → saved query. Queries belong to one connection (they name its schemas and tables). |
| `queries.*.sql` | Required. The query text (an SQL template). |
| `queries.*.parameters` | Optional. Parameter name → `{ "type", "default", "nullable" }`. `type` is `text` (default), `int`, `decimal`, `bool`, `date` or `datetime`. `nullable` (default false) allows sending NULL. Declaring a parameter is optional; an undeclared `{{@p}}` is text. |

Problems (wrong types, unknown members, unknown provider, missing required members, malformed placeholders, malformed
templates) are reported with a JSON pointer to the value, through a `DbxConfigException` when loading and through
`DbxConfigCheck : IConfigCheck` in hosted cfgedit (F4 "Edit config", see [hosted-cfgedit-design.md](hosted-cfgedit-design.md)).
A JSON schema lives in `schemas/dbx-config.schema.json`; a schema agreement test keeps it in step with the loader, as
for logvu.

**Plain-text passwords** are allowed, with a warning: `DbxConfigCheck` reports a warning for a password keyword whose
value is not exactly one secret placeholder; the connections list marks such a connection with ⚠; saving a typed
password from the connection dialog asks for confirmation (default button: Save).

### Changes made by dbx

dbx changes its config file only through `Cfgedit.Core` edit operations (`ConfigDocument.Apply`), saved through
`DocumentFile` (and so `AtomicFile`). Bytes that the edit does not touch are never changed: comments, layout and
members dbx does not know survive. The changes are: add, change, rename and remove a connection (removing one removes
its queries, and the confirmation says how many); save (add or replace), rename and remove a query.

Before saving, dbx checks whether the file changed on disk since it was read. If it did, the file is read again and the
edit is applied to the new document by name; if the edit's target no longer matches (for example the connection was
removed), the save is refused with a message and nothing is written.

## Secrets

The placeholder syntax and the rules are those of SheetKraft (`SheetKraftAppModel/AwsSecrets.cs`,
`SheetKraftAppModel/docs/AwsSecrets.md`), ported to `Dbx.Core/Secrets` with all their hardening and tests
(`SheetKraftAppModelTests/AwsSecretsPlaceholderTests.cs`, `AwsConnectionStringSecretsTests.cs`):

- `${aws-secret:<name or ARN>[#json-key]}` anywhere in a value; `$${` is a literal `${`; any other `${...}` is kept as
  written. A malformed aws-secret placeholder (no closing `}`, empty id, empty key, invalid ARN, spaces around the id)
  is an error.
- A connection string keeps its placeholders until a connection is opened. It is parsed with
  `DbConnectionStringBuilder` (ODBC rules for ODBC), placeholders are expanded per value and the string is rebuilt, so
  values with `;` or quotes are quoted correctly. Placeholders are allowed only in values of keywords that the
  provider's builder types as text; a keyword with a placeholder is an error.
- All placeholders in one connection string refer to the same secret, so username and password come from one version.
- When opening fails with a login error (SQL Server 18456, Postgres 28P01/28000, Oracle 1017) the secret is fetched again;
  if its version changed, the string is expanded again and the open retried once. A secret is fetched at most once per
  30 seconds; concurrent callers share one fetch.
- Credentials come from the AWS SDK default chain (`AWSSDK.SecretsManager`). The region comes from the ARN or
  `secrets.aws.region`; when neither is available the error says so and how to fix it.
- Every error names the connection, the keyword, the secret, the JSON key and the region, never a value.

Secret sources are behind an interface keyed by the placeholder type (`aws-secret` today), so another secrets manager
can be added without changing the syntax.

**Never on screen.** A connection string is shown only masked: values of the provider's password keywords and of
keywords that look sensitive (containing `password`, `secret` or `token`, `pwd`, `pass`, access keys) are shown as
`********`, except a value that is exactly one placeholder, which is shown as written (a reference is not secret). A
string that cannot be parsed is shown as `(invalid connection string)`, never raw. Resolved values are never shown,
logged, stored or put into a message. A TUI test checks that a resolved password appears in no screen cell.

## Providers and dialects

A provider registry maps invariant names to providers. A provider supplies its `DbProviderFactory`, its password
keywords, its login-failure test and, optionally, an SQL dialect. A dialect supplies what templates need (identifier and
text quoting, keyword mapping, parameter style, LIKE escaping) and the provider's built-in queries. The first cut has
SQL Server (`Microsoft.Data.SqlClient`) and PostgreSQL (`Npgsql`). Others are added later by registering a provider;
plain SQL runs on a provider without a dialect, templates need one.

## SQL templates

Query text is an SQL template in the syntax of `CodeKraft/golang/ckiecho/sqla` (`sql_builder.go`, `dialects.go`,
documented in `ckiecho/docs/SqlBuilder.md`), ported to `Dbx.Core/Templates` with the expected outputs of
`sql_builder_test.go` and `dialects_test.go` as test oracles. Every query tab's text goes through it; text without
`{{` runs exactly as written.

| Form | Result |
|---|---|
| `{{ident}}` | `ident` quoted as an identifier (`[ident]`, `"ident"`). |
| `{{.key}}` | The connection variable `key`, quoted as an identifier. |
| `{{#text}}` / `{{.#key}}` | Quoted text (`N'…'` on SQL Server, `'…'` on PostgreSQL). |
| `{{.^key}}` | The variable inserted without quoting. |
| `{{^now}}`, `{{^true}}`, `{{^false}}` | The dialect's keyword (`SYSUTCDATETIME()` / `(statement_timestamp() AT TIME ZONE 'UTC')`, `1`/`0` on SQL Server). |
| `{{@p}}` | A real parameter: `@p` on SQL Server, `$n` (positional) on PostgreSQL. |
| `%` next to `{{@p}}`, `{{#x}}`, `{{.#key}}` | A LIKE pattern: the `%` moves into the value, special characters are escaped (also `[` `]` on SQL Server) and `escape '\'` follows. Each form in which a parameter is used gets its own SQL name (`q_1`, ...) skipping names the template uses. |
| `\{{` | A literal `{{`. |

An unclosed or nested placeholder is an error. A `{{.key}}` without a variable is an error naming the key and the
connection. Unlike sqla, a variable that a query does not use is not an error: a connection's variables serve all its
queries. Also unlike sqla, a bound LIKE value keeps its apostrophes (sqla drops `'` from a bound LIKE value, so
`O'Brien` would match `OBrien`).

Before a run, the parameters of the template are asked for in a dialog: one field per distinct `{{@p}}`, typed and
prefilled from the declaration, with NULL offered for nullable parameters. The last values are remembered for the
session. Values are converted to the declared type and sent as parameters, never spliced into the text.

## User interface

```
 sk-dev* │ mssql │                                   ← connection tabs (one selected)
 Query 1 │ Tables* │ Users by type │                 ← query tabs of the selected connection
┌──────────────────────────────────────────────────┐
│ select * from …            (TextArea editor)     │
├──────────────────────────────────────────────────┤
│ [Result 1] [Result 2] [Messages]   1 000 rows    │
│ id │ name │ created     (result grid)            │
└──────────────────────────────────────────────────┘
 F5 Run  ⇧F5 Cancel  … hints …              ^F1 Commands  ^Q Quit
```

- **Connections dialog.** Opened by a key and at startup when no connection is open. Lists name, provider and the
  masked string (⚠ for a plain-text password). Enter opens, F2 edits, Ins adds, Del removes (confirmed), a key tests.
  The add/edit dialog has Name, Provider, Connection string and Password (typed masked, or a secret reference). When
  editing, the string is shown masked, and a `********` left in it keeps the stored password. Test and Open run in the
  background with a "Connecting…" window that Esc cancels; Test reports the server version.
- **Query tabs.** Each has its own `DbConnection`, opened on its first run and closed with the tab. Run executes the
  selection, or all text when there is none. Cancel stops the running command. Saving a saved query writes it back;
  a new or built-in one is saved under a name. A modified tab is marked `*`; closing it or quitting asks.
- **Error lines.** An error's line is mapped back to the editor (the line of the run's first selected line is added).
  SQL Server reports the line within the batch. PostgreSQL reports a position within the failing statement only, so in
  a text with several statements the line can be too small; a single statement is exact. (Known limitation; dbx may
  later split statements itself.)
- **Results.** One sub-tab per result set and a Messages tab (rows affected, `PRINT` / notices, errors with line
  numbers). Rows stream into the grid up to a row cap, with a notice. NULL has its own style, binary shows as `0x…`,
  a long value opens in full. Widths go through `DisplayWidth`. Rows are striped (`RowStripe`), and the cursor's row
  has its own background in full width (`CursorRow`: the base background 50% toward the cursor cell's blue), the cursor
  cell keeping its colours. Leading columns can be frozen: `GridPosition.FrozenColumns` per result set; the line is the
  gutter, the frozen columns, ` ┃ `, then the scrolling columns from `FirstColumn` (kept ≥ the frozen count). A click
  on a separator (any line) freezes every column to its left, hidden ones included; a click on ` ┃ ` unfreezes; Alt+F
  freezes through the cursor's column and toggles off on the same column.
- **Command palette.** Ctrl+F1 lists the commands of the focused part, as in the other apps.
- **Key bindings** are chosen when the TUI milestones are planned and checked in a real terminal with the pty driver.

## Highlighting and completion

The query editor is `Shared.Tui.TextArea`, a `Terminal.Gui.Editor.Editor` (NuGet package). The editor has the two hooks
this needs: `HighlightingDefinition` (the xshd highlighting engine, as mdedit's source editor uses) and
`CompletionProvider` (`IEditorCompletionProvider`: the provider says which key opens the popup and returns the items
for the caret; the editor draws, filters and inserts as one undo step). The work is dbx's SQL knowledge, in four steps,
each usable on its own.

### Step 1. Highlighting

- **Vocabulary in Dbx.Core.** `Dbx.Core/Language/SqlVocabulary`: per dialect (SQL Server, PostgreSQL), the keywords,
  the built-in functions and the type names, lower case, compared case-insensitively. Keywords are the dialect's
  reserved words plus the statement words of everyday use; non-reserved words that are common column names (`name`,
  `type`, `value`, ...) are left out, so that they are not coloured as keywords. The same lists serve completion
  (step 2). No Terminal.Gui.
- **Grammars in Dbx.** One embedded xshd per dialect (`src/Dbx/Tui/Highlighting/SqlServer.xshd`, `PostgreSql.xshd`)
  with the lexical rules; the vocabulary is added to its main rule set in code (the xshd object model, before
  `HighlightingLoader.Load`), so the word lists exist once. The package's own `TSQL` grammar is not used: it treats
  `\` as an escape in strings, and it knows no bracketed or quoted names, numbers, dollar quoting or placeholders.
- **Lexical rules.**
  - Both: `--` line comments; `/* */` block comments, nested; `'…'` strings with `''` as the escaped quote; numbers
    (`12`, `1.5`, `.5`, `1e-3`); functions only when `(` follows (a column named `count` is not coloured).
  - SQL Server: `N'…'`; `[…]` names with `]]` as the escaped bracket; `"…"` names; `@variable` and `@@name`;
    `0x…` binary literals.
  - PostgreSQL: `E'…'` strings with backslash escapes; `"…"` names with `""` as the escaped quote; dollar quoting
    (`$$…$$`, `$tag$…$tag$`); `$1` positional parameters. The engine compiles a span's end without the begin's
    groups, so an end cannot repeat the begin's tag. `$$` and a fixed list of common tags (`function`, `body`, `fn`,
    `func`, `proc`, `sql`, `q`, `_`, `do`, `code`) are exact spans, ending only at the same tag; any other `$tag$`
    ends at the next `$$` or `$tag$` of any name (an unusual tag with a different tag nested inside ends early).
  - Template placeholders: `{{…}}` is coloured everywhere, inside strings, comments and quoted names included, because
    the template step replaces it there too; `\{{` is not a placeholder. An unclosed `{{` colours to the line's end.
- **Colours.** Every xshd colour names its Terminal.Gui role with `category=` (keyword `CodeKeyword`, function
  `CodeFunctionName`, type `CodeType`, string `CodeString`, comment `CodeComment`, number `CodeNumber`, quoted name
  `CodeIdentifier`, variable and positional parameter `CodeAttribute`, placeholder `CodePreprocessor`), so the theme's
  code colours apply; the xshd foreground is the fallback for a theme without them.
- **Selection.** A query tab's editor gets the grammar of its connection's provider (by dialect); a provider without
  one has no highlighting. Definitions are built once per process and shared by the editors; they are not registered
  in the global `HighlightingManager`.
- **Tests.** The grammar is tested without a terminal: a `DocumentHighlighter` over a `TextDocument`, asserting the
  colour name of each section (exact expected spans per line, multi-line comments and strings, nesting, placeholders
  in every context, every vocabulary word). A window test checks each provider's editor gets its definition; the look
  is checked once with the pty driver.

### Step 2. Keyword and template completion

Items: the dialect's keywords, functions and types; inside `{{.` the connection's variables, inside `{{@` the
parameters the text already uses. Items are filtered by the word before the caret.

- **Opening.** Ctrl+Space opens the popup at any time (the result grid's Ctrl+Space only applies while the grid has the
  focus). It also opens by itself once two letters of a word are typed, and right after `{{.` and `{{@`. It closes when
  no item matches, when the caret leaves the word, and on Esc.
- **Two modes**, as Visual Studio has them:
  - *Committing*: the popup was opened with Ctrl+Space, or the user moved the selection with the arrow (or page) keys.
    Tab, Enter and Space insert the selected item (Space then also types its space). The selected item has the
    selection background.
  - *Suggesting*: the popup opened by itself and the selection has not been moved. Tab and Enter insert the selected
    item; Space types a space and closes the popup. The selected item has no background, only an arrow glyph in the
    popup's gutter.
- **Esc** closes the popup without inserting and does nothing else (it does not reach the window).
- With the popup closed, Tab, Enter and Esc keep their meanings (focus to the results, new line).
- Ctrl+Space goes into the palette (editor commands); the keys are checked with the pty driver.

**What is offered (Dbx.Core, `Language/SqlCompletion`, pure).** For a text, a caret offset, a dialect, the
connection's variables:
- *Placeholder context* first, whatever the lexical state (placeholders work inside strings and comments too): the caret
  is in an unclosed `{{` on its line (not `\{{`, no `}}` between). After `{{.`, `{{.#` or `{{.^`: the variables. After
  `{{@`: the parameter names used elsewhere in the text (`{{@name` forms, the one at the caret excluded). After `{{^`:
  `now`, `true`, `false`. `{{#` and a bare `{{` offer nothing in this step.
- *Code context*: the caret ends a word (letters, digits, `_`, not starting with a digit) in code — not in a string,
  comment or quoted name. Offered: the dialect's keywords, functions and types whose start matches the word, case
  ignored, sorted. Inserted in upper case when the typed word has letters and all are upper case, else lower case.
- Lexical state comes from a scanner (`Language/SqlScanner`) with the grammars' rules, exact where the grammar
  approximates (PostgreSQL `$tag$` ends only at the same tag). Step 4's tokenizer builds on it.
- The result: the replaced range (the word, or the name after the sigil), the items, and whether automatic opening
  applies (two or more letters typed in code; right after the sigil in a placeholder). No popup when there are no
  items, or the only item equals the typed word.

**Popup (Dbx).** The package's popup cannot do the two modes: its members are internal, its list always draws the
selection and it takes the focus (probe, 2026-12-06). So the package's `CompletionProvider` stays unset and dbx has
its own: a `QueryEditor : TextArea` keeps the session (open, mode, items, selection, range) and handles the keys in
`OnKeyDown` before the editor and the window; a non-focusable `CompletionPopup` view on the window draws it — a gutter
column with the arrow on the selected row, the selection background only in committing mode, at most 10 rows with
scrolling. It sits below the caret row (above when there is no room), left-aligned with the start of the replaced range,
clamped to the window; the caret's screen position is the editor's public `Cursor.Position`. A click on an item inserts
it; the wheel scrolls; a click in the editor moves the caret and so closes or re-filters.
- After every change and caret move the session is recomputed: an open popup re-filters (keeping the selected item
  when it is still offered, else the first) or closes; a closed one opens in suggesting mode only after a typed
  character (not a paste, undo or Backspace) when automatic opening applies.

### Step 3. Schema loading

Names load when a connection tab opens; columns load per table or view, the first time a statement uses it.

**Model (Dbx.Core, `Schema/`, no Terminal.Gui).**
- `DbSchema`, immutable: the schemas; the tables and views (schema, name, kind); the routines (schema, name, kind,
  overloads collapsed to one name); the search path (PostgreSQL `current_schemas(false)`; SQL Server `schema_name()`
  then `dbo`, distinct); and whether the object cap was hit. Lookups are indexed, never a scan, because completion asks
  on every keystroke: the objects of a schema; a schema by name; an object by schema and name; a bare name resolved
  through the search path first, then any schema where the name is unique. Names match ignoring case, an exact-case
  match first.
- `SchemaColumn` (name, data type text, ordinal). Columns are not part of `DbSchema`; they are held by the column cache
  (below) and handed to completion through `ISchemaInfo`.

**Loading (Dbx.Core, `SchemaLoader`).**
- `LoadObjectsAsync(spec, token)`: one connection from the shared `ConnectionOpener` (so secrets stay cached), one
  query for the search path and one for schemas, tables, views and routines, then the connection is closed. System
  schemas are left out (PostgreSQL `pg_catalog`, `information_schema`, `pg_toast*`, `pg_temp_*`; SQL Server `sys`,
  `INFORMATION_SCHEMA` and `is_ms_shipped` objects). Reading stops at 50 000 objects, keeping what was read, and the
  result says so.
- `LoadColumnsAsync(spec, objects, token)`: the columns of the given tables and views in one query (the objects are
  passed as parameters, never spliced in), in ordinal order, grouped by object. An object that no longer exists has no
  columns in the result.
- Each load opens and closes its own connection (the providers pool them); the query tabs' sessions are never used.
  Commands time out after 120 s; cancellation is by the token. A provider error is a `DbxException` naming the
  connection, never with the connection string. A provider without a dialect loads nothing.

**Column cache (Dbx.Core, `SchemaColumns`, single-threaded).** Per connection tab, the state of each object: not
loaded, loading, loaded (with its columns) or failed. `Request(objects)` returns the objects that need a load (not
loaded); `Loaded(objects, columns)` and `Failed(objects)` record the outcome. A failed object is not requested again
until a refresh. The cache and a `DbSchema` together implement `ISchemaInfo`, the read-only view completion uses:
columns of an object are its list when loaded, else null.

**TUI (Dbx).**
- Opening a connection tab starts `LoadObjectsAsync` in the background. Results reach the UI thread through
  `IApplication.Invoke`, tagged with the connection tab and a load number; late or stale results are dropped. Closing
  the tab or quitting cancels its loads.
- Column loads: one at a time per connection tab. Requests that arrive while one runs are queued and sent together in
  the next query. When columns arrive, each editor of that connection tab recomputes its completion (see step 4).
- Failures are a message (`Schema of <tab>: <error>`), shown once per load; an exception that is not a `DbxException`
  shows only its type (`unexpected error: <type>`), because completion must never bring the window down. The editor
  keeps keyword completion. The object cap is a message too.
- **Refresh schema** (Alt+R; in the palette, not on the hints row) clears the names and the column cache, loads the
  names again, and reports `Schema of <tab>: N tables, M views` when done.
- Tests substitute an `ISchemaLoader` (alongside the query runner factory); the application's shares the
  `ConnectionOpener` with the query sessions.

### Step 4. Context-aware completion

**Tokens (Dbx.Core, `Language/SqlScanner`).** The scanner enumerates tokens with the grammar rules it already has:
words, quoted names (with their unquoted value), `.`, `,`, `(`, `)`, `;`, placeholders as opaque tokens, and other
punctuation; strings and comments are skipped. `StateAt` and the analysis below use the same enumeration.

**Statement and aliases (Dbx.Core, `Language/SqlStatement`).** No SQL parser:
- The statement around the caret is the text between the top-level `;` before and after it; on SQL Server a line that
  is only `GO` (optionally with a repeat count; `GO -- comment` is not one) also ends one. SQL Server texts often have no semicolons, so a span may hold several statements: when an
  alias is defined more than once, the definition nearest the caret (by the reference's start) wins.
- Table references are read after `FROM`, `JOIN`, `UPDATE`, `INTO`, and after commas in a `FROM` list at the same
  bracket depth: `name`, `schema.name`, each part a word or quoted name, with an optional `[AS] alias` (a keyword is never
  an alias). `(…) alias` and the names of a `WITH name AS (…)` are known names without columns.

**What is offered (`SqlCompletion`).** `Complete` takes an `ISchemaInfo?` (null: the step 2 behaviour) and returns
items with their kind (below). `ColumnsWanted` gives the objects of the statement whose columns are not loaded (the
references that resolve to a table or view of the schema; a name not in the schema never asks for a load), whatever the
lexical state at the caret.
- *Member*: the caret ends a word after `x.`, or is right after `x.`. When `x` is an alias or a table reference of the
  statement (resolved through the schema), its columns; else when `x` is a schema, its tables, views and routines; else
  nothing. A reference that defines `x` but does not resolve offers nothing (it does not fall back to a schema `x`). A
  three-part `a.b.` offers nothing. The popup opens by itself right after the `.`.
- *Table*: the previous token is `FROM`, `JOIN`, `UPDATE`, `INTO`, or a comma in a `FROM` list: the tables and views of
  the search path's schemas and the schema names. Here Ctrl+Space also offers them for an empty word.
- *Elsewhere in code*: the keywords, functions and types, and the columns of the statement's tables, its aliases, the
  tables and views of the search path, and the schema names.
- Items are filtered by the typed word, case ignored, and sorted together by the unquoted name in lower case, ordinally
  (`date_bucket` before `datediff`, `[order]` as `order`), then by the name, then by kind; the vocabulary alone sorts the
  same way. Inside a quoted name (`[`, `"`) nothing is offered. Schema names are quoted only after the filter, so a large
  schema costs one comparison per name and keystroke.
- Placeholders in code (`{{…}}`) are opaque tokens: a quote or `--` inside one starts no string or comment.
- *Quoting*: a schema name is inserted as stored, quoted with the dialect's `QuoteIdentifier` when it needs it: not a
  plain word (letter or `_`, then letters, digits, `_`), or a keyword of the dialect, or on PostgreSQL not all lower
  case. The typed word is matched against the unquoted name.

**When columns arrive.** The editor passes the objects to load to the window, which requests them; usually they arrive
while `FROM … JOIN …` is still being typed. When they arrive, an open popup refilters; a closed one opens by itself only
when the last change was a typed character whose result would open by itself (such as the `.` of `o.`) and the text and
caret have not changed since.

**Item kinds.** Each item has a kind, drawn as a symbol in a column after the selection arrow (`▸ ⊞ orders`), in the
theme's code colour: the role's colour of the window's scheme, as the editor's highlighting uses (the dialog scheme the
popup's rows use has no code colours). All symbols have East Asian width "N", so they are one column in every locale.

| Kind | Symbol | Colour role |
|---|---|---|
| table | ⊞ | `CodeType` |
| view | ◫ | `CodeType` |
| column | ▪ | `CodeIdentifier` |
| schema | ⌂ | `CodeIdentifier` |
| alias | ◦ | `CodeIdentifier` |
| keyword (and `now`, `true`, `false` after `{{^`) | ⋄ | `CodeKeyword` |
| built-in function | ƒ | `CodeFunctionName` |
| routine | ↦ | `CodeFunctionName` |
| type | ⊤ | `CodeType` |
| variable (`{{.`) | ∗ | `CodePreprocessor` |
| parameter (`{{@`) | ⊛ | `CodePreprocessor` |

A word in more than one vocabulary list is one item: keyword, else function, else type. Items of different kinds with
the same text (a column and a table both named `orders`) are separate items. The symbol keeps its colour on the
selected row.

## Projects

- `src/Dbx.Core`: config, edits, masking, secrets, templates, providers, sessions, execution, built-in queries. No
  Terminal.Gui.
- `src/Dbx`: the executable (`dbx`) and its TUI.
- `tests/Dbx.Core.Tests`, `tests/Dbx.Tests`.

### Threading

All UI state is UI-thread only. Database work (test, open, execute, fetch) runs on background tasks with a
cancellation token and posts results to the UI thread, tagged with the tab and the run they belong to; stale results are
dropped.

## Engineering rules

The rules in [cfgedit-design.md](cfgedit-design.md#engineering-rules-from-cmdrs-review-rounds) apply from the first
commit (error boundary, untouched data, display widths and graphemes, saving through `AtomicFile`, threading, TUI
dialogs, independent test oracles, mutation checks, nasty-input corpus, visible skips). In addition:

- Every expected failure is a `DbxException` (or `DbxConfigException`) with context and a message; callers never see
  a raw provider or IO exception for a user's input. Provider errors are shown with their message, never with the
  connection string.
- No secret value in any message, log, screen cell or file written by dbx.

## Testing

- Core logic has unit tests with independent oracles (exact expected text).
- Integration tests run against PostgreSQL and SQL Server in dedicated databases (`dbx_tests`, login `dbx_test`) on
  the hosts `postgres` and `sqlserver` (overridable with `DBX_TEST_PG_HOST` / `DBX_TEST_MSSQL_HOST`). The passwords are
  read from the files `POSTGRES_PASSWORD` and `SQLSERVER_PASSWORD` in `DBX_TEST_SECRETS_DIR` (default
  `%USERPROFILE%\secrets\dbx_tests` on Windows, `/srv/devshare/config/secrets/dbx_tests` on Linux), never stored in
  the repository. When unavailable, the tests are visible skips. `tools/dbx/create-test-databases.ps1` (PowerShell 7,
  Windows and Linux) creates the databases and logins and the password files; it is run once, by hand, with
  administrator credentials.
- TUI behaviour is tested with the fake driver; layout with the pty driver.
