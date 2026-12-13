# termex remaining work

- List only remaining tasks. Remove each task when the work is complete and committed.
- Update this list whenever the plan changes.
- Put details of completed work in commit messages.
- Include other information only when it matters for future work and is not obvious from the code or its comments.

## Tasks

- Verify Windows terminal handoff with live undo, resize, console modes and interrupts.
- Verify on Windows: rename (also case only) and delete of files, folders and links to folders through Shared.Core FileOperations.
- Replace the modal browser with the browser tab (see Directory browser tab in termex-design.md):
  - Tab contract and single-list browser tab in Termex; remove FileBrowser and the modal loop; update termex.md. Measure idle CPU with the list showing, and check the mouse and Nerd Font icons in a real terminal.
  - Remove the browser-only FileDialog code from the Terminal.Gui fork.
  - Columns for permissions and owner (Linux) and blocked status (Windows).
  - Split into two lists.
  - Copy and move in Shared.Core and between the lists, running while the user edits.
- Later: rebuild the file pickers on FileListView and drop the fork's remaining FileDialog changes.
