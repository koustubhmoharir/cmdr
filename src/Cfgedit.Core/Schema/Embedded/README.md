# Embedded JSON Schema meta-schemas

Fetched on 2026-11-27 from json-schema.org, following redirects, with `Accept: application/schema+json, application/json`. No redirect changed the URL.

- `draft-04.json`: http://json-schema.org/draft-04/schema
- `draft-06.json`: http://json-schema.org/draft-06/schema
- `draft-07.json`: http://json-schema.org/draft-07/schema
- `2019-09.json`: https://json-schema.org/draft/2019-09/schema
- `2019-09-meta-core.json`, `2019-09-meta-applicator.json`, `2019-09-meta-validation.json`, `2019-09-meta-meta-data.json`, `2019-09-meta-format.json`, `2019-09-meta-content.json`: https://json-schema.org/draft/2019-09/meta/<name> (`core`, `applicator`, `validation`, `meta-data`, `format`, `content`)
- `2020-12.json`: https://json-schema.org/draft/2020-12/schema
- `2020-12-meta-core.json`, `2020-12-meta-applicator.json`, `2020-12-meta-unevaluated.json`, `2020-12-meta-validation.json`, `2020-12-meta-meta-data.json`, `2020-12-meta-format-annotation.json`, `2020-12-meta-format-assertion.json`, `2020-12-meta-content.json`: https://json-schema.org/draft/2020-12/meta/<name> (`core`, `applicator`, `unevaluated`, `validation`, `meta-data`, `format-annotation`, `format-assertion`, `content`)

Each file's `$id` (`id` for draft-04) equals its URL, with or without a trailing `#`.

Licence: the meta-schemas come from https://github.com/json-schema-org/json-schema-spec, whose LICENSE file is copied here as `LICENSE`. It offers the contents under either the BSD 3-clause licence or the Academic Free License v3.0 (the repository's README says so). Copyright (c) 2022 JSON Schema Specification Authors. The LICENSE was copied from the repository's `main` branch at commit 6c537d36f4781f48c27015e7f2bddaf7bcac0308.

Files are byte-exact copies.

# XML Schema for the XML namespace

- `xml.xsd`: http://www.w3.org/2001/xml.xsd, the XSD schema document for the `xml:` namespace (`http://www.w3.org/XML/1998/namespace`), which schemas import. Fetched on 2026-11-28 with `curl` from https://www.w3.org/2001/xml.xsd (HTTP 200, no redirect). SHA-256 `61960fb3131e38022caad5360e2f33a3382578ab3c80cd58bd74320ede61b20c`. The file carries no licence statement of its own, and no copyright line.
- Licence: the W3C Document License (2023 version), copied here as `W3C-DOCUMENT-LICENSE-2023.txt` from https://www.w3.org/copyright/document-license-2023/ (fetched 2026-11-28). It permits copying and distribution of a W3C document in any medium, unchanged, provided the copies carry a link to the original, the copyright notice and the document's status. The file is a public W3C document, not a Code Component under the W3C Software License, and it is copied unchanged.
- The copy is byte-exact. cfgedit serves it as `http://www.w3.org/2001/xml.xsd` (EmbeddedSchemaSource), so the schemas that import it never fetch it.
