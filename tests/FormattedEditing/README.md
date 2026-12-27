# Formatted editing scenarios

Each scenario describes a user's actions on a document in `Documents/`. Write the expected result from the editing rules before trying it. Include the next keystroke after a transition. A caret can appear on the wrong row even when the next character goes to the right place.

## Running and comparing results

From the repository root, run either suite with an absolute diagnostics directory. Omit the environment variable for ordinary runs.

```bash
FORMATTED_EDITING_DIAGNOSTICS="$PWD/TestResults/formatted" dotnet test tests/Mdedit.Tests --filter 'FullyQualifiedName~FormattedScenario'
FORMATTED_EDITING_DIAGNOSTICS="$PWD/TestResults/formatted" dotnet test tests/Scratchpad.Tests --filter 'FullyQualifiedName~FormattedScenarios'
```

Each case writes its own JSON file, including passing cases. For example, `comment-outside-md-80-LF-3.json` records the Markdown variant at 80 columns with three line endings before the heading. Each entry in `steps` pairs `expected` and `actual` with the same fields. The trace stops at the first mismatch. To see just that step, run

```bash
jq '.steps[] | select(.matches == false)' TestResults/formatted/*.json
```

Running the same case again replaces its trace. Use a fresh directory to exclude files from previous runs. The runner never updates expectations.

The Markdown and AsciiDoc suite also runs each case as a separate `-roundtrip` trace. After each formatted edit that changes source, it sends Ctrl+Z and Ctrl+Y and checks the preceding and following JSON states, including selection, visual caret, and styles. Disk and clipboard checks are omitted for these extra checks. These checks isolate edits. Before an explicit undo or redo, the runner replays the original prefix to reconstruct natural typing groups. The ordinary trace runs the complete script uninterrupted. For syntax recognition, add a `literal` state to the recognizing operation. The round-trip pass checks undoing recognition, undoing the typed character and redoing both in order. The optional `typing` field checks the typing-style indicator.

## Markdown and AsciiDoc

See `Scenarios/paragraphs.json` for an example. Each file holds an array of scenarios. A document stem and `formats` select the input files. Optional `widths`, `endings` and `gaps` expand the cases. A gap replaces the consecutive line endings immediately after the initial source excerpt.

* In `start.source`, mark a unique excerpt with `¦` at the insertion point. Each step gives the replacement for that entire excerpt. The runner compares the complete document, including the untouched prefix and suffix. Use `«` for the selection anchor. Write line endings as `\n` for both LF and CRLF cases.
* In `view`, write the visible rows starting at the zero-based `row` (default 0), marking the visual caret independently with `¦`. Use `@source` when the source view shows the marked excerpt verbatim. Traces show the rows and the caret's row and display column separately, excluding the gutter. When a row fills the terminal, the logical column can be one past the last cell. The terminal cursor stays on the last cell. Screen comparisons ignore right padding and normalize Unicode. Source comparisons remain exact.
* `bold`, `italic` and `active` give the concatenated styled text in the checked rows. They default to empty. Active text has a double underline. Both `source` and `bold` accept a string or values keyed by format. The default mode is `formatted`. Set `saved` to true to check the file on disk too.
* Give each step one action and an `expect` state. Actions are `key`, single-character `type`, `click` with a column and row, `resize` with a new width, and `paste` with clipboard text. Paste uses Ctrl+V and an isolated clipboard. Include `clipboard` in a state to check copied or cut text.
* Use `"key": "Reopen"` after a save to start a fresh window from disk. Its caret starts at the first editing position. For a document beginning with emphasis this is inside the phrase. Include the next action to check insertion affinity.

## Scratchpad

Each `scratchpad-*.json` describes one session against a saved pad. Each step checks the named fields. Text offsets and anchors belong to the active text cursor. The sample pad has a note, a list and a grid in that order. The `items` and `cells` fields describe their authored AsciiDoc content. `Teal` chooses a role through the color menu. `BackgroundSave` waits for the automatic save and `Save` requests an explicit save. `Reopen` starts a new pad session from the saved contents. The test checks the fresh session before sending the next key. Use `caretVisible`, `caretX` and `caretY` to check the terminal cursor separately from source offsets. Compare the two save scenarios for the different effects on subsequent typing.

Scratchpad also writes a separate `-roundtrip` trace. It checks the authored fields at each step and compares the note, list, grid, selection and terminal cursor before and after each edit with their restored states. Saves and reopening are session operations and do not trigger an extra Undo.

## Random keys

`Invariants.cs` presses random keys in short documents and checks after each one that only what it should change has changed. The keys come from fixed seeds, so every run is the same. The tests are part of the normal suites.

```bash
dotnet test tests/Mdedit.Tests --filter 'FullyQualifiedName~Mdedit.Tests.InvariantTests'
dotnet test tests/Scratchpad.Core.Tests --filter 'FullyQualifiedName~Canvas.InvariantTests'
```

**These pass on a clean checkout, and a failure comes from your change.** There is no need to check whether it was there before. After a larger change to formatted editing, run the same commands with `INVARIANTS_COUNT=10` as well, which runs ten times the sequences in a few minutes. The same holds for it.

`KnownFailures.txt` lists the sequences of the longer run that break a rule and are not fixed. They are skipped. When a change makes one pass, the test says so: delete its line. Do not add a line to get a new failure out of the way. If the generator of the sequences changes, record the list again on a checkout without other changes.

**Looking for more defects** is a task of its own, not a check of a change. Set `INVARIANTS_SEED` to another number and `INVARIANTS_LOG` to a folder. This never fails a test. It writes what it finds to the folder, reduced to short examples, and most of that was there before.
