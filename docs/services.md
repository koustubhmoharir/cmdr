# Services

**Services** is a tab of [smgr](smgr.md), which manages local Windows or Linux services. Run `smgr services`, or choose the tab from
smgr's Alt+T menu. Quitting smgr leaves services running and does not undo accepted requests.
Press **3** to include stopped services and **/** to filter by name. The list refreshes every two seconds
while visible. A failed refresh leaves the previous list on screen with a stale warning.
The selection follows the service name through refreshes and sorting.

Find works like the directory browser. Press **Down** in Find to select the first result.
Press **Up** at the top of the list, even if there are no matches, to resume editing at the
previous caret position. **Tab** moves between Find and the list without changing the selection.
The current row stays bold, with the service name highlighted while the list has focus.
Typing in the list continues the search unless the key is a service shortcut.

## Windows

Smgr lists local Win32 services visible to your account, including per-user instances. Drivers are excluded.
Search by service name, display name, description or publisher. Press **i** for details. Windows may restrict
configuration access, several services may share a PID, and process age cannot reliably indicate
service uptime. Startup, description and publisher are cached for five minutes. Startup type is read-only.

To group services by vendor, press **3** for All and click **Publisher** or press **o** and choose
**Publisher**. The column appears at 100 columns or wider. The details view also shows the publisher.
Smgr reads the company name from the local executable's version information. For services hosted
by svchost.exe, it reads the registered service DLL instead. A dash means the information was
unavailable. Companies supply this text themselves. It does not verify the file's digital signature.

**Live** includes running, paused, changing and failed services. **Failed** shows stopped services
whose last Win32 exit code was neither success nor 1077 (no start attempt since boot).
Disabled services cannot start or restart. Stop is available only when the service accepts it.
Smgr asks before stopping or restarting and leaves dependent services alone. A restart waits for
the service to stop before starting it again. Each transition has a 30-second wait limit.
Check the refreshed state after a timeout or a partial restart.

Smgr tries your current permissions first. Click **UAC** or choose **UAC mode** in the command palette.
**Ask** offers Cancel, Once or Auto after access is denied. **Auto** requests elevation as needed
until smgr closes. **Off** keeps requests under your current account. Windows can prompt each time.
Only a short-lived copy of smgr runs as administrator for the selected service and action.
It checks the service again and returns the result by exit code. Smgr never asks for a password.

**Ctrl+L** opens a Logvu tab for that service. The reader checks the local System log every two seconds
with your existing permissions. It includes Service Control Manager events 7011 (timeouts), 7023 and 7031 (errors and
unexpected termination) and 7040 (startup changes) when structured data identifies the exact service
name. Ordinary starts and stops, display-name-only records and application logs are outside this coverage.
An empty tab can mean there are no matching records. Close and reopen the tab if the log is cleared.
The history limits and [timeline controls](#journal-tabs) below apply on both platforms.

## Linux

The list starts in **System** scope. Press **0** or click **Scope** to choose between **System**
and your own **User** manager. Smgr reads the installed unit files and the units loaded by the manager.
An [elevated smgr](smgr.md#running-as-administrator) cannot ask your own manager as root, and the User scope says so.

**Live** includes active, changing and failed units. **Failed** isolates failures. **All** also
shows stopped services. To start a stopped service, press **3**, type **/** and part of its name,
press Enter to finish filtering, and press Enter again to start it. A masked service cannot start.
Startup shows the systemd unit file state, independent of whether the service is running. An active
service can have no main PID, for example a completed oneshot unit that remains active.

## Controls

| Key or gesture | Action |
|---|---|
| ↑ / ↓ or j / k, wheel | Move the selection |
| PgUp / PgDn, Home / End or g / G | Move by a page or to either end |
| 1 / 2 / 3, or click Live / Failed / All | Change the list |
| 0 or s, or click Scope | Open the scope menu on Linux |
| / or Ctrl+F, or click Find | Open the Find row. Each word must match somewhere in the service details, ignoring case |
| Enter in Find | Focus the list without starting a service |
| Esc in Find or the list | Clear the query. Press again while empty to close Find |
| Click × | Clear and close Find immediately |
| o, or click a heading | Sort by a column. Choose it again to reverse |
| i, or click the detail line | Show service information |
| c | Copy the full service name |
| Enter | Start the selected service |
| Ctrl+C | Stop after confirmation |
| Ctrl+R | Restart after confirmation |
| Ctrl+L or double-click | Open or return to the service's logs in Logvu |
| F5 | Refresh immediately |
| F10 or right-click | Open the service menu |
| Ctrl+P | Search the available commands |

The bottom key labels are clickable. Service actions target a single unit. While a request is pending,
you can browse the list and open logs. A successful privileged request means systemd accepted the job.
Watch the state column for the result. The service manager can apply its own dependency rules.

## Sudo

Smgr run as your usual user first uses your existing privileges for System service actions.
If the manager requires authorization, the default **Ask** mode offers Cancel, Once or Auto.
Choose Once to authorize a single sudo attempt. Auto enables automatic attempts until smgr
closes. Change the mode by clicking Sudo or choosing **Sudo mode** in the command palette.
**Off** prevents new sudo calls for the actions and logs of the tabs. It leaves already open privileged log readers running until you close them.
User services never use sudo. To do everything as root,
[restart smgr with sudo](smgr.md#running-as-administrator): an elevated smgr has none of this, and asks for nothing.

Smgr tries non-interactive sudo first. When a password is required, smgr gives sudo the terminal
and takes it back after it exits. Sudo handles authentication, permission checks and credential
expiry. Smgr does not collect passwords. Cancelling the prompt returns to smgr.
Interactive authentication needs a terminal driver that can release the terminal.
For continuing log readers smgr runs `sudo -v` at the prompt, then retries the reader without a prompt.
A policy that disallows credential caching may prevent this from working.

## Journal tabs

Smgr requests the last 500 matching entries for the selected service and follows new entries, even when
another tab is visible. Each scope and service has its own tab. On Linux, use **Logs with sudo** from the system
service menu to explicitly request elevated access if entries are missing. A privileged reader has
`[sudo]` in its tab title.

Use [Logvu's timeline controls](logvu.md) to inspect events. Enter opens details, Esc returns,
`/` searches, `f` filters and End resumes following. **F5** loads up to 500 older entries at a time.
Search and filtering operate on retained entries. Each tab holds up to 10,000 entries in memory,
discarding the oldest as new entries arrive. Close the tab to end the reader.

These tabs use the local journal. For applications that write separate log files, open their usual
Logvu configuration. The Linux integration uses `/usr/bin/systemctl`, `/usr/bin/journalctl` and,
when requested, `/usr/bin/sudo`.
