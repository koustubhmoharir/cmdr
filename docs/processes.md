# Processes

Choose **Processes** from the Alt+T workspace menu to see what is running. The tab is available on Linux.
It lists the processes without the kernel's threads, and it has no file to save.
The list is read every two seconds while the tab is shown. A failed read leaves the previous list on screen with a stale warning.

## The list

The top line shows the CPU and disk use of all processes together and the memory in use.

| Column | Value |
|---|---|
| Name | What is running, such as `node server.js`, followed by the TCP ports it listens on |
| CPU % | Its share of the whole machine. It is coloured when the process uses at least a whole processor |
| Memory | What ending the process would free |
| Disk | Bytes read and written per second. `–` is no activity |
| PID | The process identifier |
| Command line | The program and its arguments, when the window is wide enough |

A dash `—` is a value the system withholds. Linux gives the disk use and some other values only for your own processes.
A process that has ended stays for a few seconds, faint.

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

Press **Enter** or double-click for the full command line, program, working folder, user, start time, threads, service, ports,
parents, a short history of CPU and memory, and the open files. **Ctrl+C** copies all of it.

## Controls

| Key or gesture | Action |
|---|---|
| ↑ / ↓, wheel | Move the selection |
| PgUp / PgDn, Home / End | Move by a page or to either end |
| ← / → | Collapse, expand, or move to the parent or first child |
| Alt+0 | Collapse or expand all |
| Typing or Ctrl+F | Find |
| Enter or double-click | Details |
| Alt+S, or click a heading | Sort by a column. Choose it again to reverse |
| Alt+V, or click View | Choose the view |
| F5 | Read everything again now |
| F10 or right-click | Item menu: details, copy the command line, name, PID or program path, open the program folder |
| Ctrl+P | Search the available commands |

The command line, user, program, service and ports of a process are read every ten seconds. **F5** reads them at once.
