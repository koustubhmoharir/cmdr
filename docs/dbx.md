# dbx

A terminal tool for exploring databases and running queries. It keeps named connections in a JSON config file, opens
each one as a tab, runs queries in query tabs (each with its own database session), and shows the results in a grid.
Queries are SQL templates, so a saved query can name schemas through the connection's variables and take parameters.
Passwords can come from AWS Secrets Manager; a password is never shown on screen.

Runs on Linux and Windows. Supports SQL Server (`Microsoft.Data.SqlClient`) and PostgreSQL (`Npgsql`); more providers
will follow. Built from this repository alongside cmdr; see the main [README](../README.md#install) for the .NET 10 SDK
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
fix it with `cfgedit <path>`.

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
| `provider` | Required: `Microsoft.Data.SqlClient` (SQL Server) or `Npgsql` (PostgreSQL), ignoring case. There is no default. |
| `connectionString` | Required: an ADO.NET connection string in the provider's syntax, with optional secret placeholders. |
| `variables` | Name → text: the values of `{{.name}}` in this connection's queries. |
| `queries` | Query name → `{ "sql", "parameters" }`. Queries belong to one connection. |
| `parameters` | Parameter name → `{ "type", "default", "nullable" }`; `type` is `text` (default), `int`, `decimal`, `bool`, `date` (`yyyy-MM-dd`) or `datetime` (`yyyy-MM-ddTHH:mm:ss`); `nullable` allows NULL. |

Comments and trailing commas are allowed. dbx edits the file itself when you add, change or remove connections and save
queries: it changes only what the edit touches, so comments and layout stay. F4 opens the file in cfgedit, which checks
it against dbx's schema and rules as you type.

### Secrets

`${aws-secret:<name or ARN>[#json-key]}` in a connection string value is replaced when the connection opens: the whole
secret, or the string field `json-key` of a JSON secret. `$${` writes a literal `${`. All placeholders of one connection
string must name the same secret (so the user name and the password come from the same version). Credentials come from
the AWS SDK's default chain (environment, `~/.aws` profile, EC2 instance role). When a login fails after a rotation, the
secret is read again and the connection retried once. The syntax and rules are those of SheetKraft.

A password written as plain text is allowed, with a warning: the connections list marks it with ⚠, cfgedit shows a
warning, and the connection dialog asks before saving one.

### SQL templates

Query text, saved or typed, is a template (the syntax of CodeKraft's `sqla`). Text without `{{` runs as written.

| Form | Becomes |
|---|---|
| `{{name}}` | `name` quoted as an identifier: `[name]` on SQL Server, `"name"` on PostgreSQL |
| `{{.key}}` | the connection variable `key`, quoted as an identifier |
| `{{#text}}`, `{{.#key}}` | a quoted text value (`N'…'` on SQL Server) |
| `{{.^key}}` | the variable, unquoted |
| `{{^now}}`, `{{^true}}`, `{{^false}}` | the current UTC time and boolean literals of the server |
| `{{@p}}` | a parameter, asked for before the run |
| `%{{@p}}`, `{{@p}}%`, `%{{@p}}%` | a LIKE pattern: the value is escaped and the `%` added to it |
| `\{{` | a literal `{{` |

## The window

```
 sk-dev* │ mssql │                              ← connections (Ctrl+Shift+[ / Ctrl+Shift+])
 Query 1* │ Tables │ Users by type │            ← query tabs of the selected connection (Ctrl+[ / Ctrl+])
 select * from {{.schema}}.{{users}}            ← the editor
 Result 1 │ Result 2 │ Messages ──── 12 rows · 0.04 s
 …                                              ← the results
```

| Key | Action |
|---|---|
| Ctrl+O | Connections: open, add, edit, remove, test |
| Ctrl+N | New query tab |
| Ctrl+P | Open a saved or built-in query of the connection |
| F5 | Run the selection, or the whole text |
| Shift+F5 | Cancel the running query |
| Ctrl+S | Save the query (a new or built-in one asks for a name) |
| Alt+S | Save as… |
| Ctrl+F4 | Close the query tab |
| Ctrl+Shift+F4 | Close the connection |
| Ctrl+[ / Ctrl+] | Previous / next query tab (Ctrl+PgUp / Ctrl+PgDn work too) |
| Ctrl+Shift+[ / Ctrl+Shift+] | Previous / next connection (Alt+PgUp / Alt+PgDn work too) |
| Tab / Shift+Tab | Move between the editor, the results and Messages (see below) |
| F6 | Switch between the editor and the results |
| F4 | Edit the config file in cfgedit |
| Ctrl+F1 | The command palette: every command available now |
| Ctrl+Q | Quit (asks when queries are modified or running) |

The tab keys need a terminal that sends them distinctly: Ctrl+[ and Ctrl+Shift+[ need a terminal with the kitty keyboard
protocol, or Windows. A legacy terminal sends Ctrl+[ as the Escape key, which never switches tabs, and sends Ctrl+] and
Ctrl+Shift+] as the same key, so there Ctrl+] moves to the next query tab and Ctrl+Shift+[ is not available. The PgUp and
PgDn keys always work.

Tab moves the focus from the editor to the results: to the result set shown last, or to Messages when the run has no
result sets (before a run, to the placeholder). From a result set Tab goes to Messages, and from Messages back to the
editor. Shift+Tab goes the other way, from the editor to Messages and from Messages to the last result set.

In the results: arrows, PgUp/PgDn, Home/End and Ctrl+Home/Ctrl+End move the selected cell; Enter shows the whole value;
Ctrl+C copies it (through the terminal, OSC 52); Alt+Left/Alt+Right switch between result sets and Messages. NULL is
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
move. A selected header is drawn in the cursor's colours, and so is the row-number header when every column is selected.
With no column selected, the search covers every column.

Ctrl+F opens the search bar above the hints row, with its field focused. Its text is matched against the whole value of
each cell of the scope (the selected columns, or all of them), and NULL never matches. The matches on the screen are
highlighted as the text is typed. Enter, Tab and Shift+Tab go back to the results and find the next match, F3 finds the
next one and Shift+F3 the previous one, both in the bar and in the results; the search goes from the cursor in row order
and wraps at the end with "Search wrapped" (and says "No matches" when there is none). Esc in the bar clears its text
and then closes it; Esc in the results closes it too. Closing keeps the query: F3 and Shift+F3 with the bar closed
reopen it with the last query, without focusing it. The search stays open when the result set or the query tab
changes, and then covers the grid shown; on Messages it does nothing.

Each query tab has its own session: temp tables, `SET` options and transactions belong to the tab, and closing the tab
ends the session (an open transaction is rolled back). Errors appear in Messages with the editor line they refer to.
(PostgreSQL reports positions within a statement, so in a text with several statements the line can be too small.)

### Connections

The connections dialog lists name, provider and the connection string with passwords as `********`. Enter opens the
selected connection (it is tested first; a failure stays in the dialog), Ctrl+T tests it, Ins adds one, F2 edits, Del
removes (with its saved queries), Esc closes. In the edit dialog the connection string is shown masked; leaving
`********` keeps the stored password. The Password field sets a new password, or, as a secret reference, a placeholder
(`dev/db#password` becomes `${aws-secret:dev/db#password}`). `^T Test` tries the connection without saving; Ctrl+T does the
same from any field.

A password written in the connection string is moved to the Password field when the string is pasted into it, or when
the field loses the focus: every `Password=` or `PWD=` pair (the provider's password keywords) is taken out of the string,
and the value of the last one becomes the password. A placeholder such as `${aws-secret:dev/db#password}` moves as a secret
reference. On OK the password is written back under the keyword it came with. Typing does not move it.

When the configuration has no connections at startup, the edit dialog for a new connection opens first. A connection that
is saved and connects opens at once. If it does not connect, the connections dialog opens with the new connection selected
and the result of the attempt in its status row. Cancelling the dialog leaves dbx with no connection open.

### Queries

Ctrl+P lists the connection's saved queries and the provider's built-in ones (tables, views, columns and indexes of a
table, routines, sizes or row counts, sessions). Type to filter; Enter opens the query in a new tab; F2 renames and Del
removes a saved query. A query with `{{@p}}` parameters asks for their values before each run, prefilled with the last
value used in the tab or the declared default.
