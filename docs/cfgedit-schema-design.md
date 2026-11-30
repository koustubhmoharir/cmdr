# cfgedit schemas

cfgedit learns the schema of a file and uses it for three things: **validation** (problems marked in the tree, never
blocking an edit or a save), **completion** (the add dialog, the value editor and the type menu offer what the schema
allows), and **help** (the schema's descriptions on the detail line and in a help popup). A schema is found from the
file itself, from a catalog, or from the user's pick.

This document covers the generic feature. Giving cmdr's and logvu's config files schemas is the last milestone. Whether
cmdr's own edit mode is then dropped is a separate decision (see "cmdr and logvu").

## Schema languages per format

| Format | Schema language | Convention for referencing it in the file |
|---|---|---|
| JSON, JSONC, JSON5 | JSON Schema | a top-level `"$schema": "<uri>"` member (VS Code, SchemaStore) |
| YAML | JSON Schema | a `# yaml-language-server: $schema=<uri>` comment, or a top-level `$schema` key (yaml-language-server) |
| TOML | JSON Schema | a `#:schema <uri>` comment before the first key or header, or a top-level `"$schema"` key (Taplo, Even Better TOML) |
| XML | XSD 1.0 | `xsi:noNamespaceSchemaLocation` / `xsi:schemaLocation` on the root element (XML Schema spec) |
| `.env` | none | there is no standard or popular convention |

YAML and TOML are validated through a JSON view of their data (see "Instance view"), as yaml-language-server and Taplo
do, so one JSON Schema engine serves four formats. XSD uses .NET's `System.Xml.Schema`. Out of scope: DTD validation
(possible later through `XmlReader`, it needs external entity resolution decisions of its own), RELAX NG and Schematron
(no .NET support), XSD 1.1 (.NET implements 1.0 only).

## Finding the schema (association)

The first rule that gives a schema wins:

1. `--schema <path|uri>` on the command line, or `--no-schema`. This session only.
2. The user's pick for this file (the schema picker, below), remembered per full path. "None" is a pick too.
3. A reference in the file, as in the table above. A relative reference resolves against the file's folder.
4. A catalog entry whose `fileMatch` glob matches the file name (JSON family, YAML, TOML), or whose namespace matches the
   root element's namespace (XML).

The frame title shows the schema and where it came from: `appsettings.json ─ schema: appsettings (catalog)`. A schema
that cannot be loaded or compiled never stops the file from opening: the title says `schema: failed`, the detail line and
the picker show why, and the file is edited without schema support.

**Catalogs** use SchemaStore's catalog format, `{ "schemas": [ { "name", "description", "fileMatch": [...], "url" } ] }`,
with one cfgedit addition for XML, `"xmlNamespace": "<ns>"`. cfgedit has a built-in catalog for the schemas it embeds,
and the settings file lists further catalogs (local files, or SchemaStore's own catalog when remote schemas are allowed).

**Settings** live in `<LocalApplicationData>/cfgedit/settings.json`: per-file picks, catalogs, and the remote-schema
policy. Like `RecentFiles`, reading never fails (a bad file reads as defaults), a failed save is ignored, and the last
writer wins. cfgedit embeds a schema for this file, so it is edited with completion like any other.

## Loading schemas (resolver)

`SchemaResolver` turns a URI into a schema document, in this order:

1. **Embedded schemas**, by their canonical URI: the JSON Schema meta-schemas (draft-04, -06, -07, 2019-09, 2020-12),
   `xml.xsd`, cfgedit's settings schema, and later cmdr's and logvu's. These never touch the network.
2. **Local files**: `file:` URIs, absolute paths and paths relative to the referring document.
3. **The schema cache** (`<LocalApplicationData>/cfgedit/schema-cache/`), for remote schemas fetched earlier.
4. **The network**, only if the remote policy allows it (decision 1).

The same resolver serves `$ref` to other documents and `xs:include` / `xs:import` (through an `XmlResolver` subclass that
calls it), so no schema can reach a file or URL by another route. Limits: a document size cap (10 MB), a cap on the number
of documents one schema pulls in (200), `https` only for remote URIs, no redirect to another scheme, a fetch timeout, and
XSD documents parsed with `DtdProcessing.Ignore` (the W3C schemas carry a DOCTYPE that is not needed), no external
entities and the existing entity-expansion cap.

Fetching runs off the UI thread. Its result is posted back with the document version it was started for, following the
threading rule in `cfgedit-design.md`. Until it arrives the title says `schema: loading`.

## Architecture (Cfgedit.Core/Schema)

```
ConfigDocument ──format view──▶ Instance (JSON data model + NodePath map)    XML: the CST + source text
                                   │                                           │
SchemaAssociation ─▶ SchemaResolver ─▶ JsonSchemaSet (compiled)               XsdSchemaSet (System.Xml.Schema)
                                   └──────────────┬──────────────────────────────┘
                                                  ▼
                                   IDocumentSchema (format-neutral, what the TUI uses)
```

```csharp
public interface IDocumentSchema
{
    string DisplayName { get; }
    IReadOnlyList<SchemaDiagnostic> Validate(ConfigDocument document);
    SchemaHelp? Help(ConfigDocument document, NodePath node, PartKind part);
    ChildSuggestions Children(ConfigDocument document, NodePath container, int insertIndex);
    ValueSuggestions Values(ConfigDocument document, NodePath node, PartKind part);
}

public sealed record SchemaDiagnostic(NodePath Node, PartKind? Part, Severity Severity, string Message, string SchemaLocation);
public sealed record SchemaHelp(string? Title, string? Description, string TypeText, IReadOnlyList<AllowedValue> Allowed,
    string? Default, IReadOnlyList<string> Examples, bool Required, string? Deprecated);
public sealed record Suggestion(string Name, SuggestionKind Kind, IReadOnlyList<AddKind> Kinds, string? DefaultValue,
    SchemaHelp Help, bool Required);
```

`ChildSuggestions` holds the suggestions (properties, array item variants, elements, attributes), whether other names
are allowed (`additionalProperties`, `patternProperties`, `xs:any`, `xs:anyAttribute`), and the required ones that are
missing. `ValueSuggestions` holds the allowed kinds, enum or const values with their descriptions, the default and the
examples.

Validation runs synchronously after every edit, undo, redo and reload, on the in-memory tree: config files are small and
the schema is compiled once per load. A performance test fixes a budget (for example 20 ms for a 1 MB file against the
largest SchemaStore schema we vendor); if it is exceeded, validation moves off the UI thread with version tagging.

Diagnostics are attached to NodePaths, so they survive reparses the same way the cursor does.

### Instance view (JSON data model)

Each format that uses JSON Schema projects its document to an `Instance`: object, array, string, number (kept as source
text), boolean, null, each with the NodePath (and part) it came from.

- **JSON, JSONC, JSON5**: direct. Comments are not data. JSON5 `Infinity`, `-Infinity` and `NaN` are numbers that fail
  every numeric keyword and `integer`, with the message "not a JSON number". A duplicate key is a warning on the later
  member ("duplicate key; most readers use the last one"), and validation sees the last member, as System.Text.Json and
  JavaScript read it.
- **YAML**: kinds by the core schema and tags, as the model already resolves them. Aliases are expanded in the view (with
  an expansion cap, so a billion-laughs file is a diagnostic, not a hang); a problem inside an expansion is reported on the
  alias row. Merge keys (`<<`) are applied, as yaml-language-server does. Every document of a multi-document file is
  validated against the same schema.
- **TOML**: tables are objects, arrays and arrays of tables are arrays, integers and floats are numbers (`inf` and `nan`
  as for JSON5), booleans are booleans, and the four date-time kinds are strings in their written form (Taplo's mapping;
  schemas mark them with `format`).

Numbers are compared exactly: the text is read as a big-integer mantissa and a decimal exponent, so `multipleOf: 0.01`,
`maximum` and 20-digit integers behave without floating-point error. `1.0` is an integer from draft-06 on, not in draft-04,
as the specs say. A power of ten above 10^10000 is never built: comparisons beyond that use the order of magnitude, and a
`multipleOf` that would need it is a warning ("number too large to check").

Evaluation is bounded: a schema that re-enters the same subschema at the same instance location without progress is a
schema error ("schema recursion at …"), and a step budget (10 million keyword evaluations per validation) stops a schema
whose `oneOf` / `anyOf` nesting explodes ("schema too complex"). Neither can overflow the stack or hang the UI.

### JSON Schema engine

cfgedit has its own evaluator (decision 2), because completion needs more than a pass/fail answer: it needs the set of
subschemas that apply at a location, and their annotations.

- **Dialects**: draft-04, -06, -07, 2019-09 and 2020-12, chosen by the schema's own `$schema`; draft-07 when it has none
  (VS Code's default and the most common in SchemaStore). Every keyword of each dialect is implemented, including `$ref`
  with JSON pointers and anchors, `$dynamicRef`, `unevaluatedProperties` / `unevaluatedItems`, `dependentSchemas`,
  `if` / `then` / `else` and `contains` with its bounds.
- **`format`** is an annotation, as the 2019-09 and later specs say, except that a known set (`date-time`, `date`, `time`,
  `duration`, `email`, `hostname`, `ipv4`, `ipv6`, `uri`, `uri-reference`, `uuid`, `regex`) is checked and reported as a
  warning. When a meta-schema lists the 2020-12 `format-assertion` vocabulary, format failures are errors. A `hostname`
  A-label (`xn--…`) must be valid punycode and keep the hyphen rules; IDNA 2008 code-point and context rules are not
  checked (the suite cases that need them are a named exclusion list in the tests).
- **Patterns** (ECMA-262) are translated to .NET regular expressions where they differ (`\d` is ASCII-only, `\w`, `\s`,
  `\p{…}` with `u`), compiled once, and run with a match timeout. A pattern that cannot be translated is a schema warning
  shown in the picker, and that keyword is skipped (with `additionalProperties` beside an untranslatable
  `patternProperties`, since it cannot know which names are covered).
- **Editor annotations** that schema authors use for VS Code are read: `markdownDescription`, `enumDescriptions`,
  `markdownEnumDescriptions`, `deprecationMessage`, `errorMessage` and `doNotSuggest`. Markdown is shown as plain text
  with its structure kept (paragraphs, lists, code). In draft-04 to draft-07 a `$ref` ignores its siblings for validation,
  but their annotations still describe the place, as VS Code shows them: a `title`, `description`, `markdownDescription`
  or `deprecationMessage` beside the `$ref` overrides the referenced schema's for the help (the cmdr and logvu schemas put
  property descriptions this way). Nothing else beside a legacy `$ref` counts: not its `type`, `enum`, `default` or
  `examples`. From 2019-09 the siblings apply, so they are ordinary schemas.
- **Messages** are plain and name the value: `port: 70000 is above the maximum 65535`,
  `mode: "paralel" is not one of parallel, sequence`, `missing required property program`.
- **`oneOf` / `anyOf` failures** report the errors of the best-matching branch, not "matches none of 2 schemas": a branch
  whose `const` / `enum` discriminator property matches is chosen first, then the branch with the fewest errors at the
  deepest location (VS Code's heuristic). The full list of branches is in the help popup.
- **Conformance**: the JSON-Schema-Test-Suite (github.com/json-schema-org/JSON-Schema-Test-Suite, MIT) is vendored, as the
  yaml-test-suite and toml-test are. Every required test of every supported dialect must pass, and the `optional/format`
  tests for the formats cfgedit checks. The suite's `remotes` are served by the resolver from the vendored copy.

**Applicable schemas.** For completion and help at a location, the engine walks from the root along the instance path,
collecting subschemas through `properties`, `patternProperties`, `additionalProperties`, `items` / `prefixItems`, `$ref`,
`allOf`, `if` / `then` / `else` and `dependentSchemas`. For `anyOf` / `oneOf` it keeps the branches the current value does
not contradict. A branch is dropped when its evaluation on the value gives a `type`, `const` or one-value `enum` failure at
the value or at one of its direct members, a `not` failure at the value itself, or an `additionalProperties` /
`unevaluatedProperties` failure at the value that names a member the value has. A branch that fails only because required
properties are missing still applies, since the value may still be being written. When every branch is dropped, all of
them apply. A place reached through several kept branches is not allowed only when every branch forbids it: a member one
branch allows is allowed. Suggestions are the union over the applicable schemas.

### XSD engine

Built on .NET's `System.Xml.Schema`, so XSD semantics are not reimplemented.

- **Loading**: the schemas named by `xsi:schemaLocation` / `xsi:noNamespaceSchemaLocation`, a catalog or the user's pick go
  into an `XmlSchemaSet` through the resolver and are compiled once. The validating reader never loads schemas itself.
- **Validation**: an `XmlReader` with `ValidationType.Schema` and `ReportValidationWarnings` runs over the same decoded text
  as the well-formedness check. Each `ValidationEventArgs` position is mapped to a node or attribute through the CST start
  positions that the XML cross-check already pairs with the reader's.
- **Completion**: `XmlSchemaValidator`'s push API is replayed along the target element's ancestry and its earlier siblings
  (`ValidateElement`, attributes, `ValidateEndOfAttributes`, `SkipToEndElement`), then `GetExpectedParticles()` gives the
  elements valid at the insert position (so sequence order is respected) and `GetExpectedAttributes()` the attributes, with
  `XmlSchemaUse.Required` marking required ones. Simple types give enumerations (value choices), facets (help text) and the
  kind check.
- **Help**: `xs:annotation/xs:documentation` of the element or attribute declaration, else of its type; English
  (`xml:lang="en"` or none) preferred.
- `xsi:type` and substitution groups work as .NET implements them.

## TUI

Nothing here changes behaviour when a file has no schema.

**Marks.** A row with an error gets a red `✗` in a one-column gutter left of the expander, a warning a yellow `!`, and the
failing part is drawn in the error or warning style. A collapsed node with problems inside shows a dim mark, so collapsing
never hides them. The title shows the count: `schema: cmdr config ✗ 2 ! 1`.

**Detail line.** The focused part's problem comes first (replacing the rest of the line; `(+n)` counts the others). Otherwise
the line is the path, two spaces and the kind, then `—` and the description on one line (its white space collapsed),
cut with an ellipsis at the width: `$.groups[0].items[2].stop.method  string — How cmdr stops the process.` Without a
description the line ends after the kind. The value is not on the line (the tree shows it, `c` copies it). The
description is the value's own when the value is one of the schema's allowed values and that value has a description
(`enumDescriptions`, or the XSD documentation of the enumeration); otherwise it is the help's description of the place
(for an XML attribute, the attribute's own). A table cell's line keeps the path, the kind and the cell's value, cut at
the width. The rule is one helper (`ValueRows.Described`) that the detail line and F1 both use.

**Help (F1, `?`).** A dialog titled with the path, 80 columns wide or the screen's width when narrower, as tall as its
text up to the screen. The text is read-only and wrapped; when it is taller than the screen allows it scrolls, with a
scroll bar in the column the text leaves. The help of an allowed value with a description is the value as the tree shows
it, a blank line, then the description (`HelpContent.ValueLines`). Otherwise it is the place's help (see the table of
keys). No filter line and no highlight. `?` opens the same dialog as F1 wherever F1 does, and is text in an open field.

**Patterns (display only).** A `pattern` is shown with its visible characters written out (`A` as `A`, `.` as
`\.`, a syntax character escaped), the tab, line feed, vertical tab, form feed and carriage return as their letter
escapes, and NUL as `\0` unless a digit follows. The escapes of invisible characters stay as written, and the help lists
each one under "In the pattern:" with its Unicode name (`PatternText`). A rewrite is used only when parsing it gives the
same tree as the original (`\1` followed by `0` is not rewritten to `\10`), and an unparsable pattern is shown as
written. Messages (`does not match the pattern`) use the same text. Validation, the saved file and the XSD help keep the
schema's pattern text as it is. XSD regexes are a different dialect and are not rewritten.

**Keys** (the exact keys are checked against the existing map and the hints line with the pty driver):

| Key | Behaviour |
|---|---|
| F8 / Shift+F8 | Next / previous problem, in document order, expanding collapsed nodes as search does |
| `!` | Problems list: every diagnostic with its path and message; Enter jumps to it |
| F1, `?` | Help dialog for the focused part (see Help above): title, description, type, allowed values with their descriptions, default, examples, required, deprecated, schema location. Up/Down, Page Up/Page Down, Home/End scroll it; Esc, Enter, F1, `?` and `q` close it |
| Ctrl+K | Schema picker |

**Add dialog.** With a schema, the key step becomes a list (the shared list dialog, see Value editor): the properties the
schema allows and the object does not have yet, required ones first and marked `*`, deprecated ones last and dim; the
rows are the names, and the pane beside the list shows the highlighted key's description, type, default and flags. Typing
filters the names. `Other key…` is shown, whatever the filter, when other keys are allowed. Choosing one goes to the type step
with only the allowed kinds offered and the schema's kind preselected, and the value starts at the schema's `default`. A
place with one kind inserts at once instead, and null does not count as a kind beside another: `type: ["string", "null"]`
is one kind (its skeleton is `""`, or `null` when the default is `null`), so the add inserts it at once and `t` changes the
kind afterwards. Two or more non-null kinds keep the dialog.
A new object whose schema has required properties is inserted with them, each at its default or the empty value of its
kind, as one undo step. The required members come in the order the schema declares them, not the order of the
`required` lists: a required name that some applicable schema declares in its `properties` is placed in the order of
its first declaration (the schemas in location order, each in the order of its properties), and the other required
names follow in the order of the `required` lists. So cmdr's command is inserted as `name`, then `program`. For an array whose items are `oneOf` / `anyOf` variants (cmdr's command and group), the dialog
asks which variant, by each branch's `title`. For XML, the lists are the elements valid at the insert position and the
attributes not present yet.

**Lists.** Every list a schema gives is one dialog (`ListRowsDialog`): a filter line on top (`Type to filter` while it is
empty; typing keeps the rows whose text contains it, ignoring case), then the rows, then a pane for the highlighted row.
Each row is short (a name, with `*` after a required one; a variant's title; a value, with `(default)`), so the dialog
stays narrow; the pane holds the description, and for a key or an element its type, default and flags. Side by side
when the dialog is at least 63 columns wide (the pane takes the rest of 90 at most), otherwise the pane is four rows
under the list, and it is dropped when fewer than three list rows would remain. `Other key…`, `Edit as text…` and the
like are extra rows: always shown, never filtered, and not in the pane. The dialog is sized for all the rows, so typing
does not resize it, and the list scrolls with a scroll bar when the rows overflow. Up/Down, Page Up/Page Down, Home and
End move in the list from the filter line; Enter picks; Esc cancels.

**Value editor.** An enum, a const or a boolean is a choice list, as booleans are today, with each value's description
in the pane (a value the schema gives no description has none).
A string with `examples` or a `default` offers them in a suggestion list (Down or Ctrl+Space opens it; typing filters it).
A schema problem with the typed value shows under the field as a warning while typing, but Enter still commits:
the schema advises, it does not refuse (decision 4). Format errors (a bad number) still refuse, as today.

**Type menu (`t`).** The kinds the schema allows come first; the others follow below a separator and stay available.

**Table editor.** The columns also include the item schema's required properties that no row has yet. Cells with problems
use the error style. Optional schema properties do not become columns, so tables stay as narrow as their data.

**Schema picker.** One dialog: `Automatic` (with what it would pick and why), `None`, `Choose file…`, the catalog
entries (type to filter), recently used schemas, and `URL…`. The pick is stored in the settings, not in the file. A second
choice, `Write the reference into the file`, adds the format's reference (`$schema`, the YAML modeline, `#:schema`,
the `xsi` attributes and the `xmlns:xsi` declaration) as an ordinary undoable edit.

**Text mode.** No diagnostics while the text does not parse; validation runs again when the tree returns.

**`--check`.** Also validates against the schema, unless `--no-schema`, and prints `path:line:col: error: message` (or
`warning:`) per problem. Exit code 1 for a parse error or a schema error, 0 otherwise (warnings do not fail). `--check`
never prompts and never fetches: a remote schema comes from the cache or is reported as unavailable.

## cmdr and logvu (last milestone)

- The schemas live in the repository, `schemas/cmdr-config.schema.json` and `schemas/logvu-config.schema.json`, with
  descriptions taken from the user guides. Their `$id` is a stable URL (decision 3), and cfgedit embeds them under it,
  so `"$schema": "<that URL>"` works offline in cfgedit and online in VS Code.
- cmdr's config model gets a `$schema` property, kept on save and written into new configs. logvu's loader rejects
  unknown members, so its document gets the property too.
- cmdr's items: a `oneOf` of two titled branches — Command (`required: [program]`) and Group (`required: [items]`, `not: { required:
  [program] }`, as the loader decides by `program`) — so errors talk about the right kind (best branch) and the add dialog
  lists Command / Group as variants. Enums (`mode`, `stop.method`, `leftovers`, `stdin`, …) list the C# names.
- **Drift tests**: every property of the source-generated `JsonTypeInfo` of each config type is in the schema with a
  compatible type, every schema property is read by the model, the enums match, and a corpus of sample configs is accepted
  by the loader exactly when the schema accepts it (for the rules a schema can express).
- What the schema cannot express stays in cmdr's `Validate`: unique sibling names, group depth, log path conflicts, the
  base-file chain and placeholder syntax. This matters for dropping cmdr's edit mode: cfgedit would not report those
  until cmdr loads the file. A possible later extension is a catalog entry naming an external check command
  (`cmdr --check <file>`) whose `path:line:col` output cfgedit shows as diagnostics.

## Engineering rules

All rules of `cfgedit-design.md` apply. In addition:

- A schema never changes the file on its own and never blocks an edit, a save or a quit.
- A broken, slow or hostile schema degrades to "no schema" with a message: caps on documents, sizes, `$ref` depth,
  alias expansion and regex time; nothing is fetched outside the resolver.
- Schema errors are `CfgeditException`s with the schema's URI and, for JSON Schema documents, its `line:col`.
- Tests use independent oracles: the JSON-Schema-Test-Suite, .NET's own XSD validation results, exact message text, and
  driver cells for marks and the gutter.

## Milestones

1. **S1 JSON Schema engine.** Instance view for the JSON family, compiled schemas, all five dialects, exact numbers,
   pattern translation, messages and best-branch reporting, resolver for embedded and local schemas, conformance suite.
2. **S2 Association and diagnostics.** In-file references, `--schema` / `--no-schema`, settings, catalogs, gutter marks,
   title count, detail line, F8, problems list, `--check`.
3. **S3 Completion and help (JSON family).** Applicable-schema walk, add dialog, variant choice, required members on
   insert, value suggestions, type menu order, F1 help, table columns, schema picker with "write reference".
4. **S4 YAML and TOML.** Their instance views (aliases, merges, documents, date-times) and reference conventions.
5. **S5 XSD.** Loading, validation mapping, `XmlSchemaValidator` completion, documentation, xsi reference writing.
6. **S6 Remote schemas** (if decided). Fetch, cache, policy prompts, SchemaStore catalog.
7. **S7 cmdr and logvu.** Schemas, `$schema` in both loaders, drift tests, user guide updates.

A tracker section is added to `docs/cfgedit-tracker.md` when S1 starts.

## Decisions (user, 2026-11-27: the recommendations below are accepted)

1. **Remote schemas.** cfgedit fetches nothing today. Recommended: off by default; when a schema or `$ref` is remote,
   ask once per host (`Fetch` / `Not now` / `Never for this host`, Fetch as the default since the user opened the file),
   remember the answer in the settings, cache what was fetched, and never fetch in `--check`. Without it, SchemaStore
   schemas work only after saving them locally.
2. **Own JSON Schema evaluator or JsonSchema.Net** (json-everything, MIT). Recommended: own, because completion needs
   the applicable-schema walk and annotations either way, and the official test suite is a stronger oracle than a second
   implementation. JsonSchema.Net could still be a test-only cross-check, as Tomlyn and YamlDotNet are.
3. **The `$id` URL for cmdr's and logvu's schemas.** Recommended: the raw GitHub URL of the file on `main`
   (`https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/…`), which VS Code can fetch if the repository is
   public, and which cfgedit never fetches because it embeds the schema.
4. **Advisory or strict.** Recommended: schema problems never refuse an edit or a save (a schema can be wrong or out of
   date). The alternative is a Confirm on save while there are errors.
5. **Default dialect** for a schema without `$schema`: draft-07 recommended (VS Code and SchemaStore), against the
   newest, 2020-12.
