# Language services in termex

See [the user guide](termex.md#language-services-for-source-code) for setup and supported features. Keep source files in the existing Text editor. Give each
`Workspace` one language service controller that starts local language servers on demand.
Termex is the LSP client. No listening port, persistent daemon or language runtime is
required to open a file.

## Working with code

Imagine editing a method in one tab, leaving it unsaved, then jumping to it from a
caller in another tab. The server should see both buffers, the jump should focus the
edited tab, and Back should return to the call. This is the main acceptance test.

The Text palette includes these commands for recognized source files. It keeps
each command accessible when a terminal intercepts the shortcut.

| Action | Key | Behaviour |
| --- | --- | --- |
| Go to definition | F12 | Jump for one result. For several, show a filterable location list. |
| Find references | Shift+F12 | List usages by file and line. Offer Include declaration and Reopen last results. |
| Complete | Ctrl+Space | Show suggestions at the caret. Also trigger on typing a server trigger character or after a short pause in an identifier once connected. |
| Document outline | Alt+O | Search the current file's symbol tree by name or containing type. Enter jumps to the name. |
| Toggle fold | Alt+Z | Collapse or expand the innermost region at the caret. Alt+0 toggles all folds. |
| Back / Forward | Alt+Left / Alt+Right | Traverse successful jumps using workspace history. |
| Language server | Palette | Show command, root, state, capabilities and recent server output. Allow start, restart, stop and change root. |

Use the existing message line for starting, empty results and errors. Esc cancels a
pending interaction. Never take focus on a late reply. Ordinary editing, finding,
saving and quitting must work with no server installed or while one is starting.

## Boundaries

- **Termex.Lsp** is a small new .NET library with no Terminal.Gui reference. It owns
  language profiles, root selection, child processes, protocol negotiation, document
  synchronization and typed results. Use redirected streams with LSP header framing and System.Text.Json.
  The transport has no additional package dependencies. Locations are typed, while
  completion and fold adapters consume the server JSON directly.
- **Workspace** owns the controller and navigation. Attach a binding when a supported
  `TextEditorSession` joins the tab list. Detach on actual close, including quit.
  Registration alone costs no server process. Browser previews and other editors
  never register. Keep language services out of the common editor contract.
- **TextEditorSession** supplies the live document, path, revision and explicit
  successful-save event. **CodeDocument** binds the view to a language session and owns its
  commands, completion UI and folds. It extends the palette from `TextEditorHints`. Keep all view and document
  access on the UI thread. Send immutable snapshots or edit records to the library
  and dispatch responses back to the UI thread.
- Expose operations for definition, references, completion, completion resolution,
  document symbols and folding ranges. Each request carries a cancellation token. The binding checks the document
  revision, server and caret before presenting the result.

## Server selection

Prefer existing tools. Offer a per-user installation only on explicit requests for a missing default server. See [installation and version selection](termex.md#installing-language-servers). Store enabled state, executable, argument array, settings
and per-folder overrides under `languageServers` in the existing user settings file.
Preserve unknown settings. Resolve commands from user configuration or trusted tool
locations, never implicitly from the browsed directory. Project loading can run build tools.
Ask for folder trust before launch when needed. Details shows the resolved command.
Trust persists in logvu’s store and covers descendants. A trusted workspace starts
without a prompt unless a solution choice is needed.

| Files and LSP language ID | Suggested server | Root policy |
| --- | --- | --- |
| .cs · csharp | [Microsoft Roslyn](https://www.nuget.org/packages/roslyn-language-server) | Prefer a containing .slnx or .sln that includes the project, then the nearest .csproj directory. Offer a solution choice when several solutions contain the project, unless a matching choice or session resolves it. |
| .go · go | [gopls](https://go.dev/gopls/workspace) | Prefer the enclosing go.work covering the module, then go.mod. Let gopls determine build context. |
| .ts, .mts, .cts · typescript and .tsx · typescriptreact | [TypeScript 7 native LSP](https://devblogs.microsoft.com/typescript/announcing-typescript-7-0/) or [typescript-language-server](https://github.com/typescript-language-server/typescript-language-server) for older compilers | Nearest tsconfig.json, then package.json. Use an explicit common root for a multi-package workspace when needed. |
| Later, .fs, .fsi, .fsx · fsharp | [FsAutoComplete](https://github.com/fsharp/FsAutoComplete) | Reuse solution discovery with .fsproj and add script handling. Verify any project-load requests separately. |

A user override wins. Search from the file up to the repository boundary. For a
loose file use its directory and report limited project context. Never use the
current browser folder as the implicit root.

### C# on modern .NET

Use Microsoft's [Roslyn .NET tool](https://www.nuget.org/packages/roslyn-language-server)
for SDK-style projects. The standalone tool is a prerelease. The guide lists the tested version and platform. Leave legacy
.NET Framework projects to Visual Studio during migration.

```sh
roslyn-language-server --stdio --autoLoadProjects --telemetryLevel off
```

For an identified solution, omit `--autoLoadProjects` and send `solution/open`
with the chosen solution URI after initialization. Prefer the outermost matching
solution and remember choices per project for the workspace lifetime.
Do not rewrite VS Code settings. Roslyn can return empty results or decompiled
definitions while projects are loading. For explicit solutions and automatic
project loading with a project or solution at the root, wait for
`workspace/projectInitializationComplete` before attaching buffers and running
queued commands. Loose files can receive no such notification. Test the first
definition request from a cold start, including navigation from AddDialog to
ChoiceBox and from ChoiceBox to the Terminal.Gui fork in Cmdr.slnx.

Share one process per profile, canonical root and selected project/configuration.
For example, Cmdr.slnx should serve both Termex and Shared.Tui. Different solutions
in one directory must be distinguishable. Keep each file bound to a single session
initially. A cross-root jump opens the destination normally. Unsaved changes across
separate processes and cross-language references are outside the initial guarantee.

## Protocol and lifetime

Follow [LSP 3.17](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/).
Use redirected stdio with a single ordered writer, independent reader and bounded
stderr log. Start in the selected root without changing termex's working directory.
Coalesce concurrent starts. Send initialize with root URI, workspace folders and
only implemented client capabilities, then initialized. Answer workspace configuration,
folder and progress requests as advertised. Handle unknown requests with a protocol
error. Decline unsolicited workspace edits and arbitrary commands. Gate each feature
on server capabilities. A missing provider disables only that feature.

After initialization send didOpen for every registered buffer in that session using
its latest in-memory contents, including hidden and newly created files. Order later
opens and edits behind that snapshot. Keep hidden tabs synchronized. Before closing the last
tab of each affected server, ask whether to stop it or leave it running. Defer
these decisions until the whole close succeeds. The browser's Lang Serv count
includes idle servers. Its popup can stop or restart one using its existing
trusted profile, even without a tab. On quit bound the wait and
terminate remaining owned children. A crash invalidates pending operations. Restart
on explicit retry, repeat initialization and replay live buffers. Avoid restart loops.

### Correctness while editing

1. Reuse termex's path identity rules for tabs. Assign one stable, escaped file URI
   for each open binding. Keep a session generation, document lifetime and increasing
   LSP version distinct from the editor revision. Reopening a file invalidates old replies.
2. Advertise UTF-16. Convert the editor's one-based document line and column to
   zero-based LSP coordinates. For `ILineNavigation.GoToLine` add one to the LSP
   line only. Never count screen cells, expanded tabs or the CR in CRLF as columns.
3. Honor negotiated sync. For incremental sync capture the old range during
   `TextDocument.Changing` and queue inserted text on `Changed`. Preserve edit order
   across paste, undo, redo and reload. For full sync coalesce changes and snapshot
   once per batch. Avoid another whole-document copy on every key. Flush pending
   changes for **all** buffers in the session before a semantic request. Send
   didSave only after a successful write when requested, and didClose on removal.
   The existing session Changed event also fires for disk decisions and saves.
4. Cancel superseded requests and ignore late replies even if cancellation is ignored.
   Check generation, binding, revision, active view, request identity and relevant
   caret position. Invalidate location results if other open buffers changed since
   the query. Never silently apply an old edit or jump over a modal dialog.

## Feature details

**Navigation.** Normalize Location and LocationLink using targetSelectionRange when
present. Deduplicate by URI and range. Show relative path, one-based line and column
and a preview from the open buffer first. Load closed-file previews lazily. Keep
the last reference query so a stale list can be refreshed. Only open existing local
files or registered buffers. A missing target must bypass the Create prompt. Explain
unsupported virtual targets such as decompiled metadata.

Factor the origin tracking and history in `Workspace.Navigate` into a shared jump
operation. Split position capture out of `IEditorNavigation` so Text can participate
without implementing Markdown fragments. Capture before moving, including same-file
jumps. Wait for any disk-change decision before placing the caret. Expand enclosing
folds, navigate via `ILineNavigation` and center the row. Record only successful jumps.

**Completion.** The pinned Terminal.Gui.Editor 2.5.7 provider synchronously returns
label and insertion text. Use a small nonmodal popup owned by Text for asynchronous
results and precise edits. Keep typing in the editor, use arrows to select, Enter
or Tab to accept and Esc to dismiss. Tab indents when the list is closed. Suppress automatic
requests during paste, search, selection and multiple-caret editing. Accept lists
and arrays, honor filterText and sortText, and requery incomplete lists.

Resolve missing documentation after the selection settles. Discard late responses after a selection
change or dismissal. Only acceptance applies edits. Reuse the selected item's resolved response
when available and recheck the buffer and caret. Use the
server's text edit, choosing the insert range for insert/replace edits. Otherwise
replace the captured prefix with insertText or label. Validate all ranges against
one snapshot, including additional edits such as imports. Reject overlaps and
invalid boundaries before mutation. Normalize inserted newlines, apply edits in
descending offset order in one undo group and adjust the final caret for earlier
imports. Do not advertise snippets or execute completion commands initially. Skip
items requiring unsupported behavior. One Undo must remove both completion and import.

**Outlining.** Compute multiline brace folds locally for C#, Go and TypeScript.
Keep the declaration visible, including when the opening brace starts the next line.
Merge additional server ranges after connection without restarting a server for folding.
Use documentSymbol for a filterable hierarchy in source order.
Accept flat SymbolInformation too. Keep parents visible when filtering. Use
foldingRange independently for collapsible regions, requesting line-only ranges.
Reuse the FoldingManager approach in [mdedit](../src/Mdedit.Tui/EditorFolds.cs)
with a separate code range adapter. Refresh after edits settle, discard stale or
crossing ranges, batch layout changes and preserve collapsed regions by tracked
anchors. Expand a region when navigation or Find enters it. Either outlining
feature can work without the other.

## Verification plan

1. Build the headless client and a scripted stdio test server. Verify initialization,
   server callbacks, simultaneous requests, cancellation, crash recovery and shutdown.
   Smoke-test all three real servers early, recording versions, capabilities and
   project loading. Include Cmdr.slnx and a published termex build.
2. Wire Text registration, synchronization and definition through history. Test
   two unsaved tabs, aliases, Unicode, CRLF, reload, undo, close/reopen, failed saves
   and delayed replies. Check that large pastes and server startup leave input responsive.
3. Add the location picker, references and symbol outline. Test multiple targets,
   stale results, same-file Back, unavailable files and navigation into hidden tabs.
4. Add manual completion, then automatic triggering. Test out-of-order results,
   replacement mid-word, imports, one-step undo, rejected edits and ordinary Tab.
5. Add folding and exercise nested ranges, search, reload and caret visibility.
   Run the same four feature scenarios against small multi-file C#, Go and TypeScript
   projects on Linux and Windows. Keep real-server tests opt-in and deterministic
   fake-server tests in the regular suite. Add F# after this contract is stable.

Keep diagnostics UI, rename, formatting, debugging and virtual
source documents outside the first release.
