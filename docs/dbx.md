# dbx

A terminal tool for exploring databases and running queries. It keeps named connections in a JSON config file, opens
each one as a tab, runs queries in query tabs (each with its own database session), and shows the results in a grid.
Queries are SQL templates, so a saved query can name schemas through the connection's variables and take parameters.
Passwords can come from AWS Secrets Manager; a password is never shown on screen.

Runs on Linux and Windows. Supports SQL Server (`Microsoft.Data.SqlClient`), PostgreSQL (`Npgsql`) and Oracle
(`Oracle.ManagedDataAccess.Client`). Built from this repository alongside cmdr; see the main [README](../README.md#install) for the .NET 10 SDK
and the Terminal.Gui submodule. Design: [dbx-design.md](dbx-design.md).

```sh
dotnet run --project src/Dbx
dotnet publish src/Dbx -c Release -r win-x64      # or linux-x64 → dbx(.exe)
```

`./publish.ps1` publishes dbx with the other tools (see the README).

## Usage

```sh
dbx                  # the default config file
dbx <config.json>    # another config file
dbx --version
```

The default config file is `%APPDATA%\dbx\dbx.json` on Windows and `~/.config/dbx/dbx.json` on Linux
(`$XDG_CONFIG_HOME/dbx/dbx.json` when set). It does not have to exist: dbx starts with no connections and creates the file
on the first change. With no connections in it, dbx opens the add connection dialog at startup (see
[Connections](#connections)). A config that does not load is reported with the offending member, and dbx exits with status 1;
fix it with `termex <path>`.

## Configuration

```json
{
  "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json",
  "secrets": { "aws": { "region": "ap-south-1" } },
  "connections": {
    "sk-dev": {
      "provider": "Npgsql",
      "connectionString": "Host=db;Database=sk;Username=${aws-secret:dev/db#username};Password=${aws-secret:dev/db#password}",
      "variables": { "schema": "sk" },
      "queries": {
        "Users by type": {
          "sql": "select * from {{.schema}}.{{users}} where {{type}} = {{@rowType}}",
          "parameters": { "rowType": { "type": "text", "default": "admin" } }
        }
      }
    }
  }
}
```

| Member | Meaning |
|---|---|
| `secrets.aws.region` | The AWS region of secrets given by name. Secrets given by ARN use the ARN's region. |
| `connections` | Connection name → connection. |
| `provider` | Required: `Microsoft.Data.SqlClient` (SQL Server), `Npgsql` (PostgreSQL) or `Oracle.ManagedDataAccess.Client` (Oracle), ignoring case. There is no default. |
| `connectionString` | Required: an ADO.NET connection string in the provider's syntax, with optional secret placeholders. |
| `variables` | Name → text: the values of `{{.name}}` in this connection's queries. |
| `queries` | Query name → `{ "sql", "parameters" }`. Queries belong to one connection. |
| `parameters` | Parameter name → `{ "type", "default", "nullable" }`; `type` is `text` (default), `int`, `decimal`, `bool`, `date` (`yyyy-MM-dd`) or `datetime` (`yyyy-MM-ddTHH:mm:ss`); `nullable` allows NULL. |

Comments and trailing commas are allowed. dbx edits the file itself when you add, change or remove connections and save
queries: it changes only what the edit touches, so comments and layout stay. F4 opens the file in cfgedit, which checks
it against dbx's schema and rules as you type.

### Oracle

Add an entry like this under `connections`. Replace the host, service and user with your own values.
The managed ODP.NET driver is included with dbx.

```json
"oracle-dev": {
  "provider": "Oracle.ManagedDataAccess.Client",
  "connectionString": "Data Source=oracle:1521/FREEPDB1;User Id=app"
}
```

Run one SQL statement at a time and omit the trailing semicolon. For example, try
`select sys_context('USERENV', 'CURRENT_SCHEMA') from dual`. For a PL/SQL block, keep the final
`end;` and omit the SQL*Plus slash. Template parameters such as `{{@amount}}` bind by name.

The browser and completion use Oracle 12c or later dictionary views. They include the current schema
and accessible objects in non-system schemas. Table details include columns, indexes, primary keys and
unique constraints. Built-in queries cover objects owned by the connected user. Enter table names as
stored, usually in upper case. Table sizes count table segments, including partitions, excluding indexes and LOBs.

### Secrets

`${aws-secret:<name or ARN>[#json-key]}` in a connection string value is replaced when the connection opens: the whole
secret, or the string field `json-key` of a JSON secret. `$${` writes a literal `${`. All placeholders of one connection
string must name the same secret (so the user name and the password come from the same version). Credentials come from
the AWS SDK's default chain (environment, `~/.aws` profile, EC2 instance role). When a login fails after a rotation, the
secret is read again and the connection retried once. The syntax and rules are those of SheetKraft.

A password written as plain text is allowed, with a warning: the connections list marks it with ⚠, cfgedit shows a
warning, and the connection dialog asks before saving one.

A connection can also be saved without its password; dbx then asks for it each time the connection opens. Whether a
password is needed is read from the connection string, not found out by trying to connect:

- SQL Server: a `User ID` with SQL authentication (no `Integrated Security`, `Authentication` absent or `SqlPassword`),
  or `Authentication=ActiveDirectoryPassword` or `ActiveDirectoryServicePrincipal`, and no password in the string.
- PostgreSQL: no password in the string, no `SSL Certificate`, no `PGPASSWORD`, and no matching line in the pgpass
  file (the `Passfile` keyword, else `PGPASSFILE`, else `~/.pgpass` or `%APPDATA%\postgresql\pgpass.conf`). A server that
  needs no password (trust or peer authentication, Kerberos) cannot be told from the string: leave the prompt empty and
  press Enter to connect without one.
- Oracle prompts for a named `User Id` when `Password` is missing or empty. External authentication
  with `User Id=/` skips the prompt.

### SQL templates

Query text, saved or typed, is a template (the syntax of CodeKraft's `sqla`). Text without `{{` runs as written.

| Form | Becomes |
|---|---|
| `{{name}}` | `name` quoted as an identifier: `[name]` on SQL Server, `"name"` on PostgreSQL and Oracle |
| `{{.key}}` | the connection variable `key`, quoted as an identifier |
| `{{#text}}`, `{{.#key}}` | a quoted text value (`N'…'` on SQL Server) |
| `{{.^key}}` | the variable, unquoted |
| `{{^now}}`, `{{^true}}`, `{{^false}}` | the current UTC time and boolean literals of the server |
| `{{@p}}` | a parameter, asked for before the run |
| `%{{@p}}`, `{{@p}}%`, `%{{@p}}%` | a LIKE pattern: the value is escaped and the `%` added to it |
| `\{{` | a literal `{{` |

## The window

```
 sk-dev* ▾ ┃ Tables and views* │ Query 1 │ Users by type │   ← the connection, then its tabs
──────────────────────────────────────────────────────────
 select * from {{.schema}}.{{users}}                          ← the editor
 Result 1 │ Result 2 │ Messages ──── 12 rows · 0.04 s
 …                                                            ← the results
```

The top row shows the selected connection on the left (`*` when one of its queries is modified) and its tabs to the
right of the `┃`. A click on the connection opens a searchable menu of the open connections (`●` marks the selected one) and
**Open connection… ^O**; Ctrl+Shift+[ / Ctrl+Shift+] switch connections from the keyboard, and Ctrl+[ / Ctrl+] the
tabs. Click a tab to select it. The selected tab has a yellow background and the others are muted.

Middle-click a built-in or query tab to close it. Right-click to open its menu without selecting it. **Close** closes that tab.
**Close others** keeps only that tab. **Close all** closes every tab in the current connection and leaves
the connection open. If any affected queries are running or have unsaved edits, dbx asks once before closing
any tabs. Click outside the menu, click **X** or press **Esc** to dismiss it without changing the selection.

| Key | Action |
|---|---|
| Alt+D | Open the connection selector menu. |
| F10 | Open the context menu (query editor); in the catalog the table statement menu, in the table designer the column menu |
| Ctrl+O | Connections: open, add, edit, remove, test |
| Ctrl+N | New query tab |
| Alt+T | Open a built-in tab, a saved query or a built-in query of the connection |
| F5 | Run the selection, or the whole text |
| F12 | Show the definition of the table or view at the cursor |
| Shift+F5 | Cancel the running query |
| Ctrl+K | Comment or uncomment the selected lines (the caret's line without a selection) with `--` |
| Ctrl+F, F3, Shift+F3 | Find in the query text, then the next and previous match. The bar is above the hints row; Esc closes the completion list, then the bar |
| Ctrl+S | Save the query (a new or built-in one asks for a name) |
| Alt+S | Save as… |
| Ctrl+F4 | Close the tab |
| Ctrl+Shift+F4 | Close the connection |
| Alt+TgUp / Alt+TgDn | Previous / next tab (Ctrl+[ / Ctrl+] also work) |
| Alt+1 … Alt+9 | Select tab 1 … 9 of the connection (the number the Sessions tab shows) |
| Alt+PgUp / Alt+PgDn | Previous / next connection (Ctrl+Shift+PgUp / Ctrl+Shift+PgDn and Ctrl+Shift+[ / Ctrl+Shift+] also work) |
| Tab / Shift+Tab | Move between the editor, results, Messages and Definitions |
| F6 | Switch between the editor and the results |
| F4 | Edit the config file in cfgedit |
| Ctrl+P | Open the command palette near the current selection. Click outside, click X or press Esc to close it. |
| Ctrl+Q | Quit (asks when queries are modified or running) |

The tab keys need a terminal that sends them distinctly: Ctrl+[ and Ctrl+Shift+[ need a terminal with the kitty keyboard
protocol, or Windows. A legacy terminal sends Ctrl+[ as the Escape key, which never switches tabs, and sends Ctrl+] and
Ctrl+Shift+] as the same key, so there Ctrl+] moves to the next query tab and Ctrl+Shift+[ is not available.
[Kitty’s default bindings](https://sw.kovidgoyal.net/kitty/conf/) intercept Ctrl+Shift+[ / Ctrl+Shift+] and Ctrl+Shift+PgUp / Ctrl+Shift+PgDn.
Use Alt+PgUp / Alt+PgDn or Alt+D to switch connections.

**Definitions.** Press F12 on a table or view name in the SQL editor, or right-click the name and choose
**Show definition**. Its columns open in the Definitions tab below. The menu uses the name you clicked
and leaves your caret and selection in place. Quoted names and schema-qualified names work. A bare name follows
the same search path as completion. You can use F12 before running any SQL.

Each query keeps its own list in lookup order. F12 on an existing entry returns to it. Running the query keeps
the list. F6 moves focus into the displayed pane. In Definitions, use the same controls as in Tables and views
to expand and fold sections, search with Ctrl+F and copy a line with Ctrl+C. Right-click a table or press Alt+S
to generate SQL. Alt+R refreshes the expanded definitions while the pane has focus.

Tab cycles through the editor, the last selected result set, Messages and Definitions, skipping missing tabs.
Shift+Tab goes the other way. Before a run or lookup, Tab visits the empty results pane.

In the results: arrows, PgUp/PgDn, Home/End and Ctrl+Home/Ctrl+End move the selected cell; Enter shows the whole value;
Ctrl+C copies it (through the terminal, OSC 52); Alt+Left/Alt+Right switch between result sets, Messages and Definitions. NULL is
shown as `NULL` in a dim style. At most 10 000 rows of a result set are kept; the status then says how many there were.
Every second row is striped, and the selected cell's whole row has a background of its own, a shade toward the selected
cell's blue.

Columns can be frozen, so that they stay on screen while the others scroll: a left click on the separator between two
columns, on the header or on any row, freezes every column to its left, including those scrolled out of view. The last
frozen column is followed by a heavy separator (`┃`); a click on it unfreezes, and a click on a separator among the frozen
columns freezes fewer. Alt+F freezes the columns up to and including the cursor's column, and on the same column again
unfreezes. The cursor does not move.

Columns can be selected in a result set (for the search below): Ctrl+Space selects or clears the cursor's column, and
Ctrl+A selects every column, or clears the selection when all are selected. A left click on a column's header does the
same for that column, and a click on the header above the row numbers does it for all of them; the cursor does not
move. Column names are gold. Selected headers use the cursor's blue background. The row-number header
also turns blue when every column is selected.
With no column selected, the search covers every column.

Ctrl+F opens the search bar above the hints row, with its field focused. Its text is matched against the whole value of
each cell of the scope (the selected columns, or all of them), and NULL never matches. The matches on the screen are
highlighted as the text is typed: in cyan, and a matching cell under the cursor in bright yellow. Enter, Tab and Shift+Tab go
back to the results and find the next match, F3 finds the next one and Shift+F3 the previous one, both in the bar and in
the results; a match that is off the screen is shown in the middle of the rows. The search goes from the cursor in row order
and wraps at the end with "Search wrapped" (and says "No matches" when there is none). Esc in the bar clears its text
and then closes it; Esc in the results closes it too. Closing keeps the query: F3 and Shift+F3 with the bar closed
reopen it with the last query, without focusing it. The search stays open when the result set or the query tab
changes, and then covers the grid shown; on Messages it does nothing.

Each query tab has its own session: temp tables, `SET` options and transactions belong to the tab, and closing the tab
ends the session (an open transaction is rolled back). Errors appear in Messages with the editor line they refer to.
(PostgreSQL reports positions within a statement, so in a text with several statements the line can be too small.)

### Connections

The connections dialog lists name, provider and the connection string with passwords as `********`. Enter opens the
selected connection (it is tested first; a failure stays in the dialog), Ctrl+T tests it, Ctrl+; or Ctrl+N adds one, F2 or Ctrl+R edits, Del
removes (with its saved queries), Esc closes. In the edit dialog the connection string is shown masked; leaving
`********` keeps the stored password. The Password field sets a new password, or, as a secret reference, a placeholder
(`dev/db#password` becomes `${aws-secret:dev/db#password}`). `^T Test` tries the connection without saving; Ctrl+T does the
same from any field. The Provider is a drop-down: Down or a click opens the list of providers, and Enter, Tab or a
click picks one.

With the password typed (not a secret reference), **Save password** says whether it goes into the file. It starts
checked when the connection already stores a password, unchecked otherwise. Unchecked, OK takes every password out of
the stored string (a typed one is still used by `^T Test`, and to open a connection just added at startup), and dbx asks
for the password when the connection opens or is tested: the **Password** window names the connection and its login;
Enter connects, Esc cancels. While the connections dialog stays open, a password typed there (in the prompt, or in an
add or edit that does not save it) is not asked for again until the connection string changes or a connection attempt
with it fails. Each new tab opened later asks again; the password is kept in memory only, for the tab.

A password written in the connection string is moved to the Password field when the string is pasted into it, or when
the field loses the focus: every `Password=` or `PWD=` pair (the provider's password keywords) is taken out of the string,
and the value of the last one becomes the password. A placeholder such as `${aws-secret:dev/db#password}` moves as a secret
reference. On OK the password is written back under the keyword it came with. Typing does not move it.

When the configuration has no connections at startup, the edit dialog for a new connection opens first. A connection that
is saved and connects opens at once. If it does not connect, the connections dialog opens with the new connection selected
and the result of the attempt in its status row. Cancelling the dialog leaves dbx with no connection open.

### Queries

Alt+T lists the connection's built-in tabs first (marked `tab`, see [Tables and views](#tables-and-views), [Accounts](#accounts) and [Sessions](#sessions)), then its saved
queries and the provider's built-in ones (tables, views, columns and indexes of a table, routines, sizes or row counts).
Type to filter; Enter opens the entry in a new tab, or selects its tab when it is open; F2 or Ctrl+R renames and Del
removes a saved query. A query with `{{@p}}` parameters asks for their values before each run, prefilled with the last
value used in the tab or the declared default.

### Tables and views

The **Tables and views** tab (Alt+T, first entry) lists the tables and views of the connection's database and shows each
one's details in place. It works on every provider; SQL Server and PostgreSQL show the most. A connection
opens on this tab, alone and selected, when its provider offers it; otherwise it opens with `Query 1`. Ctrl+N adds a query tab.

Press Ctrl+; or choose **Create table…** from the command palette to open a table designer tab. Enter the exact table
name and optional schema, then edit the column grid (name, type, nullability, key and default). Press Enter from the table name to start entering columns. Type to replace a cell or press F2 to edit it.
Enter commits and moves down, Tab moves across and Esc cancels the edit. Shift+arrows selects a block.
Alt+; inserts a row, Alt+Shift+; inserts above, Alt+Del removes rows, and Alt+Up / Alt+Down moves a row. Space
toggles nullability or primary key membership. Key positions such as `PK 1` order a composite key; key columns are
not null, and setting a column nullable removes it from the key. Ctrl+Space offers type suggestions, including matches
from loaded tables (including on Oracle), other draft columns and provider types. F8 / Shift+F8 visit problems.
Right-click or press F10 for the column menu. After pasting a list of names, choose **Fill missing types…**
from Ctrl+P to review matching definitions in loaded tables and repeated suffixes in the draft. This leaves
explicit types and ambiguous matches alone.

F6 previews SQL, Ctrl+Enter opens it in a query tab for editing and execution, and F5 reviews the SQL and connection
before creating the table directly. A successful direct creation refreshes the catalog. Ctrl+Z / Ctrl+Y undo and redo.
Closing a modified draft asks before discarding it.

Select cells to copy or cut with Ctrl+C / Ctrl+X; Ctrl+V pastes tabular data at the top left of the selected cells and leaves the block selected, and Delete clears
selected cells. Choose **Paste sample** from Ctrl+P (Ctrl+Shift+V if the terminal passes it through) to infer columns. Choose whether the first row contains
headings, review the inferred types and evidence, and confirm before replacing existing definitions. Samples cannot
establish all database constraints or guarantee types for unseen values; review the result. Ctrl+S exports the draft
as UTF-8 CSV with headers `Schema,Table,Name,Type,Nulls,Key,Default`, one row per column. Existing files require
overwrite confirmation.

From a table's statement menu, **New table from this table…** copies column definitions and primary key order. Rows,
identity and generated expressions, indexes, non-primary constraints, collations and other table options are omitted;
unsupported defaults are omitted and unknown nullability becomes nullable. **New table from result** creates a draft
from result column names and provider types, without copying rows. Press Ctrl+; in the results grid to open it. The key needs a
terminal with the kitty keyboard protocol; use the command palette in others.

```
 Filter: ord▏                                                        37 of 412
 ▸ ⊞ sales.customers                                              ~12 004 rows
 ▾ ⊞ sales.orders                                              ~1 204 331 rows
     MS_Description  One row per customer order
   ▾ Columns (12)
      pk  name         type     null  default    metadata
      1↑  id           bigint                    MS_Description=Order number
   ▸ Indexes (3)
   ▸ Keys (2)
 ▸ ◫ sales.v_open_orders      MS_Description: "…all open orders…"
```

- **Objects.** ⊞ is a table (also a partitioned or foreign table), ◫ a view (also a materialized view). The row count is the
  database's estimate (PostgreSQL `reltuples` after ANALYZE, SQL Server's partition counts).
- **Details** load when an object is first expanded: its metadata, then **Columns** (type, nullability, default,
  identity / generated / computed, a collation that differs from the default, metadata), **Indexes** (kind, unique,
  primary, columns with their order, included columns, filter, disabled), **Keys** (primary key, unique constraints,
  foreign keys in both directions — `← FK` is another table's key that references this one — and checks) and, for a view,
  its **Definition**. A section the provider cannot give says `not available from this provider`.
- **Metadata** is shown as stored. SQL Server: the extended properties (such as `MS_Description`). PostgreSQL: the
  comment; a comment that is one JSON object is shown as its members, one key each.
- **Filter.** The field above the list. Every word typed must appear in the schema, the name, `schema.name` or a metadata
  value. An object found through its metadata shows the matching value after its name.
- **Column search** (SQL Server and PostgreSQL): Alt+C switches the field to `Columns:` — the database is searched for
  columns whose name or metadata contains the text, and the list shows the tables and views that have one, with the
  matching columns. Alt+C again goes back to the filter.
- **Search.** Ctrl+F opens a search bar at the bottom of the tab (case, whole word and regex options); F3 and Shift+F3 go to
  the next and previous match. It searches what is loaded: the names, and the details of the objects that were expanded,
  folded parts included. Esc clears the search, then closes the bar.
- **Statements.** Right-click a table or any of its expanded lines to open the same searchable menu as F10.
  Select comes first, followed by Insert, Update and Delete. On a view, F10 opens its select directly and
  right-click does nothing. Each choice opens SQL in a new query tab after the selected tab. You decide when
  to run it. The select is aliased, every column, with a
  commented `where` and `order by` on the primary key. The insert leaves out the generated columns. The update and the
  delete filter on the primary key. Each value is a `null` placeholder, so an unedited update or delete changes no row; a
  table without a primary key gets `1 = 0` in its place. If the object's details are not loaded yet, the selected command loads them
  first and the statement opens when they arrive.
- **Drop and recreate.** For ordinary PostgreSQL and SQL Server tables, F10 also offers a paired script for the
  table, its primary key if present, and each standalone index. If details are still unloaded, choose **Drop and
  recreate index…** to load them and search the index names. Constraint-owned indexes are recreated with their
  constraints. The table script includes columns, constraints and indexes. **Running it deletes all rows.** It
  omits triggers, grants and storage options. Review dependencies first, since references from other tables can
  block a drop and dbx leaves them in place.

| Key | Action |
|---|---|
| Ctrl+; | Open the table designer. |
| Down / Tab | From the filter to the list (Up on the first line, or Tab, goes back; typing in the list goes to the filter) |
| Right / Left | Expand / collapse; Left on a line inside goes to its object or section |
| Shift+Right | Expand the object with all its sections |
| Enter | Expand or collapse; on a row, show its values in full |
| Ctrl+C | Copy the line (a row's values separated by tabs) |
| Ctrl+Left / Ctrl+Right | Scroll wide lines sideways (Shift+wheel too) |
| Ctrl+F, F3, Shift+F3 | Search, next, previous |
| Alt+C | Column search on / off |
| Alt+R | Load the list again (expanded objects load their details again) |
| F10 | Open the table statement menu (CRUD and supported DDL) or generate a select for a view |
| Esc | In the filter: clear it |

### Accounts

Open **Alt+T** and type `users` to find the account tab for the selected connection. **Ctrl+F** filters the
list. Move through the rows to see details, press **Enter** for actions on the selected row, **Ctrl+;** to
create an account or **Alt+R** to reload. The database determines which accounts you can see and change.

Changes use a separate connection with your current credentials. Check the account and action before
choosing **Yes**. **No** is the default. Passwords are entered twice in masked fields and never put in a
query tab. If you change a password used by a saved connection, update the connection or its secret
separately before reconnecting.

#### SQL Server — Logins and users

Select a server login to see its default database, server roles and matching database users. You can
create a SQL login, change its password, enable or disable it, set its default database and edit server
role membership. To map a login, select **Create database user** on the login, choose a database and
enter a user name. Select a database user to remap it to a different login or change its database roles.
A missing mapping can mean the login is hidden from your account. Inaccessible databases are marked.

#### PostgreSQL — Roles and users

Ctrl+; creates a role with a password and LOGIN or a group role with NOLOGIN. Enter lets you switch
LOGIN on or off, change a password, grant or revoke membership and edit direct CONNECT grants for a
database. A role can retain effective CONNECT after a direct grant is revoked, for example through PUBLIC
or an inherited role. LOGIN and the server's authentication rules still apply.

#### Oracle — Users and roles

The tab shows the current container, account status, direct roles and system privileges. With access
to the DBA catalog you can create users and roles, change passwords, lock or unlock accounts and manage
role grants and CREATE SESSION. A new user needs CREATE SESSION to sign in. Enter names in the exact case
you want Oracle to store. With limited dictionary access the tab shows your own account and its grants.

### Transaction logs

The **Transaction logs** tab (Alt+T, SQL Server only) lists the server's databases with the size of their transaction
logs, the largest first, and truncates the ones you choose. System databases are left out.

```
 Filter:
       │ Database │ Recovery    │ Log size │    Used │ Log backups │ Waiting for │ Status
 1 ☑   │ sales    │ FULL        │  48.2 GB │  1.0 GB │ in use      │ LOG_BACKUP  │
 2 ☐   │ hr       │ SIMPLE      │   6.0 GB │ 12.0 MB │ -           │             │
 3     │ archive  │ BULK_LOGGED │   1.0 GB │  5.0 MB │ none        │             │ read-only
```

- **What happens.** Del asks, then takes one database at a time: a checkpoint, and a shrink of its log files as far as
  they go. A log grows again when the database needs it.
- **Log backups.** `in use` means that SQL Server keeps the log until it is backed up. Truncating such a log sets the
  recovery model to SIMPLE and back. **This ends the chain of log backups: there is no point-in-time restore from then
  until the next full or differential backup.** The question names these databases. With `none`, or in SIMPLE, nothing is
  lost and the recovery model is not touched. `unknown` is treated as `in use`.
- **Results.** When the run ends, a dialog titled Truncation results lists each database with its result and the
  summary. If the tab is not shown then, the dialog waits until you show the tab again, and a message says the run
  finished. The list keeps no results, except for a recovery model that could not be set back: its Status shows the
  statement to run until a load shows the earlier model again.
- **The recovery model is always set back**, also after an error or when you close the tab. If the server does not allow it,
  dbx shows the `ALTER DATABASE` statement to run. Ending the dbx process during a truncation can leave the database in SIMPLE.
- **Waiting for** is what SQL Server last reported to hold the log, such as `ACTIVE_TRANSACTION` or `REPLICATION`. While
  something holds it, the log may not get smaller. The result then says what. dbx ends no transaction.
- **Not possible** for a database that is offline, read-only, a snapshot, in an availability group or mirrored, or in which
  you are not `db_owner`. Its Status says why and it cannot be marked. Azure SQL Database is not supported.

| Key | Action |
|---|---|
| Space | Mark or unmark the database (also a double click on its box) |
| Ctrl+A | Mark all shown, or clear them when all are marked |
| Del | Truncate the marked databases, or the one at the cursor when none is marked |
| Shift+F5 | Stop after the current database |
| Ctrl+F, or typing | Filter by name. Marked databases that the filter hides stay marked |
| Enter | Show everything about the database and its status |
| Ctrl+C | Copy the cell |
| Alt+R | Load the list again |

### Sessions

The **Sessions** tab (Alt+T, after Tables and views) lists the sessions on the connection's server: what each one runs,
how long, what it waits for and which session blocks it. It is offered for PostgreSQL and SQL Server connections. It
reloads every 5 seconds while it is shown, and it is read-only except for stopping a session.

```
 Database: All databases          ▾  Search query:
  Session    │ Database  │ User     │ Host         │ State  │ Wait             │ Blocked by │ Running for │ Query
1 13075 [#2] │ dbx_tests │ dbx_test │ 10.89.0.5/32 │ active │ Timeout: PgSleep │            │ 00:16       │ select pg_sleep(60)
1 of 1 sessions · updated 01:09:56 · Other users' queries are hidden: pg_read_all_stats is needed.
```

- **Rows.** Longest running first; idle sessions last. Running for is the time on the server's clock (`d.hh:mm:ss`,
  `hh:mm:ss` or `mm:ss`); Started is when the current (or last) query started and Connected when the session
  connected, both in local time; the Query column shows the query text, cut to one line (Enter shows all of it).
- **Tab number.** When a query of this session runs in one of dbx's query tabs, the Session column adds the tab's
  number, dimmed: `[#2]` is the second tab of this connection (Alt+2 selects it), `[alpha #1]` the first tab of another
  connection to the same server. dbx's own sessions show nothing.
- **Database box and search.** The box lists the databases of the sessions; choose one to show its sessions only (the
  Database column is then hidden). The search field keeps the sessions whose query text has every typed word, ignoring
  case. Down in the search field goes to the list, and Up on the list's first row back to the search field.
- **Focus.** The current cell is blue while the list has the focus, grey otherwise (the query results do the same).
- **Visibility.** The status row says what the login may see. Without `VIEW SERVER STATE`, SQL Server shows a login only
  the session that asks, which is dbx's own and is left out, so the list is empty, even for the login's other sessions;
  without `pg_read_all_stats` (PostgreSQL) other users' queries are hidden. Grant the permission to see every session.
- **Stop.** On PostgreSQL, Ctrl+C opens a searchable menu offering **Cancel query** (the default) or **Kill session**. On SQL Server it asks to
  confirm the kill (Kill is the default). A refusal by the server is shown in the status row; the list refreshes after
  a stop. dbx's own loader session is never listed.
- **Go to tab.** Ctrl+G opens the query tab that runs the selected session, on the same server only. A session of another
  server is not one of dbx's tabs.
- **Keys.** Ctrl+C stop; Ctrl+Y searchable copy menu (query text, cell, row, session id); Ctrl+G go to tab; Enter show the query (with SQL highlighting);
  Alt+P pause or resume the refresh; Alt+R refresh now. Tab goes round the box, the search field and the list.

| Key | Action |
|---|---|
| Ctrl+C | Stop the selected session (PostgreSQL: cancel the query or kill; SQL Server: kill, after a confirmation) |
| Ctrl+Y | Copy the query text, the cell, the row or the session id |
| Ctrl+G | Go to the query tab that runs the session |
| Enter | Show the query in full |
| Alt+P | Pause or resume the refresh |
| Alt+R | Refresh now |
| Tab / Shift+Tab | Next / previous: the box, the search field, the list |

