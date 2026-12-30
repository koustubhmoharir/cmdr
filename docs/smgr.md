# smgr

Smgr is a system manager in the terminal, for now with the processes and services of the machine it runs on, and the cleanup of its disk. It is
separate from termex, with an executable of its own. It runs on Linux and Windows.

```sh
smgr                         # the first tab, the processes
smgr processes               # the same
smgr services                # the services
smgr cleanup                 # Clean up disk, with the default config
smgr cleanup my-cleanup.json # Clean up disk, with that config
smgr --version
```

The command line is `smgr [<tab> [<arguments of that tab>]]`. The first operand is always the name of a tab, and what follows is read by that
tab: only `cleanup` takes an argument, its [config](cleanup.md#config). An unknown tab, which includes a file named without `cleanup`, and
arguments that a tab does not take are refused with the usage and exit code 2:

```
usage: smgr
       smgr processes
       smgr services
       smgr cleanup [config.json]
       smgr --version
```

A config that is missing, is not a cleanup config or does not load is reported as `smgr: <message>` with exit code 1, before anything is shown.
A config given this way is [listed](cleanup.md#several-configs) and becomes the one that Clean up disk starts with.

## Tabs

**[Processes](processes.md)**, **[Services](services.md)** and **[Clean up disk](cleanup.md)** are always there, in this order, and cannot be closed.
Where processes cannot be read, which is on a system other than Linux and 64-bit Windows, there is no Processes tab. The log of a service opens in a
[tab of its own](services.md#journal-tabs), after these, and can be closed. Processes and services are read only while their tab is shown, except a
log, which goes on following. The disk is checked when Clean up disk is first shown, and then when you ask.

Quit asks first about unsaved changes of the cleanup config that is being edited, and then about a deletion that is still running.

The title `smgr` at the left of the tab row opens a menu with the tabs, the tab commands and Quit.

| Key or gesture | Action |
|---|---|
| Alt+T, or click `smgr` | The menu |
| Ctrl+PgUp / Ctrl+PgDn | Previous, next tab, wrapping |
| Click a tab | Show it |
| Ctrl+F4, or middle click a log tab | Close the log tab |
| Right click a log tab | Close, Close others (the other logs), Close all logs |
| Ctrl+P | The commands of the shown tab |
| Ctrl+S | Save the cleanup config that is being edited |
| Ctrl+Q | Quit |

The keys of each tab are in [processes.md](processes.md#controls), [services.md](services.md#controls) and [cleanup.md](cleanup.md#use).

## Settings

The columns of the processes tab that you turn on or off, and the [configs of the cleanup](cleanup.md#several-configs), are kept in
`settings.json`, in the `smgr` folder of the local application data (`~/.local/share/smgr` on Linux, `%LOCALAPPDATA%\smgr` on Windows):

```json
{
  "processes": { "columns": { "read": true } },
  "cleanup": { "configs": ["/srv/devshare/projects/devcontainer/cleanup.json"], "last": "/srv/devshare/projects/devcontainer/cleanup.json" }
}
```

`configs` are full paths, without the default config. `last` is the config loaded last, and is missing for the default one. A missing member is
the default. A file that is not as expected gives the defaults and is never overwritten; a choice then lasts until smgr closes, and the list of
columns or a message says so.
