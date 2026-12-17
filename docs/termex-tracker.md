# termex remaining work

- List only remaining tasks. Remove each task when the work is complete and committed.
- Update this list whenever the plan changes.
- Put details of completed work in commit messages.
- Include other information only when it matters for future work and is not obvious from the code or its comments.

## Tasks

- Find in files (design: "Find in files" in termex-design.md):
  1. Shared.Core `GlobRules`: globs and `.gitignore` files, with tests.
  2. Shared.Core `ContentSearch`: parallel walk and read (libc on Linux), prefilters, `SearchPattern` matching, snapshots, cap, with tests and a check against `rg` counts.
  3. Shared.Tui: file and line rows in `FindRows` and the content mode of `FileListView`.
  4. Termex: Alt+F, the find area's rows and toggles, preview and editors at a line, palette, termex.md.
  5. Verify on Windows: the managed walk and read, and their speed.
- Verify Windows terminal handoff with live undo, resize, console modes and interrupts.
- Verify on Windows: the browser tab (typed paths, drive roots, Nerd Font icons), and rename (also case only) and delete of files, folders and links to folders through Shared.Core FileOperations.
- Verify on Windows: Del moves files, folders and links to folders to the Recycle Bin. An item too large for it, or on a drive without one, comes back in the end question. Shift+Del's permanent delete of a large folder (e.g. node_modules) is about as fast as `rd /s /q`.
- Verify on Windows: the Blocked column, and copy and move (within a drive and between drives, read-only files, long paths, links, and that a copy keeps the download mark). The native calls are marked NOT VERIFIED ON WINDOWS in the code.
- Verify on Windows: Ctrl+Enter for Open with, right-click on the column headers, Automatic dates in the system format, and `settings.json` under `%LOCALAPPDATA%\termex`.
- Verify on Windows: stopping commands with Ctrl+C from a cmdr tab (the helper runs termex itself), closing a tab with running commands, and that a trust covers its folder in another letter case.
- Later: rebuild the file pickers on FileListView and drop the fork's remaining FileDialog changes.
