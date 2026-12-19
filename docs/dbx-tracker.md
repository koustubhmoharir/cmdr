# dbx implementation tracker

Remaining work for [dbx-design.md](dbx-design.md). **When an item is done, tick it and name the commit.** Work proceeds in
milestone order; each milestone ends with a commit (prefix `dbx:`, or `core:` for shared code). M1 and M2 are
independent; M3 needs both, because the config check reports malformed templates and secret placeholders.

## M0. Scaffolding

- [x] `src/Dbx.Core`, `src/Dbx` (exe `dbx`), `tests/Dbx.Core.Tests`, `tests/Dbx.Tests`; added to `Cmdr.slnx`; Terminal.Gui
      reference with `TerminalGuiBuildProperties`; `dbx --version`; `publish.ps1` and README mention dbx. (`dbx: scaffolding`)

## M1. SQL templates (Dbx.Core)

- [x] Port of `sqla` `SqlTemplate` and the SQL Server / PostgreSQL / Oracle dialects, with the Go tests' expected outputs.
- [x] Variables for `{{.key}}` (missing is an error, unused is reported, not an error); parameter values with LIKE patterns.

## M2. Secrets (Dbx.Core)

- [x] Port of SheetKraft's aws-secret placeholders and connection string resolver, with its tests.

## M3. Configuration (Dbx.Core)

- [x] Config model and loader: default path, optional path, JSONC, problems with JSON pointers (`DbxConfigException`).
- [x] `schemas/dbx-config.schema.json` and the schema agreement test.
- [x] `DbxConfigCheck : IConfigCheck`, including the plain-text password warning.
- [x] Connection string masking.
- [x] Edits through `Cfgedit.Core`: add / change / rename / remove connection, save / rename / remove query; disk-change
      handling.

## M4. Providers and connections (Dbx.Core)

- [x] Provider registry (SqlClient, Npgsql): factory, password keywords, login-failure test, dialect.
- [x] Test and open with cancellation and the login retry.
- [x] Test databases script (`tools/dbx`) and integration tests.

## M5. TUI shell (Dbx)

- [x] Main window: connection tab row, query tab row, editor and results panes, hints, palette, F4 edit config.
- [x] Connections dialog: masked list, add, edit, remove, test, open.

## M6. Execution

- [x] One session per query tab; run selection or all; cancel; result sets; messages; row cap; value display.

## M7. Saved and built-in queries

- [x] Built-in queries per dialect; saved queries per connection; parameters dialog; save / save as.

## M8. Highlighting and completion

See [Highlighting and completion](dbx-design.md#highlighting-and-completion).

- [x] Step 1: `SqlVocabulary` per dialect (Dbx.Core); SQL Server and PostgreSQL xshd grammars with placeholders; the
      editor of each query tab highlighted by its provider; grammar tests; pty check. (`dbx: SQL syntax highlighting`)
- [x] Step 2: keyword, function, type and template (variables, parameters) completion: Ctrl+Space and automatic opening,
      committing and suggesting modes (Space inserts only when committing), keys, hints and
      palette. (`dbx: completion in the query editor`)
- [x] Step 3: names (schemas, tables, views, routines, search path) loaded in the background when a connection tab opens;
      columns loaded lazily per table or view, batched, one load at a time per tab; Refresh schema (Alt+R); cancellation on
      close and quit; messages for failures and the object cap; integration tests on both servers.
- [x] Step 4: scanner tokens, statement spans and table references (aliases, subqueries, CTEs), member / table / general
      contexts, identifier quoting, item kinds drawn as symbols in the theme's code colours, popup opening when columns
      arrive; pty check.

## M9. Result grid

- [x] Cursor row background across the line (`CursorRow`); frozen columns by a click on a separator or Alt+F; pty check.

## M10. Built-in tabs: Tables and views

See [Built-in tabs](dbx-design.md#built-in-tabs).

- [x] Step 1: `WorkspaceTab` / `BuiltInTab` in the workspace; `BuiltInTabs` registry; Open list entries (tabs first, `tab`
      marker); window hosting with a stub view; `CommandState.BuiltIn`; merged hints and palette.
- [x] Step 2: probe `GetSchema` collections and their columns on SqlClient and Npgsql; several result sets with parameters
      in one round trip on both.
- [x] Step 3: `IObjectCatalog`, `GenericCatalog` (unit tests on faked collections, integration tests on both servers).
- [x] Step 4: dedicated SQL Server and PostgreSQL catalogs (sqla queries ported; foreign keys, checks, view definitions,
      metadata, row estimates); generic / dedicated agreement test.
- [x] Step 5: `CatalogOutline` model and the outline view: filter, folding, batched lazy loads, sideways scroll, value
      viewer, copy; pty check.
- [x] Step 6: search in the outline (Ctrl+F, F3, Shift+F3) with the shared search bar.
- [x] Step 7: column search on the server (Alt+C), dedicated catalogs only.
- [x] Step 8: `dbx.md` user guide.

## M11. Activity (sessions of the server)

See [Sessions](dbx-design.md#the-sessions-tab) and the [user guide](dbx.md#sessions).

- [x] Step 1: `ActivityLoader` in Dbx.Core for PostgreSQL and SQL Server, the ordering and filters, stops with refusals as
      outcomes, `QuerySession.ServerSessionId` (commit 980aef9).
- [x] Step 2: same-server check (`ActivityServers`) and the tab lookup of the window; `IQueryRunner.ServerSessionId`
      (pending commit).
- [x] Step 3: the Activity tab: grid, database box, search, 5 s refresh, pause, stop menu and confirmation, go to the query
      tab, copy, full query, palette and hints; unit tests; pty check on PostgreSQL and SQL Server.
- [x] Step 4: `dbx.md` user guide and `dbx-design.md` section.
- [ ] Not yet: SQL Server lists no sessions without `VIEW SERVER STATE` (see the follow-up below).

## Follow-ups found on the way

- [ ] Completion: names in other databases (`db.schema.`), and completion inside a quoted name being typed (`[ord`, `"Ord`).
- [ ] Windows: check the completion symbols (⊞ ◫ ▪ ⌂ ◦ ⋄ ƒ ↦ ⊤ ∗ ⊛ ▸) in Windows Terminal with Cascadia Mono and Consolas.

- [ ] Register `DbxConfigCheck` in the standalone cfgedit executable (it would pull Dbx.Core's provider and AWS packages
      into cfgedit; decide whether to split the check into a lighter assembly first).
- [ ] Config check: placeholders only in values of keywords the provider types as text (checked today when opening).
- [ ] PostgreSQL error lines in multi-statement texts (Npgsql reports positions within the failing statement).
- [x] Oracle via managed ODP.NET, including named binds, built-in queries, catalog browsing and editor completion.
- [ ] Next features: object explorer, GO batch splitting, transactions UI, grid editing, export, more providers (MySQL, SQLite, ODBC), `envScript`.
