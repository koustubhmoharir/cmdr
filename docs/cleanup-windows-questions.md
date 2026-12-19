# Cleanup on Windows: what to find out

For a session on a Windows machine. [cleanup-design.md](cleanup-design.md) describes the tool. The Linux part is being built;
the answers here decide how `ICleanupPlatform` is done on Windows, and which categories exist there.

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

## 2. Is an item in use?

Linux reads `/proc`. Windows has no such list for a normal user, so compare these on a folder of 10,000 files, with one file
open in another process in each way: for reading with full sharing, for writing, mapped, as a running `.exe`, as a loaded
`.dll`, and the folder as a current directory.

- **Restart Manager** (`RmStartSession`, `RmRegisterResources`, `RmGetList`): which of these does it see, how long does it take
  for 1, 100 and 10,000 files, does it work without elevation, and does it start or stop anything?
- **Opening with `DELETE` access and no sharing** (`CreateFile`): which does it see, and how long does it take? Does it disturb
  the other process, which may try to open the file at that moment?
- **Renaming the folder** in place: does it fail in each case? It changes the tree, so it is only for comparison.
- Which of these cases stop the deletion itself, so that nothing is lost even when a check misses them?

## 3. Sizes, links and times

- The space that deleting gives back: compare `GetCompressedFileSize`, `FILE_STANDARD_INFO.AllocationSize` and the change of free
  space, for a small (resident), a sparse and a compressed file, and for a hard link with another name outside the folder.
- Speed: a walk of 100,000 files with `FileSystemEnumerable`, and with `GetFileInformationByHandleEx` (`FileIdBothDirectoryInfo`),
  which may give sizes, times and ids without opening each file. With Defender on, as usual.
- The change time (`ChangeTime` in `FILE_BASIC_INFO`): is it set by a copy that keeps the write time, as `ctime` is on Linux?
  Build output needs this.
- Is the write time of a folder updated when an entry in it is added or removed? On ReFS or a Dev Drive too, if there is one.
- Identity: volume serial and file id (`FileIdentity` in Shared.Core) before and after a file is replaced.

## 4. Safety

- Links: symbolic links, junctions, mount points, and OneDrive files that are only online. How is each told apart from a
  plain file or folder, without opening it or causing a download?
- Read-only files, paths over 260 characters, names that end in a dot or a space, and reserved names such as `nul`.
- Ownership: is the owner of files in `%TEMP%` the user, or the Administrators group after an elevated install?
- Is a process id used again quickly? `MSBuild<pid>` folders rely on the process having ended.

## 5. The rest

- `git check-ignore -z --stdin` and `git ls-files -z`: do they take Windows paths, and is the letter case of the drive a problem?
- What WSL or a dev container sees of the same folders, and what Windows sees of theirs: can a process on the other side have a
  file open that the checks above miss?
