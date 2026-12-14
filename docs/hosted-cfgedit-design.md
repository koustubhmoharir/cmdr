# Hosted cfgedit: editing cmdr and logvu configs in place

> cfgedit has no executable of its own: it is shown in a termex tab. The parts below about its command line, its start screen, its
> recent-files picker and its title bar record the original design. [cfgedit.md](cfgedit.md) describes the current behaviour.

Status: implemented (H1–H5, 2026-11-29). Later: cmdr's edit mode is to be replaced by the hosted editor (see Decisions).

## Goal

cmdr and logvu open their own configuration file in the cfgedit editor, inside their own terminal session, and get back to
work with the edited file when the editor closes. The editor shows the app's schema diagnostics **and** the app's own checks
(the rules the schema cannot state) in one problems list: gutter marks, F8, `!`, the detail line, the title count.

Why:

- logvu has no way to edit its config; a config that does not load can only be fixed in another editor.
- cmdr's edit mode edits groups and commands through dialogs and saves by re-serialising the model (`ConfigStore.Save`), so
  it cannot touch top-level members it has no dialog for, and comments and layout are lost. cfgedit edits exactly
  what changes.
- The schemas leave out what they cannot express (cmdr: cross-item and textual rules; logvu: regex validity, time zones,
  configured names, cross-member rules). Today those show up only when the app loads the file.

## Non-goals

- Replacing cmdr's edit mode in this work. It is to be replaced by the hosted editor eventually (see Decisions); until then
  both exist.
- Running anything from a check: no environment scripts, no processes, no network.
- A plugin mechanism loaded at run time. Checks are compiled-in code.

## Overview

```
Shared.Core          IConfigCheck, ConfigCheckProblem                       (no dependencies)
Cmdr.Core            CmdrConfigCheck : IConfigCheck   (Load + ValidateChain on text)
Logvu.Core           LogvuConfigCheck : IConfigCheck  (LogvuConfigLoader.Read on text)
Cfgedit.Core         CheckSession: runs checks, maps problems to nodes, merges with schema diagnostics
Cfgedit.Tui (new)    the window and dialogs, moved out of src/Cfgedit; HostedEditor.Edit(app, path, options)
Cfgedit (exe)        Program.cs only; registers the cmdr and logvu checks
Cmdr, Logvu (exes)   F4 "Edit file" → HostedEditor.Edit, then reload
```

Checks are bound to a **schema `$id`**, not to the host: wherever the cmdr schema applies (in cmdr, in standalone cfgedit, in
`cfgedit --check`), the cmdr checks run. The hosts add nothing per-session except which schema to fall back on.

## 1. The check contract (Shared.Core)

Shared.Core already holds what all apps share and depends on nothing, so neither Cmdr.Core nor Logvu.Core needs a reference to
Cfgedit.Core.

```csharp
public interface IConfigCheck
{
    /// The $id of the schema whose documents this check applies to.
    string SchemaId { get; }
    /// A short name shown with the problems ("cmdr", "logvu").
    string Name { get; }
    /// Checks the document's current text. Never throws for a bad document; never runs processes or touches the network.
    IReadOnlyList<ConfigCheckProblem> Check(string path, string text, CancellationToken cancellationToken);
}

public enum ConfigCheckSeverity { Error, Warning }

/// Pointer: an RFC 6901 JSON pointer to the value (or member, with OnKey) the problem is about; null for the whole document.
public sealed record ConfigCheckProblem(ConfigCheckSeverity Severity, string Message, string? Pointer, bool OnKey = false);
```

- Input is text, not a cfgedit tree: the apps re-parse with their own loaders, which is what makes the check agree with what
  the app will do. Their configs are small; parsing is cheap.
- Pointers use the member names as written in the document. Both loaders read member names case-sensitively, so the model's
  names are the document's; dictionary keys (env names, style names) are the keys as read.
- A problem about a required member names the member's pointer whether it is absent or null (the models cannot tell them apart);
  the editor places a pointer that does not resolve on the nearest value that exists (section 3).
- `JsonPointers` (Shared.Core) is the one place pointers are made: `Escape(segment)` (RFC 6901 `~0` / `~1`), `Append(pointer,
  segment)`, `Append(pointer, index)`, and `FromJsonPath(path)`, which reads System.Text.Json's exception paths (`$`, `.name`,
  `[3]`, `['odd name']`) and the loaders' display paths (`schemes[0].name`, no `$`), and returns null for text it cannot read.

## 2. Structured errors in the app cores (the main work)

The loaders already know where each error is; they only put it into the message. They must hand it out as data, without
changing what the apps print or do (the existing tests stay as they are; new tests pin the pointers).

### cmdr (Cmdr.Core)

- `ConfigStore` parses from text as well as from a path: `ConfigStore.Parse(string path, string text)` (the path still
  resolves `base` and relative paths). The path overload becomes read + this.
- `CmdrConfig.ValidateProblems()` returns `ConfigCheckProblem`s (all errors); `Validate()` stays as the projection to their
  messages, so messages and order are unchanged. The validators carry a pointer next to their label. A problem points at the
  value it is about when there is one (`/groups/0/items/1/program`, `/groups/0/items/1/args/2`, `/groups/0/env/NAME`), else at
  the item or the top-level member. A duplicate name points at the later occurrence's `name`.
- `ConfigException` gets `Pointer` (null when there is none) and `Detail` (the message without the `Configuration file '<path>': `
  prefix, or for malformed JSON the parser's detail). The message is unchanged. `Normalize*` and `RejectLegacy*` already build
  display paths; JSON exceptions carry `Path`: both go through `JsonPointers.FromJsonPath`.
- `ValidateChainProblems(chain)` beside `ValidateChain` (which becomes its projection), one problem per message, same order:
  - errors in a base file → the opened file's `/base`, message prefixed with the base's relative path, as today;
  - a missing base file or a cycle (thrown by `LoadChain`) → `/base`;
  - a log path conflict → the first involved command of the opened file (its `/…/log/path` when set, else the command); when
    every involved command is in a base file, `/base`. One problem per conflict keeps the problems 1:1 with the messages.
- `CmdrConfigCheck` = `Parse(path, text)` → the chain from that config (an internal `LoadChain` overload that takes the opened
  config and a base-file reader) → `ValidateChainProblems`. A thrown `ConfigException` is one problem (`Pointer`, `Detail`). Base
  files are cached by full path, length and last write time (parsed config or the exception), behind a lock, so typing does not
  re-read them.

### logvu (Logvu.Core)

- `LogvuConfigLoader.Read(string path, string text, …)` beside the path form; the path form reads and calls it.
- `LogvuConfigException` gets `Pointer` and `Detail`, as cmdr's, with the message unchanged. The loader's `Error(jsonPath, …)`
  helper is the single place to fill them; it converts the display path with `JsonPointers.FromJsonPath`, except for style
  names, which can hold any character, so the style errors pass their pointer (`/styles/<escaped name>`) explicitly. A style name
  error (built in, duplicate, empty) is on the key.
- The loader stops at the first error, so `LogvuConfigCheck` reports at most one problem at a time. That is enough for a first
  version: the schema already reports every per-value error at once, and the check adds the rest one by one. Collecting all errors
  is a separate, larger change to the loader (later, if wanted).
- `LogvuConfigCheck` calls `Read` only. `ResolveAsync` (which runs `envScript`) is never called.

## 3. Running checks in cfgedit (Cfgedit.Core)

- **Inside `SchemaSession`** (revised when H2 was planned: a separate `CheckSession` would duplicate the choice, the cache and the
  readers). The session takes the checks (`IReadOnlyList<IConfigCheck>`, optional, empty by default). In `Update` and `Preview`,
  after the schema validation, the checks whose `SchemaId` equals the chosen schema URI (`AbsoluteUri`, ordinal) run on the
  document's text (`document.Source.Text`), and their problems are merged into the returned `SchemaValidation`. So the existing
  caching per `ConfigDocument` instance covers the checks, and every reader (gutter, F8, `!`, detail line, title counts, live
  warning, `--check`) shows them with no change. No schema, another schema → no checks.
- Only for a JSON-family document (`JsonFormat`): the apps' loaders read JSON. Text mode with a parse error shows the parse error, as
  today (`Update` needs a parsed document). The checks run whatever the schema's state (they do not depend on it).
- Pointer → node: resolved on the JSON instance (`InstanceView.FromDocument`), as `SchemaDiagnostics` resolves instance
  locations: a value → its node, with `PartKind.Value` for a scalar and no part for a container; `OnKey` and the member exists → the
  member's node with `PartKind.Key`. A pointer that does not resolve (a missing member, or text changed in between) is placed on
  the deepest existing ancestor (as a value). Null → a diagnostic with no node (the document's start, the root row); "" → the root.
- The diagnostic: the check's severity, message `<name>: <message>` (so the problems list, the detail line and `--check` show
  where it comes from), `InstanceLocation` = the pointer (or ""), `KeywordLocation` = `check:<name>`.
- **Duplicates**: a check problem is dropped when a schema diagnostic of the same severity is already on the same node, because
  both sides state many of the same per-value rules (logvu especially).
- **Order**: the merged list is in document order (by `DocumentSchema.PositionOf`, stable, schema diagnostics first at one place).
- **Title**: the counts include check problems; `schema: cmdr ✗ 2` stays one fragment.
- **A check that throws** (a bug in it, or an unexpected I/O error) becomes one warning with no node, `cmdr check failed:
  <message>`; the editor keeps working. Checks are called with `CancellationToken.None`.
- **Timing**: on the UI thread, after the schema validation, with the same debounce as the live warning. The two checks are
  milliseconds on real configs; if one exceeds a budget (say 200 ms) it is moved to a background task with the remote-schema
  pattern (results posted to the UI thread, dropped if the document changed). Not built until measured.
- `cfgedit --check` runs the checks too and prints them in the same format, with the same exit codes.

Standalone cfgedit registers `CmdrConfigCheck` and `LogvuConfigCheck` in `Program.cs` (the exe takes references to Cmdr.Core
and Logvu.Core; the cores do not depend on any TUI).

## 4. The hosting API (Cfgedit.Tui)

`src/Cfgedit/Tui` moves to a library project `src/Cfgedit.Tui`, namespace unchanged; `src/Cfgedit` keeps `Program.cs`.
`tests/Cfgedit.Tests` references the library. The three apps already build against the same Terminal.Gui submodule.

```csharp
public static class HostedEditor
{
    /// Shows the cfgedit window for path inside the host's running application and returns when the user leaves it.
    public static HostedEditResult Edit(IApplication app, string path, HostedEditorOptions options);
}

public sealed record HostedEditorOptions(
    string HostName,                      // "cmdr": in the title ("cmdr-sk.json [jsonc] schema: cmdr — cmdr")
    Uri Schema,                           // forced: always used (see below)
    IReadOnlyList<IConfigCheck> Checks);   // the host's checks (H2 runs those whose SchemaId is the schema)

public sealed record HostedEditResult(bool Saved);
```

- The window runs nested in the host's `IApplication` (`app.Run(window)`), as the hosts' own pickers and dialogs already do.
  The host's window is untouched underneath and redraws on return.
- **Leaving**: Ctrl+Q in the hosted window closes the editor (not the host); Esc keeps its cfgedit meanings (cancel an edit, a search). Unsaved changes get cfgedit's usual question.
  The hints say `^Q Back to cmdr` instead of `^Q Quit`.
- **Switching files is off**: Ctrl+O and the recent picker are not offered (no `^O` hint); the hosted file is not added to
  cfgedit's recent list (it is in the host's). (Implemented: Ctrl+O does nothing even while an inline field is open; it does not
  commit the field, which keeps its text.)
- **Schema: forced.** The hosted editor edits only the app's own config, so the host's schema always applies, with a new origin
  `Host`; settings picks and catalogs are not consulted and the picker (Ctrl+K) is not offered. When the file's `$schema` names
  a different URI, the editor shows one warning on the `$schema` value (`this file names <uri>; cmdr checks it with <host uri>`),
  and validates with the host's schema anyway. A different `$schema` is expected only for a schema version; the warning is how
  the user learns of a mismatch. (Implemented: the URIs are compared with `Uri.Equals`; a `$schema` that is not a URI counts as
  different and its text is shown as written, in place of `<uri>`; the warning is never merged away. Architecture, "Hosted editor (H3)".)
- **Settings**: the user's cfgedit settings (remote hosts, catalogs, picks) are shared with standalone cfgedit.
- **A missing file**: the host does not call `Edit` for a missing file in the first version (cmdr's own new-file flow stays).
- **Saving with problems** is allowed, as in cfgedit. The host's reload reports what it cannot accept.

## 5. cmdr

- **F4 Edit file** (free in both modes):
  - in edit mode on the opened file's row, or in run mode: edits the opened file;
  - on a base file's row: edits that base file (its own checks apply; its importer's view refreshes on return).
  - With unsaved changes, in either mode (implemented; the design said edit mode only, but the reload discards unsaved changes
    in run mode too, which is the same loss): `Save changes before editing the file?` Save / Cancel (Save is the default: it is
    what the user started). Cancel stays in cmdr.
  - Refused, with a message, in the same situations as switching to edit mode (commands running or left over, a sequence, a
    pending restart, environment scripts before a start), since the reload replaces the model.
  - A file that does not exist yet (a new config not saved) is not opened: a message says to save it first.
  - The options: host name `cmdr`, schema `CmdrConfig.SchemaUri`, one `CmdrConfigCheck` kept by the controller (its base-file
    cache lives as long as the window).
- **On return** with `Saved`: the controller loads the new session (`Session.Load(path, mode)`, which loads and validates the
  chain as opening does) before anything is torn down. If that throws, the error is shown in cmdr's usual way and the current
  window and session stay. If it loads, the window stops with the new session as its successor, and the host shows the main
  window again for it (the old session is disposed; nothing is running, by the refusal rule), in the same mode, with the
  selection restored by its path of names (the file row, or group and command names from the top) when it still exists.
- **Picker**: F4 on an entry opens it in the hosted editor; on return the picker stays (the user then opens it with Enter).
  This is also the way out for a config that does not load. `RecentPicker` (Shared.Tui) gains an optional action key
  (`PickerAction(Key, Action<string>)`): it runs on the selected path and the picker stays. A missing file shows the picker's
  error message instead.
- `cmdr --edit` is unchanged.

## 6. logvu

- **F4 Edit config** in the timeline and the detail view, and on a picker entry.
- **On return** with `Saved`: re-read the config the way the picker loads one (`LogvuHost.TryLoad`: `Read`, then `ResolveAsync`
  under the envScript wait dialog, with its cancel), then reopen the log set the way Ctrl+O does (`SwitchTo`), keeping the active
  filter (which holds the minimum level). If the config no longer loads, or the script is cancelled: show the error (none for a
  cancel), keep the running log set; F4 can be pressed again. The selected event is not carried over in this version (a reopened
  set starts at its newest events, as Ctrl+O does).
- The options: host name `logvu`, schema `LogvuConfig.SchemaUri`, one `LogvuConfigCheck`. The editor is called through a seam, as
  in cmdr.
- **Pickers** (the start picker and the set picker over a running set): F4 on an entry edits it in the hosted editor and stays
  (`PickerAction`); a missing file shows the picker's error. A config that does not load: the picker's error message gains
  ` Press F4 to edit it.` when the file exists.

Implemented (H5), where it differs from the text above:

- **The carried filter is a wrapper**, `TimelineController.CarriedFilter(EventFilter? Filter)`, not a bare filter. A bare filter
  cannot say "every event" (a cleared filter) apart from "no filter carried", and a cleared filter must not come back as the
  config's minimum level. A set opened by Ctrl+O carries none, as before.
- **The hint is added by `LogvuHost.LoadConfig`**, which wraps `TryLoad` and is what the pickers and the editor's reload use.
  `TryLoad`'s own messages are unchanged, because a test pins the end of a script's failure message.
- **The set picker's bar at 80 columns**: with `F4 Edit` added, `^Q quit` no longer fits and is cut (the bar ends in `Esc back  …`).
  The start picker's bar fits exactly (`Esc/^Q Quit` ends at column 80). Open: shorten a label or drop the hint from the set picker.

## 7. Tests

Following the engineering rules in `docs/cfgedit-design.md` (no simplified copies; the hardened behaviour is reused as it is):

- **Cores**: every existing error has a test pinning its pointer; an agreement test runs each check over the existing loader
  corpora and asserts the problems' messages equal the app's own errors (same text, same order). Base-file caching: an edited base
  file is re-read.
- **Cfgedit.Core**: pointer → node mapping (keys, values, array items, names in another case, stale pointers, null), duplicate
  dropping, a throwing check, registry lookup by `$id`, caching per document instance, `--check` output and exit codes.
- **Cfgedit.Tui**: the hosted window in the shared terminal harness (pty driver): `^Q Back` hint, Ctrl+O absent, forced schema
  (origin `Host`, the mismatch warning, no Ctrl+K), check problems in the gutter / F8 / `!` with their source, leaving with and without saving.
- **cmdr / logvu**: F4 with the harness: refusal states, save-first question, reload keeping the selection, a reload error keeping
  the old model; logvu reopening the log set and keeping the filter.
- Windows: paths in pointers and base-file resolution are only verifiable by the user; the tracker lists them as unverified.

## 8. Phases

1. **H1, cores**: structured errors (pointers) in Cmdr.Core and Logvu.Core, text parse overloads, `IConfigCheck` in Shared.Core,
   the two checks. No UI change.
2. **H2, cfgedit**: `CheckRegistry`, `CheckSession`, merging, `--check`; standalone cfgedit runs the checks.
3. **H3, library**: move the TUI to `Cfgedit.Tui`; `HostedEditor` with the hosted differences.
4. **H4, cmdr**: F4, reload, picker.
5. **H5, logvu**: F4, reopen, picker.
6. Docs at each step: README (cmdr), docs/logvu.md, docs/cfgedit.md (checks, the `Host` origin).

H1–H2 are useful on their own (`cfgedit --check cmdr-sk.json` reports duplicate names and log collisions).

## Decisions (2026-11-29)

1. **cmdr edit mode** is replaced by the hosted cfgedit eventually. Until then both exist; new config-editing features go to
   the hosted editor, not to edit mode's dialogs.
2. **Keys**: F4 in both apps and both pickers.
3. **Schema**: forced when hosted (section 4), with a warning when the file names another schema.
4. **logvu errors**: one check problem at a time is enough for now; revisit if it gets in the way.
5. **Publish size**: the increase from Cfgedit.Core and Cfgedit.Tui is accepted.
