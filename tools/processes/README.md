# Processes probe

Answers the open questions of the [processes design](../../docs/processes-design.md) on Windows. It reads only, and prints counts, sizes, times and the
names of the distros: no command lines, users or process names. The only processes it ends are its own readers. It starts no stopped distro.

In PowerShell, not as administrator, with a distro running:

```powershell
dotnet run --project tools/processes -- --uac
dotnet run --project tools/processes -- --idle
```

- `--uac` asks for administrator rights once, and reads what Windows withheld.
- `--idle` finds out whether an open reader keeps a distro awake. It takes about three minutes, and only says something when no terminal or program is open in WSL.

Without options it does the rest only. On Linux it tests the reader script on the system it runs on. It is not a part of any application, and can be
deleted when the Processes tab is done.
