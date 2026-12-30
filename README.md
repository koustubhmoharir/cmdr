# cmdr

**cmdr**, one of termex's editors, is a terminal UI for running and watching the commands of a project: dev servers, watchers, builds and
one-off tools. Commands are defined in a JSON file, grouped, and run in parallel or in sequence. Each
command's output is kept and shown in color, and every command's whole process tree is supervised, so
stopping a command stops everything it started.

Runs on Linux and Windows.

The application in this repository is **termex**, a tabbed terminal workspace (see [docs/termex.md](docs/termex.md)). It opens each file in an editor, in a tab: **cmdr** (above) for command configs, **logvu**, a terminal viewer for rotated application logs (see [docs/logvu.md](docs/logvu.md)), **cfgedit**, a tree editor for XML, JSON, `.env`, TOML and YAML config files that changes only what you edit (see [docs/cfgedit.md](docs/cfgedit.md)), **mdedit**, a terminal viewer and editor for Markdown and AsciiDoc files (see [docs/mdedit.md](docs/mdedit.md)), and **csvedit**, a terminal viewer and editor for CSV and TSV files that writes back only what you change (see [docs/csvedit.md](docs/csvedit.md)). **Scratchpads**, canvases of texts, lists and grids kept in AsciiDoc files, open in an editor of their own that saves by itself (see [docs/termex.md](docs/termex.md#scratchpads)). Plain text opens in termex's own text editor. **dbx**, a terminal tool for exploring databases and running queries on SQL Server, PostgreSQL and Oracle, is a separate application with its own executable (see [docs/dbx.md](docs/dbx.md)). **smgr**, a system manager in the terminal, for now with the processes and services of the machine and the [cleanup of its disk](docs/cleanup.md), is another (see [docs/smgr.md](docs/smgr.md)). [docs/keybindings.md](docs/keybindings.md) lists the keys of every application, taken and free.

```
── Commands ────────────────────┬── servers / web ──────────────────────────────
▾ cmdr.json                     │$ pnpm start
  ▾ build  [sequential]         │cwd: /home/me/project/web
    ✓ restore                   │FORCE_COLOR=1
      10:40:02  exit 0 · 0:04   │
    ✗ build                     │
      10:40:06  exit 1 · 0:11   │
  ▾ servers  [parallel]         │
    ● web                       │
── Output — following ──────────┴───────────────────────────────────────────────
> web@1.0.0 start
Frontend server listening on :8090
                                                                          [run]
Enter Start  ^C Stop  ^R Restart  …  ^P Commands  ^Q Quit
```

- [Install](#install)
- [Usage](#usage)
- [Configuration](#configuration)
- [Running commands](#running-commands)
- [Screen and keys](#screen-and-keys)
- [Platform notes](#platform-notes)
- [License](#license)

## Install

The applications are built from source. They need the [.NET 10 SDK](https://dotnet.microsoft.com/download) to build,
and the .NET 10 runtime to run.

Terminal.Gui is built from source from a fork in the `Terminal.Gui` submodule, so clone with
`git clone --recurse-submodules`, or run `git submodule update --init` in an existing clone (and again after a pull
that moves the submodule). `./publish.ps1` does this itself.

Build and run from the repository:

```sh
dotnet build
dotnet run --project src/Termex -- path/to/cmdr.json
```

Publish a single executable for termex (framework-dependent: the .NET 10 runtime must be installed):

```sh
dotnet publish src/Termex -c Release -r win-x64      # Windows → termex.exe
dotnet publish src/Termex -c Release -r linux-x64    # Linux   → termex
```

`src/Dbx` and `src/Smgr` are published in the same way, to dbx and smgr.

The executable lands in `src/Termex/bin/Release/net10.0/<rid>/publish/`; add `-o <dir>` to choose the
folder. `./publish.ps1` (PowerShell) publishes dbx, smgr and termex for the current platform to `publish/<rid>/` and installs
them: on Windows it adds that folder to the user PATH, on Linux it links `~/.local/bin/dbx`, `~/.local/bin/smgr` and `~/.local/bin/termex` to
the executables. It also removes the executables that earlier versions published for cmdr, logvu, cfgedit, mdedit and csvedit
from `publish/<rid>/`, and the links to them in `~/.local/bin`. `-All` also publishes for `win-x64` and `linux-x64`; `-NoInstall` skips the install; `-NoRestore` skips the NuGet restore, which is usually unnecessary once a run has restored the same RIDs. It publishes all of
them in one MSBuild run (`publish.proj`, which lists the applications), so shared projects are restored and built once. On first run a published executable unpacks native libraries of dependencies under `%TEMP%\.net\` on
Windows or `~/.net/` on Linux (override with `DOTNET_BUNDLE_EXTRACT_BASE_DIR`).

Run the tests with `dotnet test`.

The version is set by hand in `Directory.Build.props`.

## Usage

```sh
termex --restore
termex --restore .
termex <config.json>
termex --as cmdr <config.json>
termex --version
```

A plain launch starts fresh. `termex --restore` saves and reopens the default workspace, while `termex --restore .` uses a separate workspace for the current physical folder. See [workspace restoration](docs/termex.md#workspace).

termex opens a cmdr config in a tab in run mode: commands can be started, stopped and restarted, and the tree
cannot be edited. Alt+E switches the tab between the two modes, and edit mode lets groups and
commands be added, changed, moved and removed, while nothing can be started. The mode is shown in the window. Switching to edit mode is refused, with a message, while commands are running or have leftover
processes, while a sequence runs, while a restart is pending, or while environment scripts run before a start; stop
them (Ctrl+C) and try again.

If the config file does not exist, termex asks whether to create it. Yes opens an empty list in edit
mode, and the first save (Ctrl+S) creates the file. No opens nothing.

termex keeps the list of recently used files, for all its editors. In a cmdr tab, Ctrl+O toggles a temporary browser above the editor, where another
file can be opened; see [docs/termex.md](docs/termex.md).

Commands and groups can be added and edited in the UI (in edit mode) or in the file.
Changes made in the UI are saved only on Ctrl+S. Without changes Ctrl+S leaves the file as it is, so its comments and
layout are kept.
In the edit dialogs, arguments are one per line and environment variables `KEY=VALUE` lines; when an
argument or a value contains a line break, that field is read-only (edit it in the file) and is kept as it is.

## Configuration

The config is a JSON file (comments and trailing commas are allowed). Relative paths in it resolve
against the directory of the file.

```json
{
  "bufferLines": 10000,
  "logsDir": "logs",
  "groups": [
    {
      "name": "build",
      "mode": "sequential",
      "items": [
        { "name": "restore", "program": "dotnet", "args": ["restore"] },
        { "name": "build", "program": "dotnet", "args": ["build", "--no-restore"] }
      ]
    },
    {
      "name": "servers",
      "description": "Dev servers.",
      "items": [
        {
          "name": "web",
          "description": "Frontend dev server.\nNeeds the api running first.",
          "program": "pnpm",
          "args": ["start"],
          "cwd": "../web",
          "env": { "FORCE_COLOR": "1", "SOME_VAR": null },
          "ready": { "pattern": "listening on", "busy": "build started" }
        },
        {
          "name": "tool",
          "program": "/opt/tool/run",
          "args": ["--db=${input:db-name}"],
          "stop": { "method": "input", "input": "q\n" },
          "log": { "enabled": true }
        }
      ]
    }
  ]
}
```

### Top level

| Setting | Default | Meaning |
|---|---|---|
| `groups` | | The top-level groups, in display order. |
| `version` | `1` | The config format (see [Format version](#format-version)). cmdr keeps it when it saves and raises it when needed: `"mode": "exclusive"` needs `2`; `stdinJson` and `input:` entries in `secret` need `3`; `inputChoices` needs `4`. |
| `bufferLines` | `10000` | Output lines kept in memory per command. |
| `logsDir` | `logs` | Directory for log files. |
| `base` | | Path of a base config file to import (see [Base files](#base-files)). |
| `env` | | Environment variables for every group of this file (see [Environment](#environment)); `${cwd}` is the file's folder. |
| `baseEnv` | | Names to take from the base file's top-level environment (its `env` and `envScript`); needs `base` (see [Base files](#base-files)). |
| `envScript` | | A script whose output adds environment variables for every group of this file (see [Environment scripts](#environment-scripts)). |
| `inputChoices` | | Programs that list the values allowed for inputs, by input name, for everything inside (see [Input choices](#input-choices)). Needs `"version": 4`. |
| `secret` | | Names of variables whose values are never shown or copied, and `input:NAME` entries for inputs typed hidden (see [Secrets](#secrets)). |

### Groups

| Setting | Default | Meaning |
|---|---|---|
| `name` | | Required. Unique (case-insensitive) among its siblings. |
| `description` | | Shown in the info pane. |
| `mode` | `parallel` | `parallel`: Enter starts all items at once. `sequential`: items run one after another (see [Sequences](#sequences)). `exclusive`: only one item runs at a time, and the group can't be run as a whole (see [Exclusive groups](#exclusive-groups)); needs `"version": 2`. |
| `expanded` | `true` | Whether the group starts expanded when the config is loaded. Collapsing it in the UI doesn't change the setting. |
| `cwd` | | Working directory for everything inside; relative to the parent group's (top level: the config file's directory). May use placeholders, but not `${cwd}` or inputs (see [Environment](#environment)). |
| `env` | | Environment variables for everything inside (see [Environment](#environment)). |
| `envScript` | | A script whose output adds environment variables for everything inside (see [Environment scripts](#environment-scripts)). |
| `inputChoices` | | Programs that list the values allowed for inputs, by input name, for everything inside (see [Input choices](#input-choices)). Needs `"version": 4`. |
| `secret` | | Names of variables whose values are never shown or copied, and `input:NAME` entries for inputs typed hidden, for everything inside (see [Secrets](#secrets)). |
| `items` | | Commands and nested groups, in display order. An item with `program` is a command; an item with `items` is a group. Groups nest at most 16 levels deep. |

### Commands

| Setting | Default | Meaning |
|---|---|---|
| `name` | | Required. Unique (case-insensitive) among its siblings. |
| `description` | | Shown in the info pane. |
| `program` | | Required. The executable. On Windows, `.cmd`/`.bat` shims such as `pnpm` work; a program not found in the working directory or on the command's `PATH` fails to start. |
| `args` | `[]` | Arguments, one per array element (no shell quoting). May contain [input placeholders](#input-placeholders) and `${env:NAME}`, `${cwd}`, `${configDir}`, `${pathsep}` and `$${` (see [Environment](#environment)). |
| `cwd` | | Working directory; relative to the group's. May use placeholders, but not `${cwd}` or inputs (see [Environment](#environment)). |
| `env` | | Environment variables (see [Environment](#environment)). |
| `secret` | | Names of variables whose values are never shown or copied, and `input:NAME` entries for inputs typed hidden (see [Secrets](#secrets)). |
| `stop` | `{ "method": "ctrlC" }` | How to stop gracefully: `ctrlC` (SIGINT on Linux, Ctrl+C on Windows) or `input`, which writes `stop.input` to the command's input (e.g. `"q\n"`). |
| `log` | `{ "enabled": false }` | `enabled`: also write the output to a log file. `path`: the file, relative to `logsDir`; defaults to `<logsDir>/<group>/…/<command>.log`. No two commands may resolve to the same log file (e.g. `a b` and `a_b`), across base files too. |
| `leftovers` | `track` | What to do with processes still running after the command's main process exits (see [Leftover processes](#leftover-processes)). |
| `ready` | | Output patterns that tell when the command is ready (see [Readiness](#readiness)). |
| `stdin` | `pipe` | Windows only: `console` gives the command its own console as input (see [Windows](#windows)). |
| `stdinJson` | | An object of string values that cmdr writes as JSON to the command's input when it starts, then closes the input (see [Input on stdin](#input-on-stdin)). Needs `"version": 3`. |
| `inputChoices` | | Programs that list the values allowed for inputs, by input name (see [Input choices](#input-choices)). Needs `"version": 4`. |

The strings passed to the process (`program`, `args`, `cwd`, `env` names and values, `stop.input`, `log.path`,
and the `cwd` and `env` of groups) may not contain NUL characters; such a configuration is reported as an error.

### Environment

`env` values are added to the environment cmdr was started with; `null` removes a variable. The levels apply in
this order: the file's own level (the names of its `baseEnv`, then the output of its `envScript`, then its top-level
`env`), then for each group, outermost first, the output of its `envScript` and then its `env`, and finally the
command's own `env`. Each level applies to everything inside it.

Values can refer to other values:

| Write | Means |
|---|---|
| `${env:NAME}` | The variable's value from the level above (empty if unset), e.g. `"PATH": "/my/bin${pathsep}${env:PATH}"`. `NAME` may contain any characters except `}`, `=` and NUL, e.g. `${env:ProgramFiles(x86)}`. |
| `${cwd}` | The working directory of the group or command that defines the value. |
| `${configDir}` | The directory of the config file. |
| `${pathsep}` | `:` on Linux, `;` on Windows. |
| `$${` | A literal `${`. |

Any other `$` is literal. A bare `${NAME}`, such as `${PATH}`, is reported as an error (write
`${env:NAME}`), and so is any other `${...}` that is not in the table above or is malformed (for example
`${env:}` or an unclosed `${`). Such text is used as written. Env values may also contain
[input placeholders](#input-placeholders).

A `cwd` (of a group, a command or an environment script) takes the same placeholders except `${cwd}` and inputs, which
are config errors. Its `${env:NAME}` sees the environment where the item is defined, never the item's own level: a
group's cwd sees the file's levels and the groups above it, not its own `env` or script output; a command's cwd sees
its groups' levels, not its own `env`; an environment script's cwd sees what the script sees. A variable that is not
set is an error when the item starts: the command shows `failed to start`, and a script fails like any failing script
(the info pane shows the cwd as written until then).

Arguments take the same placeholders, expanded once when the command starts. `${env:NAME}` in an argument is the
variable's value in the command's final environment, after all the `env` levels, including its own. `${cwd}` is the
command's working directory. A value that an input supplies is not expanded again: an input value `${env:X}` is passed as written.
The info pane shows the arguments as written; the copy (`c`) shows them expanded, with input placeholders as written.

Programs usually turn color off when their output isn't a terminal. To keep colors, set the program's
variable, e.g. `FORCE_COLOR=1`, `CLICOLOR_FORCE=1` or
`DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION=1`.

### Environment scripts

An `envScript` (at the top level of a file, or on a group) runs a program that collects values, such as a
token or a service address, and prints them as one JSON object. Its variables apply to everything inside, like
an `env` written there. PowerShell 7 works on both platforms:

```json
"envScript": {
  "program": "pwsh",
  "args": ["-NoProfile", "-NonInteractive", "-File", "${configDir}/scripts/env.ps1"],
  "rerun": "eachStart"
}
```

```powershell
# scripts/env.ps1
$token = (az account get-access-token --query accessToken -o tsv)
@{ API_TOKEN = $token; API_URL = "https://api.example.test" } | ConvertTo-Json -Compress
```

| Setting | Default | Meaning |
|---|---|---|
| `program` | | Required. The executable, found as a command's would be. |
| `args` | `[]` | Arguments, with the same placeholders as a command's; `${cwd}` is the script's working directory. |
| `cwd` | | Working directory; relative to the group's (top level: the file's folder). May use placeholders, but not `${cwd}` or inputs (see [Environment](#environment)). |
| `timeoutSeconds` | `30` | The script is killed, and the start fails, when it runs longer. |
| `rerun` | `once` | `once`: the result is kept for the session and reused. `eachStart`: the script runs for every start (Enter or Ctrl+R). |

The output must be a single JSON object whose values are strings, or `null` to remove a variable. Anything else
(other text, a number, an array) fails the script. What the script writes to stderr is kept for the error message.

The script runs when a start needs it: Enter or Ctrl+R runs the scripts of everything it is about to start, then
starts. While they run, the commands show `preparing env…`, and Ctrl+C on them cancels the start. Ctrl+R runs the
scripts before it stops anything, so a failing script leaves running commands as they are. One run serves every
command of that start, including the commands a sequence starts later. A script sees the environment of its
position: a group's script sees the variables of the file and of the groups above it (including their scripts),
but not its own group's `env`, which can in turn use the script's values with `${env:NAME}`.

A `once` result is reused while nothing it depends on changes: its settings, its environment and the input
values its arguments use. When one of them changes, the script runs again at the next start. F5 on a group or
command makes the scripts it depends on run again at the next start. A failed run is never reused. When a
script fails, nothing of that start is started, and the error and the last lines of its stderr are written to the
output of the commands that needed it.

The info pane shows a script, when it last ran, how long it took and the variables it produced (or its error),
and a command's environment includes the variables of the scripts that have run. The values a script produces
are used as they are: they are not expanded.

### Secrets

`secret` lists names of variables whose values cmdr never shows or copies, for example `"secret": ["API_TOKEN"]`.
It can be set at the top level of a file, on a group and on a command, and applies to everything inside. A name
taken from a base file with `baseEnv` stays secret when the base file marks it secret.

The info pane shows a secret value as `••••`. The copy (`c`) leaves out the assignments of secret variables (the
pasted command uses the value in your shell, if any) and copies an argument that uses a secret variable as written,
without expanding it; the message line says so. cmdr cannot hide what a program itself prints, so secret values can
still appear in its output and log file.

An entry `input:NAME` marks the [input](#input-placeholders) NAME as secret instead: the input dialog shows what
you type as `•` and does not copy it. Such entries need `"version": 3`.

### Input placeholders

An argument can ask for a value when the command starts: `${input:NAME}` needs a non-empty value,
`${input:NAME?}` allows an empty one. Placeholders can sit anywhere inside an argument
(`--db=${input:db-name}`), inside an env value (`"DB_NAME": "${input:db-name}"`) or inside a `stdinJson` value. NAME may use letters, digits, `-`, `_` and `.`. Write `$${` for the
literal text `${`, e.g. `$${input:db-name}`.

Before Enter or Ctrl+R starts anything that needs inputs, one dialog asks for every distinct name, in the arguments and
the env values of the commands and their groups. A name used by several commands of the same start gets one value. Enter starts; Esc cancels and starts nothing.
Values are not remembered for the next run and are not written to the output or log.

### Input choices

`inputChoices` names, for an input, a program that lists the values it may take. The dialog then offers them:
typing narrows the list (the part of each value that matches is underlined and bold, and the popup shows up to 8
values), Down shows all of it, and Enter or a click picks one; only a listed value is accepted (or an empty one, for
`${input:NAME?}`).

```json
"inputChoices": {
  "scenario": { "program": "node", "args": ["nav/list.ts"], "timeoutSeconds": 30 }
}
```

The program prints a JSON array of strings. It can be set at the top level of a file, on a group and on a
command, and applies to everything inside; the innermost one wins. It runs each time the dialog opens, before
it appears (the message line says so; Esc cancels the start), in the environment of the place where it is
set and in its `cwd` (relative to that place's), but without the values of environment scripts, which run after
the inputs are given. Its arguments may use `${env:NAME}`, `${cwd}`, `${configDir}` and `${pathsep}`, not inputs.
If it fails or times out (default 30 seconds), the field takes any text and the dialog shows why. A secret
input never shows a list. `inputChoices` needs `"version": 4`.

An entry may set `"mode": "suggest"` (default `"search"`, the behaviour above). Then the values are only suggestions:
the dialog shows them the same way, but nothing is highlighted until Down (Up highlights the last), Enter or Tab
with nothing highlighted acts as in a plain field, and any value is accepted:

```json
"inputChoices": {
  "branch": { "program": "git", "args": ["branch", "--format=%(refname:short)"], "mode": "suggest" }
}
```

### Input on stdin

A program that takes passwords or other values on its input can get them from `stdinJson`: when the command
starts, cmdr fills in the placeholders of each value, writes the object as one line of JSON (escaped as JSON
needs) to the command's input, and closes it. With a secret input this asks for a password without it ever
being in an argument or an environment variable:

```json
{
  "name": "setup-db",
  "program": "db-setup",
  "args": ["--admin-password-stdin"],
  "stdinJson": { "password": "${input:admin-password}" },
  "secret": ["input:admin-password"]
}
```

The program reads its input to the end and parses the object. `stdinJson` can't be combined with
`"stop": { "method": "input" }`, which needs the input open, or with `"stdin": "console"`. It needs
`"version": 3`.

### Base files

`"base": "shared/cmdr.json"` (top level) imports another config file, which may import another in turn.
The groups of the deepest base file are shown first, then each importing file's. Groups are not merged:
the same group name may appear in different files.

A base file's top-level `env` and `envScript` apply only to its own groups. To give the importing file's commands
some of their variables, list the names in `baseEnv`, e.g. `"baseEnv": ["SHARED_HOME"]`. Each listed name takes the
value it has in the base file's top-level environment: cmdr's environment with that file's own imports, script
output and `env` applied. A name the base file removes is removed; a name it does not touch keeps the value cmdr
was started with. Names that are not listed are not imported. When an imported name comes from the base file's
`envScript`, that script runs before the importing file's commands start.

Each file's settings (`bufferLines`, `logsDir`, and the directory relative paths resolve against) apply
to its own groups. Groups from base files are read-only in the UI: they can be run, stopped and logged,
but not edited, and their file's row in the list is marked `(base)`. Ctrl+S saves only the opened file.
Saving keeps the file's permissions and group, and a config opened through a symbolic link is saved to the link's target.
On Linux, saving a file owned by another user (that you can write) replaces it with a file owned by you; set
`CMDR_KEEP_OWNER=1` to write such files in place instead, which keeps their owner but is not crash-safe.
When the folder doesn't allow replacing the file (for example it is read-only, but the file is writable), the file is
overwritten in place. When cmdr runs as root, files and folders it creates (logs, a new config) are owned by the
user who ran sudo, or by the folder's owner without sudo.

### Format version

`version` says which config format a file uses; without it, the format is 1. A feature that older
versions of cmdr can't read raises it: format 2 adds `"mode": "exclusive"`, format 3 adds `stdinJson` and
`input:` entries in `secret`, format 4 adds `inputChoices`. When cmdr saves, it keeps the
file's `version` and raises it only when the content needs a newer format (adding an exclusive group writes
`2`), so a file without newer features stays readable by older versions. A file cmdr creates gets `1`.
A hand-written file that uses a newer feature without the matching `version` is reported as an error.
A cmdr that finds a format newer than it reads refuses the file and asks you to upgrade, before reading
anything else in it. Each base file is checked on its own.

### Editing with cfgedit

A config can carry `"$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json"`
(the schema for this file, in `schemas/`). cfgedit and VS Code then validate the file as you edit it, complete setting names and
values, and show each setting's help. cmdr writes this member into the configs it creates and keeps a config's own value when it saves.
The schema does not check what cmdr checks when it loads a file, such as unique names, the nesting limit, log paths and base files.

F4 edits the opened file in cfgedit, in the same tab: the editor takes the place of the commands window, and F4 (Back to commands)
returns to it. cmdr's schema applies whatever the file's `$schema` names (a different one is shown as a warning), and cmdr's
own checks run too, so their problems show in cfgedit's problems list. On a base file's row F4 edits that base file instead.
Ctrl+O browses for another file and Ctrl+Q quits, as in any tab; the schema picker (Ctrl+K) is not available there. The
other tabs stay usable while the editor is open. Going back with unsaved changes in cfgedit asks about them (Save, Discard, or
Cancel to stay in the editor). When something was saved, cmdr then loads the file again and shows it, with the selected row kept
when it still exists. Unsaved changes in cmdr are asked about before the editor opens (Save, or Cancel to stay in cmdr). F4 is
refused, with a message, while commands are running or have leftover processes, a sequence runs, a restart
is pending, or environment scripts run before a start, since the reload would replace what is running. A file that does not
exist yet is not opened: save it with Ctrl+S first. A file that does not load after the save stays as it was in cmdr, with
the error shown; F4 can be used again to fix it.

## Running commands

### Status

Each command takes two lines: its status glyph and name, and below it the start time and state.

| Glyph | State |
|---|---|
| `·` | Not started. |
| `…` | Queued in a sequence. |
| `⧗` | Running; with `ready`, starting or busy. |
| `●` | Ready (see [Readiness](#readiness)). |
| `◌` | Stopping. |
| `✓` | Exited with code 0. |
| `✗` | Failed: non-zero exit, or failed to start. |
| `∎` | Stopped by you (any exit code). |
| `⚠` | Exited, but processes it started are still running. |

Group names are blue, exclusive group names magenta, and command names sand-colored. In the detail line, the start time, the state, the durations and the counts each have their own color. An item that cannot start now because something else is running is dimmed. The name of the selected item is drawn on its own color, in black or white text, whichever reads better.

Starting a command again clears its previous output (the log file keeps everything).

### Sequences

In a sequential group, the commands run one after another in file order; each starts when the previous
one exits with code 0. A failure (non-zero exit, failure to start, or being stopped) cancels the rest.
Nested groups take part as single steps: a nested parallel group starts all its items and counts as done
when they have all succeeded. Only one sequence runs per group at a time.

Stopping the running command of a sequence cancels the sequence. Stopping a queued command cancels the
waiting commands; the running one keeps going.

### Exclusive groups

An exclusive group holds alternatives, such as one dev server against different backends: only one
of its items (a command or a nested group) runs at a time. Starting another item while one is running,
stopping or queued in a sequence is refused with a message naming it; stop it first (Ctrl+C). Marking
two items and pressing Enter is refused too. A nested group still runs as a whole, so a parallel group
inside an exclusive one starts all its commands.

The group itself can't be run: Enter on it starts nothing (it still force-kills what is stopping or has
leftover processes), and Enter on a group that contains it skips it. Ctrl+R on it restarts the item that is
running; Ctrl+R on a group that contains it restarts only that item of it, not all of them.

### Stopping

Ctrl+C stops gracefully, without asking. Esc does not stop anything. A graceful stop
uses the command's `stop` method; the command shows `◌` until it exits. If it doesn't, Enter on it
force-kills it (and anything it left over). cmdr never force-kills on its own.

### Leftover processes

When a command's main process exits but processes it started are still running, the command shows `⚠`
and can't start again until they are gone; Enter force-kills them. If cmdr can't count them, it shows
`? left` and treats them as still running until a count succeeds.

Output that such processes write after the command is started again is not shown; cmdr writes
`discarding output from processes left over by the previous run` once instead.

Some tools leave processes running on purpose, such as `dotnet build` (MSBuild nodes) or Gradle (its
daemon). For those, set `"leftovers": "detach"`: when the main process exits on its own or after a
graceful stop, cmdr writes `N leftover process(es) detached` and lets them be. The command can start
again at once, and quitting cmdr leaves them running. A force kill still kills everything, and also cancels
a detach that is still waiting.

### Readiness

Long-running commands such as dev servers or `dotnet watch` can tell cmdr when they are ready:

```json
"ready": { "pattern": "Application started|changes applied", "busy": "File updated" }
```

Both are regular expressions matched against each output line (without colors). A command starts as
starting (`⧗`), becomes ready (`●`) when a line matches `pattern`, and goes back to starting when a line
matches `busy`, e.g. on a rebuild. `busy` is optional.

## Screen and keys

The list starts with a file row for each config file of the chain, in chain order: the base files first, the opened
file last. A file row shows the file's path (`▾`, or `▸` when collapsed), and a base file's row ends with a faint
`(base)`. The file's groups and commands are listed below its row, one level deeper. A file row collapses and expands
like a group header (← / →, or a click on its `▾` / `▸`); a file without groups still has its row. Its info pane shows the
file's `base`, `bufferLines`, `logsDir`, `baseEnv`, `envScript` and `secret` as written, and the environment it sets.

The top row has the groups and commands on the left and the focused item's info (command line, working
directory, environment, description) on the right, divided by a line. Each of the three panes has a header line with its
title (Commands, the info's title and Output); the title is drawn in the focus colour while its pane has the focus, and
a click on a header focuses its pane. In run mode the top row's height follows the list, up to 60% of the window, and is
at least four rows (the header and three lines); below it, across the full width, is the output of the focused command.
The last two rows are the message line and the key hints. The message line shows the file of the focused row (its path,
and `(base, read-only)` for a base file) when the config has a base file, and `[run]` or `[edit]` at the right. A message,
or an error in red, replaces the file for a while and the key hints stay. Edit mode has no output pane: the list and the
info pane fill the window above the message line. The info pane and the output pane can be scrolled,
and text in them can be selected with the mouse.

`+` or `=` maximizes the output pane over the whole screen and hides the list and the info pane. The same
key brings the layout back.

In run mode, commands act on the marked commands, or the focused command if none is marked. On a group header they
act on everything in the group. Marks are limited to one group, and switching to edit mode clears them. In the info and
output panes, Enter, Ctrl+C, Ctrl+R, Ctrl+L and Del act on the command the panes show (the focused command) alone, ignoring marks; on a
group header they do nothing there. In edit mode, Enter, F2 and Del in the info pane act on the command it shows.
On a file row the list's command keys (Ctrl+C, Ctrl+R, Ctrl+L, Del, F5, Space, Ctrl+A, c and Alt+↑↓) do nothing, without a message.
Enter and F2 do nothing in run mode; in edit mode on the opened file's row they edit its top-level settings, and on a base
file's row they say to edit that file. Ctrl+N and Ctrl+G add a command or a top-level group to the opened file, as they do
with no row focused.

A key of the other mode does nothing but say which mode it needs (Alt+E switches).

The key labels on the bottom row are buttons: a click on one performs its key, as if it were typed, and a click elsewhere on the row does nothing. The bottom row shows only the keys that do something in the focused pane, for the current mode: in run mode Space and Ctrl+L only on a command row of the list, Ctrl+A only in the list on a group or command row, the command keys in the info or output pane only when a command is shown there, and Ctrl+S only when there are unsaved changes.

Both modes:

| Key | Action |
|---|---|
| Alt+E | Switch between run mode and edit mode. Switching to edit mode is refused while commands are running or have leftover processes, a sequence runs, a restart is pending, or environment scripts run before a start |
| F4 | Edit the opened file in cfgedit (on a base file's row, that base file), then reload it. Refused as above, see [Editing with cfgedit](#editing-with-cfgedit) |
| ← / → or h / l | Collapse / expand a file or group |
| z | Fold / unfold the focused file or group (on a command row, its group) |
| Alt+0 | Collapse every file and group when any is expanded, otherwise expand them all |
| ↑ / ↓ or j / k, Home or g, End or G | Move the focus up or down, to the first or last row (in the output pane: the cursor line; End and G resume following) |
| Click the ▾ / ▸ of a file or group header | Collapse / expand it |
| Tab / Shift+Tab | Move focus: list → info → output (edit mode: list → info) |
| c | Copy: the command line, with its directory and environment (list; PowerShell syntax on Windows — see below); the selection, else the command line (info); the selection, else the current line (output). The key hints name what c copies |
| / or Ctrl+F | Search the focused pane (see below) |
| F3 / Shift+F3, or n / N in a pane | Next / previous match |
| Ctrl+S | Save |
| Ctrl+P | Open the command palette: the commands of the focused pane and row (as the bottom row shows them, and more), with their keys, under a filter field. Typing filters (every word typed must occur in a name or key), Enter or a double-click runs the selected command as its key would, Esc, Ctrl+P or a click on X beside the filter closes it. Opened from the search field, it lists the commands of the pane the search acts on and runs the chosen one there; Esc gives the focus back to the field. The `^P Commands` button at the right of the bottom row opens it too |
| Ctrl+O | Toggle the temporary browser above the editor, to open another file (see [docs/termex.md](docs/termex.md#browser)) |
| Ctrl+Q | Quit |

Run mode:

| Key | Action |
|---|---|
| Enter | Start (or force-kill what is stopping or left over) |
| Ctrl+C | Stop gracefully (cancels a start that is still running environment scripts) |
| Ctrl+R | Restart, with confirmation. Pressed again while that restart still waits for the command to stop, it asks: keep waiting (Enter), or force kill now so the restart goes ahead |
| Space, Shift+↑/↓, Ctrl+click | Mark commands |
| Ctrl+A | Mark / unmark all in the group |
| + / = | Maximize the output pane, or restore the layout (hides the list and the info pane while maximized) |
| Ctrl+L | Turn the log file on or off for the focused command |
| F5 | Run the environment scripts again at the next start (see [Environment scripts](#environment-scripts)) |
| Del | Clear the output (the log file is not affected) |

Edit mode:

| Key | Action |
|---|---|
| Enter, F2 | Edit the focused command or group. On the opened file's row, edit its top-level settings (`env`, `baseEnv`, `secret` and `envScript`) |
| Ctrl+N | Add a command |
| Ctrl+G | Add a group |
| Del | Delete the focused command or group, with confirmation |
| Alt+↑ / Alt+↓ | Move a command or group among its siblings |

In the output pane, ↑/↓ (or j/k), PgUp/PgDn and Home (or g) move the cursor line, and End (or G) goes back to following new
output. The mouse wheel scrolls; at the bottom it moves the cursor down, and following resumes when the
cursor reaches the last line; Shift+↑/↓ selects lines and Esc clears the selection. Copying uses the terminal's clipboard
escape (OSC 52); Windows Terminal, iTerm2, kitty and most modern terminals support it (in tmux, enable
`set-clipboard`).

### Search

`/` or Ctrl+F opens a search bar below the headers for the list and info panes, or above the message line for output.
The bar follows the focused pane and searches the names of the groups
and commands in the list, the info pane's text, or the output (every retained line, partial lines included). Search only
highlights; it does not filter. All matches are highlighted in yellow, and the current match in cyan, scrolled into view.
In the output pane, moving to a match pauses following (End resumes it). In the list it focuses that row, expanding
collapsed files and groups when the match is inside one. A file row matches on its path.

The bar shows the query, three options and the match count (`3 of 17`). An option that is on is highlighted in cyan.
While the query field has the focus the hints line lists the keys of the search; once the focus is back in a pane, the
bar shows `F3 next · Shift+F3 prev` in place of the options.

With a selection within one line in the info or output pane, `/` or Ctrl+F puts the selected text in the field (escaped
when `.*` is on) and starts at the selected occurrence; the selection stays. Otherwise the field shows the last query.

| Key in the bar | Action |
|---|---|
| typing | Search as you type, from the current match (or the top of the pane) |
| Alt+C / Alt+W / Alt+R | Toggle case sensitive (`Aa`), whole word (`Word`) and regular expression (`.*`). The options can also be clicked |
| F3 / Shift+F3 | Next / previous match; the search wraps at the end and the message line says so |
| ↑ / ↓ | Previous / next search term of this session; ↓ past the newest brings back the text being typed |
| Enter, Tab | Back to the pane; the bar and the highlights stay, and F3 / Shift+F3 (and n / N) keep working there |
| Esc | Clear the query; with an empty query, close the search |

A term is kept in the history when you leave the field (Enter, Tab), press F3 / Shift+F3, clear it with Esc, or close
the search (the last 50, without duplicates).

While the bar has the focus it takes every key except Ctrl+Q and Ctrl+S, so letters such as j, n and z are typed into the field. The mouse wheel still scrolls the panes, and a
click moves the focus to a pane. Moving the focus to another pane moves the search there. Esc in a pane clears its
selection first and then closes the search. Closing removes the highlights and collapses again the files and groups the search
expanded, except the ones that hold the focused row. F3 with the bar closed brings back the last search (the last
non-empty query, even after Esc cleared it).

Whole word means no letter, digit or `_` right before or after the match, so a query like `-v` works too. Regular
expressions use .NET syntax.

The copied command line also sets the command's working directory and the environment variables cmdr sets for it (the
values the info pane shows), for that command only: pasting it leaves the shell's directory and variables as they were. On
Linux it runs in a subshell, `(cd '/dir' && env -u REMOVED 'NAME=value' program args)`; without environment entries the
`env` part is left out.

On Windows the copied command line is for PowerShell. It saves the variables it changes, moves to the directory, sets the
variables and runs the command, then restores the variables and the directory in a `finally` block:
`& { $saved = @{}; foreach ($name in @('NAME')) { ... }; Push-Location -LiteralPath 'C:\dir'; try { [Environment]::SetEnvironmentVariable('NAME', 'value'); program args } finally { ... } }`.
PowerShell passes the arguments of batch files (`.cmd`/`.bat`, such as `npm.cmd`) without quoting them for cmd.exe, so
when a batch-file command has an argument with `& | < > ^ % ! ( )`, a quote, or nothing in it, the copy runs it through
cmd.exe instead, exactly as cmdr does: the cmd.exe command goes in the variable `CMDR_CMD` (restored afterwards like the
others) and the command is `cmd /d /v:off /c '%CMDR_CMD%'`. An argument that is a literal `--%` is copied as an array
after the program, `& program @('...', '--%')`, because PowerShell would otherwise stop parsing its arguments there.

Quitting with commands still running offers to stop them and wait, to force-kill them, or to cancel.

## Platform notes

### Linux

Each command runs in its own session and process group, without a terminal. Programs that insist on a
terminal (password prompts from `sudo` or `ssh`, for example) fail with an error in the output.

### Windows

Each command runs in its own hidden console, inside a job object from the moment it is created, so all of its
processes (even ones it starts immediately) are tracked and are killed if cmdr itself dies. Requires Windows 10
version 1607 or later.

- `.cmd`/`.bat` programs (`pnpm`, `npm`, `yarn`, …) run through `cmd.exe`. After Ctrl+C, cmd asks
  "Terminate batch job (Y/N)?"; cmdr answers it.
- A batch-file command with an argument that contains a line break does not start: cmd.exe cannot pass a line break on
  to the batch file, so cmdr reports the argument's number and refuses.
- A batch-file command whose working directory is a UNC path (`\\server\share`) does not start: cmd.exe would silently
  run it in `C:\Windows`. Map a drive letter to the share and set `cwd` to that path.
- Ctrl+C reaches only the processes attached to the command's console; a child that opens its own console window
  doesn't get it. Force kill still ends the whole process tree.
- `dotnet watch` ignores Ctrl+C when its input is redirected, which it is by default. Set
  `"stdin": "console"` on such commands. Nothing can type into that console, so also stop `dotnet watch`
  from asking questions: add `DOTNET_WATCH_RESTART_ON_RUDE_EDIT=1` to its `env`, or pass
  `--non-interactive`. `stdin: console` can't be combined with `stop.method: input`.

## License

[MIT](LICENSE). The published executables include third-party components under their own licences; see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
