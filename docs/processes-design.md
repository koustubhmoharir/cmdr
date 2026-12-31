# Processes design

A tab of [smgr](smgr.md) that lists the running processes, finds one by any of its details, and ends it. On Windows it also shows the processes of the running
WSL distros, in the same list. It is the tab that smgr starts with, next to Services.

Linux, Windows and WSL are built. WSL has not been run on Windows yet. The points under [To confirm on Windows](#to-confirm-on-windows) are checked with the
probe in `tools/processes`.

## Decisions (2026-12-28)

- **Three views, from the Alt+V menu.** *Apps*, the default, has one row for each app with the totals of its processes. *Tree* has the true
  parents. *Flat* is a plain list.
- **The command line is the last column**, shown when there is space for it.
- **Your own rights first on Windows and on Linux**, then UAC or sudo, under the Ask / Auto / Off setting that Services has. It is one setting, shared
  by the two tabs.
- **WSL is always read and changed as root when smgr runs on Windows.** A Windows user can run `wsl.exe -u root` without a password, so a question
  would protect nothing. The setting does not apply there.
- **Details has a button for the full details**, by one UAC prompt or sudo, when some were withheld.
- **No administrator process stays running** beside a normal smgr. Each elevated step is one short-lived process, as in Services.
- **Del includes the children.** The question lists how many there are, and its default button ends them all.

## Decisions (2026-12-30)

- **The tabs are a separate application, smgr, and not a part of termex, so that it can be run elevated as a whole.**

## Decisions (2026-12-31)

- **Elevation is for one action, or for all of smgr.** Single actions keep their own UAC prompt or sudo. To read or change much
  with the rights, smgr is [run elevated](smgr.md#running-as-administrator), by `--admin` or the restart command. Nothing reads
  the whole list elevated from a normal smgr.
- **An elevated smgr asks for nothing.** It offers no elevation, and says in its title what it is, however it was started.
- **WSL** has the rows, the reading and the ending described under [WSL on Windows](#wsl-on-windows).
- **Under sudo it is still your smgr.** `HOME` is set to the home folder of the user who ran sudo before anything reads a folder.

## The list

```
 CPU 23% · Memory 21.4 of 32 GB · Committed 31 of 43.5 GB · I/O 4 MB/s                                           View: Apps
 Find:
  Name                                   CPU %  Private     Disk     PID  Command line
  ▸ Visual Studio Code (14)                6.1   2.3 GB   1 MB/s    8120  Code.exe
► ▾ WSL                                    9.8   6.1 GB   3 MB/s   21904
    ▾ fedora                               9.2   3.4 GB   3 MB/s
        node server.js            :3000    6.3   410 MB        –    1822  node --inspect server.js --port 3000
        dotnet Termex.dll                  2.1   190 MB        –    2407  dotnet /srv/app/Termex.dll --new-tab
      Linux cache and system               0.6   2.7 GB
    svchost · Dnscache                     0.1    12 MB        –    2316  —
```

- **Name.** What is running rather than its host: `node server.js`, `dotnet Termex.dll`, `svchost · Dnscache`. The listening ports follow it.
- **CPU %** is the share of the whole machine. A process that uses a full core or more is coloured, since one core of 16 is only 6%.
- **Memory is several columns**, see [the quantities](#the-quantities).
- **Disk** is bytes read and written per second. Linux gives it for the user's own processes only, or to root. Windows counts all input and output there, with the network and
  pipes, so the column is named **I/O** on Windows.
- **Command line** takes the width that is left, and is dropped when that is under about 20 columns. A long one is cut at its end. An app's row has the
  command of its main process.
- **`—`** is a value the system withholds. `–` is no activity.
- Kernel threads are not listed.

**Apps.** The app of a process is its highest ancestor that is not a launcher. Explorer, shells, terminals, service managers and the init of a distro are
launchers: they would otherwise own everything. A parent counts only when it started before the child, as Windows reuses the PID of a parent that ended.

**Rows hold still.** The values refresh every two seconds. The order changes only when no key or click came for a few seconds, and never while a menu
or a question is open. The cursor and the marks follow the process (its system, PID and start time), not the row. An ended process stays, faint, for a few
seconds.

**Reading** happens only while the tab is shown, on a background thread. A failed read keeps the last list with a warning, as in Services.

## The quantities

Decided on 2026-12-30: this is a tool for technical people, so it shows more rather than less, and does not make one figure of several. Windows can end WSL because the *commit*
is at its limit while memory is free, and one memory value hides that.

| Column | Windows | Linux |
|---|---|---|
| Private | Private working set: what ending the process frees in RAM | Resident anonymous memory |
| Working set / Resident | All of its pages in RAM, the shared ones too | The same (RSS) |
| Commit | What Windows has promised it, in RAM or the page file. It counts against the limit | – (Linux has no limit by default) |
| Swap | – (not known for one process) | Its pages in swap |

- **The top line** has the memory in use and, on Windows, `Committed 22.8 of 43.5 GB`, coloured from 85% of the limit. Linux has the swap there.
- **System details** has the rest: the commit with its limit and peak, each page file with its size, use and peak, the kernel's pools and cache, and how much of the commit the processes
  account for. On Linux: cache, buffers, swap, commit, the time that programs waited for memory (`/proc/pressure/memory`), and how often the kernel ended a process for want of memory.
- **Details of a process** has all that the read gives: peaks, pools, page faults, handles, kernel and user time, priority and session, and what was read and written.
- **Columns** can be turned off and on in a menu. Those that do not fit are dropped from the least important, and the sort menu still has them.

## Keys

| Key | Action |
|---|---|
| typing, Ctrl+F | Find: every word must match the name, command line, user, PID or service. `:3000` matches a port |
| Enter | Details |
| ← / → | Collapse, expand |
| Space | Mark |
| Del | End, with its children |
| Shift+Del | Force to end, with its children |
| Alt+S / Alt+V | Sort menu / view menu |
| Alt+0 | Collapse or expand all |
| F5 | Read again now |
| F10 | Item menu: copy the command, PID, path or folder, go to the service |

Find searches the full command line even when the column is cut or not shown. The keys mean the same on every row. Del on the WSL row or on a distro
changes nothing: the message points to *Shut down* in the F10 menu, which asks first.

*Go to service* works for services of the system smgr runs on. For a WSL process seen from Windows, only the service's name is shown, as the Services
tab has no WSL support.

## Details

The full command line, program, working folder, user, parents, ports, threads, start time, and a short history of CPU and memory.

When something was withheld, there is a button: **Show all as administrator** on Windows, **Show all with sudo** on Linux.

- It is there only when something is missing. Details never asks for rights by itself, not even in Auto, and Off disables the button and says why.
- The elevated step checks the PID and the start time, reads that one process and exits. It can change nothing.
- It adds the command line, user, program and working folder, and on Linux the open files. Windows can still withhold parts of a protected process, and
  Details says so.
- The command line and the user are kept for the row and for Find until the process ends. Not done on Linux: what the
  button reads is in the dialog only. Values that change show the time they were read.

## Ending a process

- **The question** names the process and the number of its children: *End all 5*, *Only this one*, *Cancel*. It names the owner when that is not the user,
  and the distro for a WSL process.
- **Politely.** Linux sends SIGTERM, or SIGHUP to a process that ignores SIGTERM and not SIGHUP, as an interactive shell does. A Windows program with a window is asked to close it. Another Windows program can only be forced, and the question
  says so. When a process is still there after a few seconds, the message offers Shift+Del.
- **Explorer and the like** (`services`, `svchost`, `winlogon`) started nearly everything on Windows. For them *Only this one* is the first choice, and they are launchers in the
  Apps view.
- **The Explorer of the desktop is only restarted** (decided on 2026-12-30), as in Task Manager, since Windows is hardly usable without it. It is the process
  that owns the shell window, or the taskbar, and nothing is decided by its name: another Explorer is ended like any program. Del and Shift+Del ask
  *Restart* or *Cancel*. It is never ended as something that a chosen process started. Among several chosen, the others are ended first, elevation
  included.
  - It is checked and ended through one handle. An elevated smgr takes Explorer's token before the end, so that the new one has the user's normal
    rights, and ends nothing when that fails. It gets the variables of a new logon and not those of smgr, which it would pass on to every program. Refused means that Explorer has higher rights than smgr, and no elevation is offered.
  - Windows often starts it again by itself, so smgr waits three seconds for a new taskbar before it starts one. A second one would only open a
    folder window.
  - Once it is ended, nothing cancels the restart, and smgr does not quit before it is over.
- **The desktop and the taskbar** are never asked to close: they would show the dialog that shuts Windows down.
- **The right process.** The start time is compared immediately before each process is ended, in the elevated step too: a password can take a minute to
  type, and the PID may have a new owner by then. On Windows the check and the end use one handle. On Linux they use a pidfd where the step is our own
  code; the shell script used for sudo and WSL has a gap of microseconds.
- **Refused:** processes that Windows marks as critical. **Warned about:** a process that smgr itself runs inside.
- **Refused by the system:** one question for all that were refused, not one for each.
- The result is read from the list: which processes are gone, and which are not.

## Rights

| Where | How |
|---|---|
| Windows | A copy of smgr started by the `runas` verb, as `ServiceElevation` does. It accepts a fixed verb and a list of PIDs with start times |
| Linux | `sudo -n` first. When a password is needed, sudo gets the terminal (`ForegroundProgram`), and smgr never sees the password |
| WSL from Windows | `wsl.exe -u root`, always |

On Linux the button of Details runs a `/bin/sh` under sudo for the one process. It gets a constant script and then requests, as the
[WSL reader](#wsl-on-windows) does, and sends the text of the files of `/proc`, which the same code parses. A link's target has no NUL, so it is sent
as one line with its NULs and line breaks exchanged. Where `find` has no `-printf`, as in busybox, each link is read by `readlink`.

**Data from the administrator process.** The Services helper answers with an exit code. Here it has to send text, over a named pipe with a random name, one
connection and one answer. Smgr accepts data only from the process it started (`GetNamedPipeClientProcessId`), and the helper answers only the process
that started it. The text is untrusted like any other command line, and control characters are removed before it is drawn.

## WSL on Windows

Each distro has [a process list of its own](https://wsl.dev/technical-documentation/init/), and Windows sees only the virtual machine.

### Finding the distros

- **`wsl.exe` is called only while Windows lists a virtual machine** (`vmmemWSL` or `vmmem`). Without one no distro of WSL 2 runs, and a Windows
  without WSL has a `wsl.exe` that offers to install it. It is started by its full path in the system folder, with its input closed and a time limit.
- **Only running distros** are read (`--list --running --quiet`, every 10 seconds and on F5), so opening the tab starts none. The versions come from
  `--list --verbose`, read when a new name appears. The processes of a distro of WSL 1 are in the list of Windows already, so it is not read.
- Finding the distros and running a command in one is a part of its own, with no process knowledge. Services could later use it.

### Reading

- **A reader in each distro:** `wsl.exe -d <distro> -u root --cd / --exec /bin/sh -s`, which gets a fixed read-only script on its input. Nothing is
  installed, and no script text has to survive the quoting of a command line. It answers one request at a time and ends when its input closes, so
  it does not outlive smgr, even after a crash. Its own processes are not listed.
- **The answer is unambiguous.** `grep -H ''` puts the file's name before every line, so a process name with a line break cannot pass for another process.
  Only the start of a line is read as a name: a command line can contain the same text. Each answer ends with a random token of its request.
- **User names** are those of the distro's `/etc/passwd`.
- **Ports are read less often** than the rest. In a container with 26 processes on 2026-12-28 they took about 100 ms, and everything else 10 ms.
- **Nothing waits for a distro.** Windows is shown as soon as it is read, and each distro joins with its latest read. The rates of a distro are
  counted from the times of its own reads.
- **A slow or failed distro** has the message on its own row and is tried again after 30 seconds, or on F5. The last processes are not kept, as they would look current.
- **A distro may go to sleep.** An open reader can keep it awake, so it ends when the tab is hidden, and when nothing but the distro's own system
  processes is left in it: WSL's `/init`, systemd and its programs, the usual small services, and the unused login shell that WSL keeps open with systemd. The row then says *idle, not read*. WSL
  stops an idle distro within a minute, so one that still runs after 60 seconds is read again. F5 reads it at once.

### The rows

- **The WSL row is the process of the virtual machine** under the name WSL, at the top level of Apps and of Tree. `vmmemWSL` is taken, or else a single
  `vmmem` while a distro of WSL 2 runs. Its CPU, working set and commit are those of Windows. Its private memory is its working set, since all of it is
  free once WSL is shut down. Its disk value is the sum of the distros, as Windows counts none. Its menu keeps the copy commands of a process.
- **Below it are the distros**, each with the totals of its processes, and below a distro its apps or its tree. WSL is collapsed at first, as every app is,
  and a distro is expanded.
- **Linux cache and system** is what the working set and CPU of the virtual machine have beyond the private memory and CPU of all processes read. It is there
  when all running distros of WSL 2 were read and something is left. The memory left is both its private memory and its working set.
- **Nothing counts twice.** The totals of the top line are those of Windows, which include the virtual machine.
- **A message of a distro** is cut at the end of the name column, and Enter shows it in whole.
- **In Flat and in the results of Find** the processes of a distro have its name behind theirs, as `node server.js [fedora]`. Find also matches the name of the distro.
- **Enter** on a distro shows the figures of its Linux system, and on the WSL row the details of the virtual machine.

### Ending

- **Always as root and without a question about rights**, by the script that sudo gets on Linux, sent on the input of `/bin/sh -s` in the distro. The signal, the PIDs and the start times are
  its only arguments.
- **The question** names the distro and the owners there. A process of a distro is asked to end by a signal, so the rule about windows is for those of Windows only. Processes of
  Windows and of several distros can be ended together. PID 1 of a distro is never ended.
- **Del on the WSL row, a distro or the cache row** changes nothing and points to the F10 menu, which has *Shut down fedora…* (`wsl --terminate`) and *Shut down WSL…*
  (`wsl --shutdown`). Both ask first, and say that nothing in it gets a chance to save. No distro is read
  meanwhile, as a new reader would start it again, and the command goes on when smgr quits.

Smgr running inside Linux, WSL included, shows the processes of that system only.

## Code

| Part | Content |
|---|---|
| `src/Processes.Core` | The model, the reading of Windows and `/proc`, the names, the grouping into apps, ending, and the WSL part. No UI |
| `src/Processes.Tui` | The view: list, find, details, menus |
| `src/Smgr` | The application: the window, the session, the elevated step, the settings |

The rows use `ListRowStyle`, the find row `ListFindRow`, the menus `CommandPalette`. The parsing, names, grouping, order and the choice of what to end are pure and
tested without processes. The Linux reading and the script are tested against processes the test starts.

## Order of work

1. The probe on Windows, and changes to this design by its results.
2. The list, views, find and details, on Linux and Windows.
3. Ending processes, and the elevated steps.
4. WSL.
5. Later: *What is using this?* in the directory browser, for a file that cannot be deleted.

Steps 1 to 4 are built.

Not planned for now: network and GPU use of a process, and changing priorities.

## Measured on Windows (2026-12-29)

The first run of the probe, on Windows 11 (build 26300, 8 processors) from a normal account, with FedoraLinux-44 running:

- **The list** takes 4 ms for 292 processes, with the private working set of 290. The program's path is known for 290 too, without opening the process.
- **Command line and user** are known for 146 processes and withheld for 144. The session list gives no more users.
- **One UAC prompt** gives 285 command lines and all 291 users, with the debug privilege, which the elevated step therefore turns on. Without it 270 and 274.
  Reading and sending took 0.3 s, and both ends of the pipe could verify each other.
- **Three parents were younger than their children**, so the check for a reused PID is needed.
- **The reader** was ready after 1.1 s, then took 13 to 23 ms for 113 processes and 130 ms for the ports. It ended with its input, and also when its
  `wsl.exe` was killed. The Windows list is therefore shown first, and the distros join it.
- **The virtual machine** is `vmmemWSL`, a child of `vmwp.exe`. Its CPU is usable. Its disk counter is 0, so the disk value of the WSL row is the sum of the distros.

**The second run (2026-12-30)** read 298 processes in 6 ms, their command lines in 35 ms, and 89 processes of the distro in 27 ms. The containers in the distro were in use, so
it does not tell whether an open reader keeps a distro awake, or whether the distro stops after it. The design assumes that a reader does.

| The memory of WSL | First run | Second run |
|---|---|---|
| Working set of `vmmemWSL` | 1.8 GB | 5.3 GB |
| Commit of `vmmemWSL` | 13.8 GB | 8.8 GB |
| Used in Linux, with its cache | 11 GB | 7.4 GB |
| Private memory of its processes | 2.5 GB | 2.1 GB |

These are different things, and the row shows both values of Windows under their own names. *Linux cache and system* is what is left of the working set, and is not there when
the processes have more than that.

## To confirm on Windows

- Whether an open reader keeps a distro awake, and whether the distro stops after the reader ends (`--idle`).
- Whether the reader works in a small distro such as `docker-desktop`.
- Whether the pipe works when a different administrator account approves.
