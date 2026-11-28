# Hosted cfgedit: editing cmdr and logvu configs in place (design proposal)

Status: design agreed (see Decisions), not started.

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
- Pointers use the member names **as written** in the document (logvu reads names case-insensitively, so the loader must
  report `property.Name`, not the canonical spelling).

## 2. Structured errors in the app cores (the main work)

The loaders already know where each error is; they only put it into the message. They must hand it out as data, without
changing what the apps print or do (the existing tests stay as they are; new tests pin the pointers).

### cmdr (Cmdr.Core)

- `ConfigStore` parses from text as well as from a path: `ConfigStore.Parse(string path, string text)` (the path still
  resolves `base` and relative paths). The path overload becomes read + this.
- `CmdrConfig.Validate()` → `ValidateProblems()` returning `ConfigProblem(string? Pointer, string Message)`; `Validate()`
  stays as the projection to strings, so messages and order are unchanged. `NormalizeGroup` / `NormalizeCommand` already
  build `jsonPath` strings: they become pointers.
- `ConfigException` gets an optional `Pointer` (and keeps the line and position it already computes for JSON syntax errors).
- `ValidateChain` → also a problem form:
  - errors in a base file are reported on the opened file's `/base` value, message prefixed with the base's relative path, as
    today (`../cmdr-kraft.json: group 'x' …`);
  - a missing base file or a cycle → `/base`;
  - log path collisions → on the `logs` path of each command of the opened file involved; when all involved commands are in base
    files, on `/base`.
- `CmdrConfigCheck` = `Parse(path, text)` → `LoadChain` from that config (base files read from disk) → `ValidateChain` problems.
  Base files are cached by path, length and last write time, so typing does not re-read them.

### logvu (Logvu.Core)

- `LogvuConfigLoader.Read(string path, string text, …)` beside the path form; the path form reads and calls it.
- `LogvuConfigException` gets `Pointer` (the loader's `Error(jsonPath, …)` helper is the single place to fill it), with the
  message unchanged.
- The loader stops at the first error, so `LogvuConfigCheck` reports at most one problem at a time. That is enough for a first
  version: the schema already reports every per-value error at once, and the check adds the rest one by one. Collecting all errors
  is a separate, larger change to the loader (later, if wanted).
- `LogvuConfigCheck` calls `Read` only. `ResolveAsync` (which runs `envScript`) is never called.

## 3. Running checks in cfgedit (Cfgedit.Core)

- `CheckRegistry`: the list of `IConfigCheck`s, looked up by the `$id` of the schema the document uses (`SchemaSession`'s
  current choice, after association). No schema, or another schema → no checks.
- `CheckSession` sits beside `SchemaSession` and has the same shape: `Update(path, ConfigDocument) → CheckResult`, cached per
  `ConfigDocument` instance (reference equality), so every reader asks it freely and edits / undo / redo / reloads are covered
  without hooks.
- Runs only on a document that parses (tree mode). Text mode with a parse error shows the parse error, as today.
- Pointer → node: through the JSON instance view that schema diagnostics already use (`InstanceView` / `JsonPath`), giving a
  `NodePath` and `PartKind.Key` or `Value`. A pointer that no longer resolves (the text changed in between) is placed on the
  deepest existing ancestor; null → the root row.
- The result is `SchemaDiagnostic`s with `KeywordLocation = "check:<name>"`, merged after the schema diagnostics into the one list
  every existing reader uses. No reader changes except:
  - **Duplicates**: a check problem is dropped when a schema error of the same severity is already on the same node, because
    both sides state many of the same per-value rules (logvu especially).
  - **Title**: the counts include check problems; `schema: cmdr ✗ 2` stays one fragment.
  - **Problems list**: check problems show their source (`cmdr: …`), so the user can tell an app rule from a schema rule.
- **A check that throws** (a bug in it) becomes one warning on the root, `cmdr check failed: <message>`, shown once per
  document; the editor keeps working.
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
    CheckRegistry Checks);

public sealed record HostedEditResult(bool Saved);
```

- The window runs nested in the host's `IApplication` (`app.Run(window)`), as the hosts' own pickers and dialogs already do.
  The host's window is untouched underneath and redraws on return.
- **Leaving**: Esc / Ctrl+Q in the hosted window close the editor (not the host). Unsaved changes get cfgedit's usual question.
  The hints say `^Q Back to cmdr` instead of `^Q Quit`.
- **Switching files is off**: Ctrl+O and the recent picker are not offered (no `^O` hint); the hosted file is not added to
  cfgedit's recent list (it is in the host's).
- **Schema: forced.** The hosted editor edits only the app's own config, so the host's schema always applies, with a new origin
  `Host`; settings picks and catalogs are not consulted and the picker (Ctrl+K) is not offered. When the file's `$schema` names
  a different URI, the editor shows one warning on the `$schema` value (`this file names <uri>; cmdr checks it with <host uri>`),
  and validates with the host's schema anyway. A different `$schema` is expected only for a schema version; the warning is how
  the user learns of a mismatch.
- **Settings**: the user's cfgedit settings (remote hosts, catalogs, picks) are shared with standalone cfgedit.
- **A missing file**: the host does not call `Edit` for a missing file in the first version (cmdr's own new-file flow stays).
- **Saving with problems** is allowed, as in cfgedit. The host's reload reports what it cannot accept.

## 5. cmdr

- **F4 Edit file** (free in both modes):
  - in edit mode on the opened file's row, or in run mode: edits the opened file;
  - on a base file's row: edits that base file (its own checks apply; its importer's view refreshes on return).
  - In edit mode with unsaved changes: `Save changes before editing the file?` Save / Cancel (Save is the default: it is what
    the user started). Cancel stays in cmdr.
  - Refused, with a message, in the same situations as switching to edit mode (commands running or left over, a sequence, a
    pending restart, environment scripts before a start), since the reload replaces the model.
- **On return** with `Saved`: reload the chain as opening does (`LoadChain` + `ValidateChain`), keep the selection by group and
  command name, keep the mode. If the reload fails, show the error in cmdr's usual way, keep the previous model, and offer F4 again.
- **Picker**: F4 on an entry opens it in the hosted editor; on return the picker stays (the user then opens it with Enter).
  This is also the way out for a config that does not load.
- `cmdr --edit` is unchanged.

## 6. logvu

- **F4 Edit config** in the timeline and the detail view, and on a picker entry.
- **On return** with `Saved`: re-read the config (`Read`, then `ResolveAsync` with its usual progress and cancel), then reopen the
  log set the way Ctrl+O does, keeping the filter, the minimum level and, when the file set is the same, the selected event. If
  the config no longer loads: show the error, keep the running log set, offer F4 again.
- A picker entry whose config does not load: today the error is shown; the message gains `F4 to edit it`.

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
