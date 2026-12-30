# smgr

Smgr is a system manager in the terminal, for now with the processes and services of the machine it runs on. It is separate from termex, with
an executable of its own. It runs on Linux and Windows.

```sh
smgr              # the processes
smgr processes    # the same
smgr services     # the services
smgr --version
```

Anything else is refused with the usage and exit code 2.

## Tabs

**[Processes](processes.md)** and **[Services](services.md)** are always there and cannot be closed. Where processes cannot be read, which is on a
system other than Linux and 64-bit Windows, there is only Services. The log of a service opens in a [tab of its own](services.md#journal-tabs),
after these two, and can be closed. A tab reads only while it is shown, except a log, which goes on following.

The title `smgr` at the left of the tab row opens a menu with the tabs, the tab commands and Quit.

| Key or gesture | Action |
|---|---|
| Alt+T, or click `smgr` | The menu |
| Ctrl+PgUp / Ctrl+PgDn | Previous, next tab, wrapping |
| Click a tab | Show it |
| Ctrl+F4, or middle click a log tab | Close the log tab |
| Right click a log tab | Close, Close others (the other logs), Close all logs |
| Ctrl+P | The commands of the shown tab |
| Ctrl+Q | Quit |

The keys of each tab are in [processes.md](processes.md#controls) and [services.md](services.md#controls).

## Settings

The columns of the processes tab that you turn on or off are kept in `settings.json`, in the `smgr` folder of the local application data
(`~/.local/share/smgr` on Linux, `%LOCALAPPDATA%\smgr` on Windows):

```json
{ "processes": { "columns": { "read": true } } }
```

A missing member is the default. A file that is not as expected gives the defaults and is never overwritten; the choice then lasts until smgr
closes, and the list says so.
