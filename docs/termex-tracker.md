# termex remaining work

- List only remaining tasks. Remove each task when the work is complete and committed.
- Update this list whenever the plan changes.
- Put details of completed work in commit messages.
- Include other information only when it matters for future work and is not obvious from the code or its comments.

## Tasks

- Verify Windows terminal handoff with live undo, resize, console modes and interrupts.
- Replace the modal browser with the browser tab (see Directory browser tab in termex-design.md):
  - Folder listing and file operations in Shared.Core, with the hardened behaviour and tests of the current browser.
  - FileListView in Shared.Tui.
  - Tab contract and single-list browser tab in Termex; remove FileBrowser and the modal loop; update termex.md.
  - Remove the browser-only FileDialog code from the Terminal.Gui fork.
  - Columns for permissions and owner (Linux) and blocked status (Windows).
  - Split into two lists.
  - Copy and move between the lists, running while the user edits.
- Later: rebuild the file pickers on FileListView and drop the fork's remaining FileDialog changes.
