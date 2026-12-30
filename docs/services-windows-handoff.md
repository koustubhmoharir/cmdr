# Termex Services on Windows

## Windows implementation and verification

Windows support is implemented. See [Services](services.md#windows) for current behavior.
The original implementation brief follows for context. The Services and log tabs have since moved from termex into
[smgr](smgr.md), so what is said below of termex is true of smgr.

On Windows 11 Home Single Language (10.0.26300, x64) with .NET SDK 10.0.405,
read-only SCM discovery agreed with `Get-Service` on all 320 visible Win32 service names.
The reader's messages matched `Get-WinEvent` for BITS (7040), DPS (7031), MapsBroker (7023)
and RtkBtManServ (7011) at the same record IDs. Set
`CMDR_WINDOWS_EVENTS_SMOKE=1` to include that test on a machine with recorded BITS startup changes.
The portable project references System.Diagnostics.EventLog. The win-x64 publish uses the same
Termex executable for a single UAC action, with no separate helper installation.
Both `dotnet run` and the published executable rejected a malformed helper request.

The tests simulate service control, restart failures, authorization choices, cancellation,
event delivery across the history boundary and log clearing. Live control and real UAC
approval (including alternate administrator credentials) still need an authorized disposable
service. The Windows session used the ANSI test driver. Manual Windows Terminal checks and
Linux execution remain outstanding. The running Fedora WSL distribution had no .NET SDK.

## Original handoff

Give the Windows session this prompt.

> Read docs/services-windows-handoff.md and docs/services.md, inspect the existing Linux implementation, then implement and test Windows support for the same Services and Logvu tabs. Keep Linux working. Follow the repository's agent workflow with GPT-6.1 Terra at medium effort in place of Luna. Report the Windows configurations tested, what was simulated and any gaps.

**Check the checkout first.** The Linux implementation and this handoff are in the same commit. Verify that the Windows checkout includes `src/Services.Core`, `src/Services.Tui` and their test projects. Run these commands from the repo root in PowerShell.

```powershell
git status --short
git submodule status
dotnet --version
dotnet build src/Termex/Termex.csproj
```

Use the .NET 10 SDK and the repository's Terminal.Gui submodule. Check for the sibling file
`..\SheetKraft\agents\codex-subagent.md` (Linux path `/srv/devshare/projects/SheetKraft/agents/codex-subagent.md`).
The requested workflow assigns exploration, design and independent review to the primary agent. Delegate scoped implementation and targeted tests to Terra. Present the Windows design and plan before coding, especially any new privileged process or packaging decision. The user has approved the shared UX and requested Windows implementation in a Windows session.

## What to preserve

Read the [Services guide](services.md), [Termex workspace guide](termex.md) and [Logvu guide](logvu.md).
Linux already has a working F10 menu entry, a reusable non-file Services tab and a separate reusable Logvu tab per service. Windows was deliberately deferred. The Linux build and focused tests passed, including simulated authorization and journal processes. The Linux host had no running systemd manager. Live service changes and real password prompts remain unverified.

- Keep **Enter** for start, **Ctrl+C** for stop, **Ctrl+R** for restart, **F5** for list refresh and **Ctrl+L** or double-click for logs. The cmdr shortcut swap is already done. F5 in cmdr refreshes environment scripts for the next start. F5 in a service log loads older entries.
- Preserve stop/restart confirmation, single-service targeting, keyboard and mouse parity, clickable hints, palette, menus, colors, aligned columns and compact layouts. Keep the selected service stable across refreshes. A stale menu must never act on the replacement row.
- Keep normal browsing unprivileged. The accepted elevation modes are **Ask** by default, **Auto** for this workspace and **Off**. Keep the OS in charge of credentials. No embedded password dialog or PTY is needed.
- Limit scope to local service management and logs. Startup type is informational. No bulk changes, forced termination, remote management or startup-type editing.

## Integration map

| File or project | Windows work |
|---|---|
| `src/Services.Core/Systemd.cs` | Separate the shared model and a service-manager contract from Systemd. The existing virtual ListAsync and RunAsync methods are the starting point. Add a Windows implementation. |
| `src/Services.Tui/ServicesView.cs` and `ServicesView.Drawing.cs` | Reuse list, inputs and rendering. Make scope, elevation labels, actions and state capabilities platform-aware. Search for `.service`, `masked`, `Sudo` and `ServiceScope.User`. |
| `src/Termex/Workspace.cs` and `Workspace.Services.cs` | Both the menu and OpenServices have Linux guards. Select the backend once, keep it injectable, and preserve tab reuse, browser origin and exclusions from file operations. |
| `src/Termex/ServicesSession.cs` | Retain two-second visible polling, cancellation, stale snapshots and UI dispatch. Replace direct Systemd.Interactive and sudo decisions with platform-specific authorization handling. |
| `src/Termex/Program.cs` and `ForegroundActions.cs` | Linux hands the terminal to sudo. Keep that path for Linux. Windows authorization should use native UAC. |
| `src/Termex/JournalTab.cs` | Separate the reader from tab ownership. The current label slices off eight characters unconditionally. Remove that assumption before passing Windows names. Keep bounded delivery and cleanup on close. |
| `src/Logvu.Core/Store/JournalSource.cs`, `src/Logvu.Tui/JournalSession.cs`, `TimelineController.cs` and `LogvuHints.cs` | Reuse timeline, details, search, filters, copy, pause/follow, cursor deduplication and older-history requests. The current input is journalctl JSON. Introduce a common event representation or adapt Windows records at the boundary. |
| `Cmdr.slnx`, project files and publish scripts | Preserve the portable net10.0 build. Check Windows dependencies and any helper in both development and published builds. Avoid publishing or installing on the user's machine just to test packaging. |

## Suggested Windows implementation

These are proposals for the Windows session to validate. No Windows backend or UAC helper has been implemented yet.

### 1. Discover services and control one by name

Use the local Service Control Manager (SCM). Assess [EnumServicesStatusExW](https://learn.microsoft.com/en-us/windows/win32/api/winsvc/nf-winsvc-enumservicesstatusexw) for bulk discovery of active and stopped Win32 services, excluding drivers. Use the stable service name with case-insensitive comparison for identity, display the friendly name as well and search both. Hide the Linux System/User switch. Handle inaccessible configuration, missing descriptions, shared PIDs and unknown uptime without losing rows. Avoid querying every service's static metadata every two seconds.

Represent running, stopped, paused and pending states accurately. A stopped service alone does not establish failure. Decide how to surface confirmed failures and what the Failed filter means on Windows. Respect disabled startup, accepted controls and transitions. A restart must observe the stop before starting. Report timeouts and partial failures. If stop succeeded but start failed, say so and refresh. Do not automatically stop dependent services. See [Stopping a Service](https://learn.microsoft.com/en-us/windows/win32/services/stopping-a-service).

### 2. Elevate only the approved operation

Try the action with the current token. On access denial, apply Ask, Auto or Off. Auto can still trigger UAC for each new process. Distinguish user cancellation from access denial and service errors. Avoid retrying an already completed phase of a restart.

Evaluate a short-lived helper launched through the Windows [runas verb](https://learn.microsoft.com/en-us/windows/win32/shell/launch). Restrict it to a fixed operation and one exact service identity. Revalidate inputs in the elevated process. Avoid a general shell, arbitrary program execution, credential handling or a persistent privileged agent. Decide how to return structured results, including partial completion. If using IPC, review [named pipe access control](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights) and verify the peer. Test both same-account approval and credentials for a different administrator. Verify executable resolution with dotnet run and the published single-file app.

### 3. Supply service events to Logvu

Use [Windows Event Log queries and subscriptions](https://learn.microsoft.com/en-us/windows/win32/wes/consuming-events). First inspect actual SCM System-channel records on the target Windows version. Match structured fields and verified service identities. Application providers can have different names from their services. Include application events only where the association is reliable. Label the channel and provider and explain limited coverage or missing access. Avoid matching arbitrary message substrings or assuming English message text.

Keep the most recent 500 entries initially, follow while hidden, load older pages on F5 and retain up to 10,000 entries per tab. Preserve timestamps, severity, multiline messages and structured details. Choose stable event identities across channels. Test the transition from history to live subscription, duplicate delivery, log clearing, missing message resources and reader disposal. If elevated log access is needed, scope it to the selected source and end the reader on tab close or host exit.

## Verification and completion

Start with fake managers, event fixtures and simulated UAC results. Existing `tests/Termex.Tests/ServicesTabTests.cs` tests explicitly return on non-Linux hosts. Add Windows coverage and move shared behavior into platform-independent tests. Check the service menu, selection after polling, stale actions, disabled and pending services, dependent-service refusal, restart partial failure, Ask/Auto/Off, UAC cancellation, log reuse, history, search and cleanup.

```powershell
dotnet test tests/Services.Core.Tests
dotnet test tests/Services.Tests
dotnet test tests/Termex.Tests --filter "FullyQualifiedName~ServicesTabTests|FullyQualifiedName~ForegroundTests"
dotnet test tests/Logvu.Core.Tests --filter "FullyQualifiedName~JournalSourceTests"
dotnet test tests/Logvu.Tests --filter "FullyQualifiedName~JournalSessionTests"
dotnet run --project src/Termex
```

Include new Windows test classes in the filters. In Windows Terminal, compare read-only discovery with Get-Service, inspect a known service's events against Event Viewer, and try narrow and wide layouts, light and dark colors, mouse actions and keyboard navigation. Use only an authorized disposable test service for live start, stop, restart and elevation tests. Never interrupt a production service for verification. Check that Termex stays responsive and no reader or helper survives closing its tab.

Verify a win-x64 publish to a temporary output folder. Recheck Linux builds and focused tests where available. Update [services.md](services.md), [termex.md](termex.md) and [logvu.md](logvu.md) with actual Windows behavior, limits and any new dependency. Record what was verified on Windows separately from simulated tests.
