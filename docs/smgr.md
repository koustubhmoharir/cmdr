# smgr

Smgr is a system manager in the terminal, for now with the processes and services of the machine it runs on, and the cleanup of its disk. On
Windows the processes include those of the running [WSL distros](processes.md#wsl). It is separate from termex, with an executable of its own. It
runs on Linux and Windows.

```sh
smgr                         # the first tab, the processes
smgr processes               # the same
smgr services                # the services
smgr cleanup                 # Clean up disk, with the default config
smgr cleanup my-cleanup.json # Clean up disk, with that config
smgr --admin                 # as root or administrator, see below
smgr --admin services        # the same, on the services
smgr --version
```

The command line is `smgr [--admin] [<tab> [<arguments of that tab>]]`. `--admin` is an option of the whole application, and goes before the
name of the tab. The first operand is always the name of a tab, and what follows is read by that tab: only `cleanup` takes an argument, its
[config](cleanup.md#config). An unknown tab, which includes a file named without `cleanup`, arguments that a tab does not take, and `--admin`
anywhere else or twice are refused with the usage and exit code 2:

```
usage: smgr [--admin]
       smgr [--admin] processes
       smgr [--admin] services
       smgr [--admin] cleanup [config.json]
       smgr --version
```

A config that is missing, is not a cleanup config or does not load is reported as `smgr: <message>` with exit code 1, before anything is shown.
A config given this way is [listed](cleanup.md#several-configs) and becomes the one that Clean up disk starts with.

## Running as administrator

Smgr normally runs as you, and asks for [sudo or UAC](services.md#sudo) for single actions. It can also run elevated as a whole, so that
everything is read with those rights and nothing is asked for again. Start it with `smgr --admin`, or choose **Restart with sudo** (Linux) or
**Restart as administrator** (Windows) in the Ctrl+P commands of any tab. The command line and the config are checked before any rights are
asked for. `sudo smgr` and a terminal that is elevated already give the same elevated smgr.

An elevated smgr is titled `smgr [root]` on Linux and `smgr [administrator]` on Windows. It never asks for more rights: there is no Sudo mode
or UAC mode, no button for them in Services, no **Logs with sudo** and no **Show all** in the details of a process. A `termex` started from it,
such as by **Open program folder**, is elevated too.

The restart command first settles what a quit would: unsaved changes of the cleanup config, and a deletion that is still running. The elevated
smgr opens on the tab that is shown (on Services for a log), and for the cleanup with the config that is loaded.

**On Linux** `/usr/bin/sudo` runs smgr in the same terminal, and smgr's exit code is that of the elevated one. The restart command asks for the
password first, and smgr stays as it is when that is cancelled. The settings, the configs and `~` of the elevated smgr are those of the user who
ran sudo, whatever sudo makes of `HOME`, and new files are given to that user. The [User scope](services.md#linux) of Services is not available,
and Clean up disk [starts with a notice](cleanup.md#as-root-or-administrator), as it does on Windows.

**On Windows** UAC asks, and the elevated smgr opens in a new window, after which the first one ends. From Windows Terminal it is a new window of
Windows Terminal, opened by the Terminal that smgr runs in (its own `wt.exe`, or its `WindowsTerminal.exe`), and otherwise, or when Windows
Terminal cannot be started, a window of the console. This is not yet tested with a standalone Windows Terminal. When the request is refused, smgr says so,
and the command leaves it running. When another account approves the request, the elevated smgr runs as that account, and uses that account's
settings and configs.

## Tabs

**[Processes](processes.md)**, **[Services](services.md)** and **[Clean up disk](cleanup.md)** are always there, in this order, and cannot be closed.
Where processes cannot be read, which is on a system other than Linux and 64-bit Windows, there is no Processes tab. The log of a service opens in a
[tab of its own](services.md#journal-tabs), after these, and can be closed. Processes and services are read only while their tab is shown, except a
log, which goes on following. The disk is checked when Clean up disk is first shown, and then when you ask.

Quit asks first about unsaved changes of the cleanup config that is being edited, and then about a deletion that is still running.

The title `smgr` at the left of the tab row, with its suffix when [elevated](#running-as-administrator), opens a menu with the tabs, the tab commands and Quit.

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
