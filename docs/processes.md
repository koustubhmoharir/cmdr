# Processes

**Processes** is a tab of [smgr](smgr.md), and shows what is running. Run `smgr`, or choose the tab from smgr's Alt+T menu. The tab is available on Linux and on 64-bit Windows.
It lists the processes without the kernel's threads, and it has no file to save. On Windows the running [WSL](#wsl) distros and their processes are
in the list too.
The list is read every two seconds while the tab is shown. A failed read leaves the previous list on screen with a stale warning.

## The list

The top line shows the CPU use of all processes together, the memory in use, and:

- on Windows, **Committed**: the memory that Windows has promised, of its limit. It is coloured from 85% of the limit, and in the
  error colour from 95%. Then **I/O**.
- on Linux, **Swap** used, when there is swap, and **Disk**. **Waiting for memory** is added, coloured, when programs waited for
  memory for 1% or more of the last ten seconds.

Click the line, or choose **System details…** in the Ctrl+P commands, for the figures of the whole system.

| Column | Value |
|---|---|
| Name | What is running, such as `node server.js`, followed by the TCP ports it listens on |
| CPU % | Its share of the whole machine. It is coloured when the process uses at least a whole processor |
| Private | What ending the process would free |
| Resident (Linux), Working set (Windows) | All its pages in memory, the shared ones too |
| Commit (Windows) | What Windows has promised it, in memory or the page file |
| Swap (Linux) | Its pages in swap |
| Disk (Linux), I/O (Windows) | Bytes read and written per second. Windows counts all input and output, the network too |
| Read, Written | The same, apart. They are off until you turn them on |
| CPU time | The processor time since it started |
| Threads, Handles (Windows) | Their numbers |
| User | Its owner. An app line has that of its first process, with `…` when others have another |
| Started | The time today, else the date |
| PID | The process identifier |
| Command line | The program and its arguments, when the window is wide enough |

A dash `—` is a value the system withholds, and `–` is zero or none. Linux gives the disk use and some other values only for your own
processes. A process that has ended stays for a few seconds, faint. A collapsed line and an app line have totals. Pages that are
shared count in each process, so a total of them is more than what is in memory.

## Columns

**Columns…** in the Ctrl+P commands, or a right click on the headings, turns a column on or off. A dot marks those that are on,
and `no space` those of them that do not fit. The least important go first: Written, Read, Handles, Started, Threads, Swap,
CPU time, Command line, User, Working set or Resident, Disk or I/O, Commit, PID. Name, CPU %, Private and the column that the list
is sorted by stay. The choice is remembered. The sort menu also has the columns that are off or do not fit.

## Views

Choose a view with **Alt+V** or click **View** at the top right.

- **Apps**, the default, has one row for each app with the totals of its processes. Expand it to see them.
- **Tree** shows each process under its parent. A collapsed row has the totals of everything under it.
- **Flat** is a plain list.

The values change with every read, but the order holds while you use the list: it is sorted again three seconds after your last
key or click, and not while a menu or a dialog is open. The cursor stays with its process,
but a new order does not scroll the list after it, so you can keep watching the top.

## Find

Start typing, or press **Ctrl+F**. Every word must match the name, command line, program, user or service, or be the PID.
`:3000` finds a process that listens on a port whose number starts with 3000, and `:` alone any port.
The matches are a flat list, and the line above the key hints has their number and totals.

**Down** selects the first match. **Enter** and **Tab** move to the list. **Up** at the top of the list goes back to Find.
The menus, F5 and Ctrl+P work in Find too.
**Esc** in Find clears the text, and a second Esc closes it. **Esc** in the list clears and closes Find, and the cursor stays on the process.

## Details

Press **Enter** or double-click for all that is known of a process: what it is (command line, program, working folder, windows,
user, service, session), its numbers (PID, parents, start time, threads, handles, priority), its memory with the highest values,
its processor and disk use, ports, a short history of CPU and memory, and the open files. **Ctrl+C** copies all of it.

When the folder, files, program or command line is withheld, the dialog has a button **Show all with sudo**. It reads that
one process with sudo and shows the result in the same dialog. Nothing is asked for until you press it, and it is disabled
when sudo is off. Sudo is first tried without a password. When it needs one, it gets the terminal, and smgr never sees the
password.

**Sudo mode** in the Ctrl+P commands is the Ask, Auto and Off setting of [Services](services.md). To read the whole list
with the rights of root, [restart smgr with sudo](smgr.md#running-as-administrator).

## Windows

Details does not list open files. What Windows withholds shows `—`, and can be read as administrator.

Windows may ask through UAC for each such step. Smgr starts a short-lived copy of itself for it, which does that one thing
and exits. **UAC mode** in the Ctrl+P commands is the Ask, Auto and Off setting of [Services](services.md).

**Show all as administrator** in Details reads the command line, user, program and working folder of that one process. It is
there when one of them is withheld, and disabled when UAC is off. Nothing is asked for until you press it. What was read this
way is kept for the list, Find and the name until the process ends. The working folder is shown in the dialog only. To read
all of them, [restart smgr as administrator](smgr.md#running-as-administrator). Some values are withheld from an administrator
too.

## WSL

On Windows the list also has the running distros of WSL 2 and their processes. They are those of the Windows user that smgr runs as, so when another
account approved [Restart as administrator](smgr.md#running-as-administrator), they are that account's. The processes of a distro of WSL 1 are in
the list of Windows already. Smgr running inside Linux, WSL included, shows the processes of that system only.

A distro is read as root, without a question, and only while the tab is shown. Opening the tab starts no distro.

### The lines

- **WSL** is the process of the virtual machine, at the top level of Apps and Tree. Its CPU, working set, commit, threads and handles are those
  that Windows counts for it. **Private** is its working set, since all of it is free once WSL is shut down. **I/O**, **Read** and **Written**
  are the sums of the distros, as Windows counts none for the virtual machine. It is collapsed at first.
- **A distro** is below it, with the totals of its processes. It is expanded at first, and has its apps or its tree below it, as the view is.
- **Linux cache and system** is what the working set and CPU of the virtual machine have beyond the private memory and CPU of the processes of
  the distros. It is there when all distros are read and some memory is left.

A distro that is not read has no processes and no values, and says why behind its name:

- **reading…** until the first read of it ends.
- **idle, not read** when nothing but the distro's own system processes runs in it. It is left alone, so that WSL can stop it, and is read again
  after a minute when it still runs.
- **cannot be read**, with the message, which **Enter** shows in whole. It is tried again after half a minute.

**F5** reads an idle or failed distro at once. While a distro is not read, the marks and the expanded lines of its processes stay, and so does the
cursor, which waits on the distro's line.

In **Flat** and in the results of **Find** there are no lines of distros and no cache line. WSL is there as one process, and a process of a distro
has the distro behind its name, as `node server.js [fedora]`. Find also matches the name of the distro. The totals of the matches count the
processes of the distros only once when WSL is among the matches too.

The line below the list counts the processes of Windows and the distros together, and as apps those of Windows, WSL being one, and those of each
distro. The top line and **System details** are those of Windows, which include the virtual machine.

### Details

**Enter** on a distro shows the figures of its Linux system, on WSL the details of the virtual machine's process with a line for each distro, and
on the cache line how it is made up.

The details of a process of a distro are read as root, so there is no button to show more. **Open program folder** runs termex on the folder as
Windows shares it, such as `\\wsl.localhost\fedora\usr\bin`. **Copy program folder** and **Copy program path** copy the Linux path.

### Ending processes of a distro

They are ended as root, with the signals of Linux, so they have no need of a window and no administrator is offered for them. Processes of Windows
and of several distros can be marked and ended together. The question names the distro of a process and of each owner, and PID 1 of a distro
is never ended. The message about a process that still runs comes with the first read of its distro after the three seconds.

### Shutting down

WSL, a distro and the cache line are not ended like processes: **Space**, **Del** and **Shift+Del** say so, and with marked processes elsewhere,
**Del** acts on those. Their **F10** menu has **Shut down fedora…** (`wsl --terminate`) on a distro, and **Shut down WSL…** (`wsl --shutdown`) on
WSL and the cache line. Both ask first. Nothing in what is shut down gets a chance to save.

## Ending processes

**Del** ends a process and everything it started. **Shift+Del** forces them to end, so that they get no chance to save their work.
**Space** marks a process and moves down. Del and Shift+Del then act on the marked processes, wherever the cursor is. An app line stands for
its first process. **Esc** clears an open find first, and then the marks. In the field of Find, Space, Del and Shift+Del edit the text.

A question comes first. It names the process and says how many it started: **End all** ends them all, and **Only this one** leaves those
it started. With several marked processes it lists up to eight of them. It also names an owner who is not you, and warns when smgr runs
inside one of the processes. Only the processes that there were when the question was asked are ended. The first process of the system
on Linux, and Windows itself (PID 4) on Windows, cannot be ended here.

On Linux, **End** asks a process to stop (SIGTERM, or SIGHUP for a shell in a terminal, which ignores SIGTERM), and **Force to end** stops it (SIGKILL). When a process that was asked still runs after three
seconds, a message offers Shift+Del.

On Windows, **End** asks a program to close its windows, and **Force to end** terminates it. A program without a window cannot be
asked. When none of the chosen processes has one, the question is the one of forcing and says so, and when some have none, it says
how many are not asked. What a process started is not asked without a window either, as a program usually ends its own; when such a
process still runs after three seconds, the message offers Shift+Del. A process that Windows marks as critical is never ended,
since that would crash the machine. The message counts those, and those without a window.

The Explorer that runs the desktop and the taskbar is not ended. **Del** and **Shift+Del** on it ask to **restart** it, as Task Manager
does: the desktop and the taskbar go away for a moment, and its folder windows close. What it started keeps running. Among several marked
processes, the others are ended first and then Explorer is restarted. When it is below a process that is ended, it is left out, with what
is below it. Smgr run as administrator starts the new Explorer with your normal rights. Smgr waits for a restart to finish before it quits.
Another Explorer, which only shows folder windows, is ended like any program.

When Windows refuses, one question asks for an administrator for all the refused processes. It follows the Ask, Auto and Off
setting of [Services](services.md).

On Linux, when the system refuses, one question offers sudo for all the refused processes. It follows the Ask, Auto and Off setting of
[Services](services.md). Sudo is first tried without a password. When it needs one, it gets the terminal, and smgr never sees the password.

## Controls

| Key or gesture | Action |
|---|---|
| ↑ / ↓, wheel | Move the selection |
| PgUp / PgDn, Home / End | Move by a page or to either end |
| ← / → | Collapse, expand, or move to the parent or first child |
| Alt+0 | Collapse or expand all |
| Space | Mark, and move down |
| Del | End, with what it started |
| Shift+Del | Force to end, with what it started |
| Esc | Close the find, then clear the marks |
| Typing or Ctrl+F | Find |
| Enter or double-click | Details |
| Alt+S, or click a heading | Sort by a column. Choose it again to reverse |
| Right click on a heading | Turn columns on and off |
| Click the top line | System details |
| Alt+V, or click View | Choose the view |
| F5 | Read everything again now |
| F10 or right-click | Item menu: details, end, force to end, mark, copy the command line, name, PID, program path or program folder, open the program folder, expand or collapse, and [shut down](#shutting-down) a distro or WSL |
| Ctrl+P | Search the available commands |

**Open program folder** runs [termex](termex.md) on the folder in the same terminal: the termex beside smgr, or else the one on the `PATH`. Quit
termex to come back.

The command line, user, program, service and ports of a process are read every ten seconds. **F5** reads them at once.
