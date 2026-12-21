# Services

On Linux, choose **Services** from the F10 workspace menu to manage local systemd services.
Open it again to return to the same tab. The tab has no file to save. Closing it leaves services
running and does not undo requests already accepted by systemd.

The list starts in **System** scope. Press `s` or click the scope to switch to your own **User**
manager. Termex reads the installed unit files and the units loaded by the manager every two seconds
while the tab is visible. A failed refresh leaves the previous list on screen with a stale warning.
The selection follows the service name through refreshes and sorting.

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
| s, or click System / User | Switch scope |
| / or Ctrl+F, or click the filter | Match every word in the name or description, ignoring case |
| Enter or Esc in the filter | Return to the list |
| Esc in the list, or click × | Clear the filter |
| o, or click a heading | Sort by a column. Choose it again to reverse |
| i, or click the detail line | Show service information |
| c | Copy the full unit name |
| Enter | Start the selected service |
| Ctrl+C | Stop after confirmation |
| Ctrl+R | Restart after confirmation |
| Ctrl+L or double-click | Open or return to the service's journal in Logvu |
| F5 | Refresh immediately |
| Shift+F10 or right-click | Open the service menu |
| Ctrl+F1 | Search the available commands |

The bottom key labels are clickable. Service actions target a single unit. While a request is pending,
you can browse the list and open logs. A successful privileged request means systemd accepted the job.
Watch the state column for the result. The service manager can apply its own dependency rules.

## Sudo

Run Termex as your usual user. System service actions first use your existing privileges.
If the manager requires authorization, the default **Ask** mode offers Cancel, Once or Auto.
Choose Once to authorize a single sudo attempt. Auto enables automatic attempts for the rest of this
workspace session. Change the mode by clicking Sudo or choosing **Sudo mode** in the command palette.
**Off** prevents new sudo calls. It leaves already open privileged log readers running until you close them.
User services never use sudo.

Termex tries non-interactive sudo first. When a password is required, Termex gives sudo the terminal
and restores the workspace after it exits. Sudo handles authentication, permission checks and credential
expiry. Termex does not collect passwords. Cancelling the prompt returns to the workspace.
Interactive authentication needs a terminal driver that can release the terminal.
For continuing log readers Termex runs `sudo -v` at the prompt, then retries the reader without a prompt.
A policy that disallows credential caching may prevent this from working.

## Journal tabs

Termex requests the last 500 journal entries for the selected unit and follows new entries, even when
another tab is visible. Each scope and unit has its own tab. Use **Logs with sudo** from the system
service menu to explicitly request elevated access if entries are missing. A privileged reader has
`[sudo]` in its tab title.

Use [Logvu's timeline controls](logvu.md) to inspect events. Enter opens details, Esc returns,
`/` searches, `f` filters and End resumes following. **F5** loads up to 500 older entries at a time.
Search and filtering operate on retained entries. Each tab holds up to 10,000 entries in memory,
discarding the oldest as new entries arrive. Close the tab to end the reader.

These tabs use the local journal. For applications that write separate log files, open their usual
Logvu configuration. The Linux integration uses `/usr/bin/systemctl`, `/usr/bin/journalctl` and,
when requested, `/usr/bin/sudo`.
