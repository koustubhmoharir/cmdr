# Cleanup on Windows: what to find out

[Cleanup design](cleanup-design.md) describes the shared scanner. Windows uses the checks below. Questions without
a recorded result remain open. [Cleanup on Windows](cleanup.md#windows) lists the enabled categories and limitations.

**Rules.** Look only: delete, move and change nothing outside a folder made for the test, such as `C:\temp\cleanup-probe`. Run
as the normal user, not elevated. Write the answers under each question with the command or code used, the numbers, and the
Windows and .NET versions. Say what was measured and what was only read. Do not write names or contents of private files.

## 1. What takes space

For each place: does it exist, its size, the number of entries, the oldest and the newest write time, and the pattern of the
names. What makes it again, and what does it cost to lose it?

- `%TEMP%` (`%LOCALAPPDATA%\Temp`): the ten largest groups of names. In particular `MSBuildTemp*`, `go-build*`, `VBCSCompiler`,
  `.net` (single-file apps unpack to `%TEMP%\.net`), Vitest caches, test repositories, installers and crash dumps.
- `%LOCALAPPDATA%\NuGet\v3-cache` and `plugins-cache`, `%USERPROFILE%\.nuget\packages`, `%LOCALAPPDATA%\npm-cache`,
  `%LOCALAPPDATA%\go-build` (or `go env GOCACHE`), `%LOCALAPPDATA%\pnpm`, `%LOCALAPPDATA%\pip\Cache`, `%LOCALAPPDATA%\ms-playwright`.
- `%LOCALAPPDATA%\CrashDumps`, Visual Studio caches (`%LOCALAPPDATA%\Microsoft\VisualStudio`, `.vs` folders), IIS Express logs.
- Build output and test output of the repositories: which folders hold them, and their names.
- Claude's scratch folders and logs, if it runs there.
- .NET debugger pipes: on Windows they are named pipes, not files. Confirm that nothing is left in `%TEMP%`.

### Windows temporary folder inventory, 2026-12-20

On Windows 10.0.26300 with .NET SDK 10.0.405, a non-elevated, read-only inventory found about 13.56 GiB
across 57,900 files. There were 217 enumeration or allocation errors. The total is a lower bound.
The following figures are from a separate run of `CleanupScan.Run` with the Windows temporary folder
categories enabled. They include directory allocation and can differ from the file-only inventory.
Producer identification is based on folder structure and filenames.

| Observed group | Count | Allocated MiB | Scan result |
|---|---:|---:|---|
| Visual Studio installer extractions | 54 | 9,547.2 | 31 idle for three days, 23 recent |
| Virtual machine swap | 1 | 2,468.0 | Protected, no deletion override |
| Visual Studio and Windows SDK packages | 99 | 1,304.2 | Recent |
| Visual Studio bootstrapper and VS Code installer files | 4 | 321.1 | Recent |
| Excel and Remote Desktop diagnostic files | 14 | 249.3 | 3 in use, 11 recent |

The random folder name alone does not identify an installer. Each of the 54 copies contained
`setup.exe`, `vs_installer.exe`, `vs_installer.version.json`, `VSInstallerElevationService.exe`,
`vswhere.exe` and `resources`. The package cache contained both Microsoft.DiagnosticsHub and
Microsoft.VisualStudio packages with 20-hex suffixes, alongside two Windows SDK installer trees.
The swap disk is consistent with virtual machine use. Its owning process was not established.

### Why the Visual Studio installer copies recur

On December 20, `schtasks /query /tn "\Microsoft\VisualStudio\Updates\BackgroundDownload" /xml`
showed a three-hour trigger for the Visual Studio Installer background downloader. The 08:04:58 run
was followed by a new extraction at 08:05:12 local time. During the 11:04:58 run a 55th folder
appeared at 11:05:20. In both cases, the corresponding `dd_BackgroundDownload_*` log recorded a
child command running `resources\app\ServiceHub\Services\Microsoft.VisualStudio.Setup.Service\BackgroundDownload.exe`
inside that exact folder. All 55 copies had this executable and reported file version `4.13.39.59135`.

This identifies the source of the two observed extractions. A background download does not establish
that an IDE update was applied. The logs did not explain why old extractions remained.

## 2. Is an item in use?

Linux reads `/proc`. Windows has no such list for a normal user, so compare these on a folder of 10,000 files, with one file
open in another process in each way: for reading with full sharing, for writing, mapped, as a running `.exe`, as a loaded
`.dll`, and the folder as a current directory.

- **Restart Manager** (`RmStartSession`, `RmRegisterResources`, `RmGetList`): which of these does it see, how long does it take
  for 1, 100 and 10,000 files, does it work without elevation, and does it start or stop anything?
- **Opening with `DELETE` access and no sharing** (`CreateFile`): which does it see, and how long does it take? Does it disturb
  the other process, which may try to open the file at that moment?
  Measured on Windows NT 10.0.26300.0, .NET SDK 10.0.405, normal user, using a newly created temporary file: P/Invoke `CreateFile(path, DELETE /* 0x10000 */, 0 /* no sharing */, NULL, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, NULL)` succeeded when closed (1.1244 ms), and failed with error 32 (`ERROR_SHARING_VIOLATION`) with a .NET read handle shared for read/write/delete (0.1507 ms), a write handle with the same sharing (0.1334 ms), and an active `MemoryMappedFile.CreateFromFile` view (0.1725 ms). These are individual calls, with handles in the probing process, not a benchmark or a separate-process test; the mapped case also kept its backing handle open. Running image, DLL, cwd, concurrent disruption, deletion behavior and 10,000-file timings remain unmeasured.

- **Renaming the folder** in place: does it fail in each case? It changes the tree, so it is only for comparison.
- Which of these cases stop the deletion itself, so that nothing is lost even when a check misses them?

## 3. Sizes, links and times

- The space that deleting gives back: compare `GetCompressedFileSize`, `FILE_STANDARD_INFO.AllocationSize` and the change of free
  space, for a small (resident), a sparse and a compressed file, and for a hard link with another name outside the folder.
- Speed: a walk of 100,000 files with `FileSystemEnumerable`, and with `GetFileInformationByHandleEx` (`FileIdBothDirectoryInfo`),
  which may give sizes, times and ids without opening each file. With Defender on, as usual.
- The change time (`ChangeTime` in `FILE_BASIC_INFO`): is it set by a copy that keeps the write time, as `ctime` is on Linux?
  Build output needs this.
  Measured with `GetFileInformationByHandleEx(FileBasicInfo)` on the temporary file: setting its write time to 2000-01-01 UTC advanced change time from 2026-12-19T21:43:16.6362143Z to 2026-12-19T21:43:16.8079262Z. A subsequent PowerShell `Copy-Item` preserved the 2000 write time and the copy reported the same change time as the source (2026-12-19T21:43:16.8079262Z). This single copy does not establish general copy behavior; the copy was immediate and needs a delayed repeat.

- Is the write time of a folder updated when an entry in it is added or removed? On ReFS or a Dev Drive too, if there is one.
- Identity: volume serial and file id (`FileIdentity` in Shared.Core) before and after a file is replaced.

The WindowsTreeUsageTests fixture on this machine measured a file of 8,192 bytes. A link outside the
selection reduced its counted allocation to zero. With both names inside, the allocation was counted once.
The volume serial and file index matched `FileIdentity.TryGet` after correcting the native FILETIME alignment.

## 4. Safety

The junction test used `mklink /J junction target` in a new temporary folder. Measuring the junction
reported one link, marked the result unreadable and did not visit the file in the target.

- Links: symbolic links, junctions, mount points, and OneDrive files that are only online. How is each told apart from a
  plain file or folder, without opening it or causing a download?
- Read-only files, paths over 260 characters, names that end in a dot or a space, and reserved names such as `nul`.
- Ownership: is the owner of files in `%TEMP%` the user, or the Administrators group after an elevated install?
- Is a process id used again quickly? `MSBuild<pid>` folders rely on the process having ended.

## 5. The rest

- `git check-ignore -z --stdin` and `git ls-files -z`: do they take Windows paths, and is the letter case of the drive a problem?
  Measured on Windows NT 10.0.26300.0, Git 2.53.0.windows.3, .NET SDK 10.0.405: `git -C C:\Work\cmdr ls-files -- 'C:\Work\cmdr\docs\cleanup-windows-questions.md'` and the same path with lowercase `c:` both returned the tracked relative path. `git -C C:\Work\cmdr check-ignore -v -- 'C:\Work\cmdr\bin\probe'` and lowercase `c:` both matched `.gitignore`'s `[Bb]in/` rule. The WindowsPlatformTests fixture also exercised `check-ignore -z --stdin` and `ls-files -z` with relative paths. It verified that a tracked file inside an ignored folder still protects the folder when its case differs.
- What WSL or a dev container sees of the same folders, and what Windows sees of theirs: can a process on the other side have a
  file open that the checks above miss?
