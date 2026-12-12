# termex remaining work

- List only remaining tasks. Remove each task when the work is complete and committed.
- Update this list whenever the plan changes.
- Put details of completed work in commit messages.
- Include other information only when it matters for future work and is not obvious from the code or its comments.

## Tasks

- Extract dbx tab controls into Shared.Tui.
- Add reusable full-screen picker state and actions to the Terminal.Gui fork and Shared.Tui.
- Provide reversible foreground terminal handoff in the fork.
- Define the editor contract and adapt cfgedit while preserving hosted and standalone behavior.
- Build the termex workspace, editor routing, tab lifecycle and close safeguards.
- Add the generic text editor.
- Extract and host mdedit with cross-tab link navigation.
- Extract and host csvedit with asynchronous save and formula loss safeguards.
- Integrate directory browsing, recent files and file operation guards.
- Integrate shell and command execution.
- Verify cross-editor behavior, publishing and user documentation.
- Verify terminal handoff on Linux and Windows.
