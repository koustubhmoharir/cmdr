# json-schema-test-suite fixtures

Copied from https://github.com/json-schema-org/JSON-Schema-Test-Suite at the tag `Test-JSON-Schema-Acceptance-1.041` (commit 245a45abc90190c0bff04d97e6d2b541b4bb9f12, dated 2026-11-03; fetched 2026-11-27). This is the newest tag in the repository. The repository's GitHub "latest release" is `23.1.0` (2023-05-12), which predates this tag. The licence is in LICENSE (MIT, Copyright (c) 2012 Julian Berman).

The `tests/` directories hold one JSON file per keyword group, each an array of test groups with a `schema`, and `tests` (each with `description`, `data` and `valid`). The `optional/` subdirectories hold the optional cases, including `optional/format/`. `remotes/` holds the remote schemas that the tests refer to by URL.

Copied: `tests/draft4`, `tests/draft6`, `tests/draft7`, `tests/draft2019-09` and `tests/draft2020-12` (whole directories, including `optional/`), `remotes/` (whole directory) and `LICENSE`. Not copied: `tests/draft3`, `tests/draft-next`, `tests/latest`, `tests/v1`, `bin/`, `output-tests/`, `annotations/`, `test-schema.json`, `output-test-schema.json` and the repository's other files.

File counts (`.json` files):

| Draft | Required (top level) | Optional (under `optional/`) |
| --- | --- | --- |
| draft4 | 30 | 13 |
| draft6 | 36 | 16 |
| draft7 | 37 | 27 |
| draft2019-09 | 46 | 32 |
| draft2020-12 | 46 | 34 |

Plus 79 files under `remotes/`. The total is 397 files including LICENSE. Files are byte-exact copies.
