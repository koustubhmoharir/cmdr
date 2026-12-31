# termex remaining work

- List only remaining tasks. Remove each task when the work is complete and committed.
- Update this list whenever the plan changes.
- Put details of completed work in commit messages.
- Include other information only when it matters for future work and is not obvious from the code or its comments.

## Tasks

- Verify on Windows: Find in files (Alt+F) with the managed walk and read (marked NOT VERIFIED ON WINDOWS in ContentWalkManaged.cs), its speed on a large source tree, `.gitignore` matching without case, and opening a line row in the text editor and mdedit.
- Verify on Windows: the name find with the recent files above the results of Everything (a recent file is listed once, also when its letter case differs), and Alt+P.
- Verify Windows terminal handoff with live undo, resize, console modes and interrupts.
- Verify on Windows: the browser tab (typed paths, drive roots, Nerd Font icons), and rename (also case only) and delete of files, folders and links to folders through Shared.Core FileOperations.
- Verify on Windows: Del moves files, folders and links to folders to the Recycle Bin. An item too large for it, or on a drive without one, comes back in the end question. Shift+Del's permanent delete of a large folder (e.g. node_modules) is about as fast as `rd /s /q`.
- Verify on Windows: the Blocked column, Unblock (also of a read-only file and through a link), and copy and move (within a drive and between drives, read-only files, long paths, links, and that a copy keeps the download mark). The native calls are marked NOT VERIFIED ON WINDOWS in the code.
- Verify on Windows: Ctrl+Enter for Open with, right-click on the column headers, Automatic dates in the system format, and `settings.json` under `%LOCALAPPDATA%\termex`.
- Verify on Windows: stopping commands with Ctrl+C from a cmdr tab (the helper runs termex itself), closing a tab with running commands, and that a trust covers its folder in another letter case.
- Later: rebuild the file pickers on FileListView and drop the fork's remaining FileDialog changes.
