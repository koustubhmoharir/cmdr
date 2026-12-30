# Third-party notices

dbx, smgr and termex are published as single executables that include the third-party components below. Each
component is used under its own licence, reproduced or referenced here. Build-only tools (compilers, analyzers, source
link, GitVersion, the IL linker tasks) are not shipped and are not listed.

The versions are the ones the build resolves. When a dependency changes, update this file (`dotnet list src/<App> package
--include-transitive` lists them).

## Components

| Component | Version | Licence | Copyright | Project |
|---|---|---|---|---|
| Terminal.Gui (fork, built from the `Terminal.Gui` submodule) | 2.6.0 | MIT | Copyright 2007-2011 Novell Inc; Copyright 2017 Microsoft Corp | https://github.com/gui-cs/Terminal.Gui |
| Terminal.Gui.Editor | 2.5.7 | MIT | Copyright (c) gui.cs | https://github.com/tui-cs/Editor |
| Asciidoctor (not shipped; the AsciiDoc parser of mdedit is written after its rules) | 2.0.26 | MIT | Copyright (C) 2012-present Dan Allen, Sarah White, Ryan Waldron, and the individual contributors to Asciidoctor | https://github.com/asciidoctor/asciidoctor |
| ColorHelper | 1.8.1 | MIT | Artyom Gritsuk (author) | https://github.com/iamartyom/ColorHelper |
| JetBrains.Annotations | 2026.2.0 | MIT | Copyright (c) 2016-2025 JetBrains s.r.o. | https://www.jetbrains.com/help/resharper/Code_Analysis__Code_Annotations.html |
| Markdig | 1.4.2 | BSD-2-Clause | Copyright (c) Alexandre Mutel | https://github.com/xoofx/markdig |
| Microsoft.Data.Sqlite, Microsoft.Data.Sqlite.Core | 10.0.0 | MIT | © Microsoft Corporation | https://github.com/dotnet/efcore |
| Microsoft.Extensions.Configuration, .Abstractions, .Binder, .FileExtensions, .Json | 10.0.13 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.13 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Microsoft.Extensions.FileProviders.Abstractions, .Physical | 10.0.13 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Microsoft.Extensions.FileSystemGlobbing | 10.0.13 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Microsoft.Extensions.Logging.Abstractions | 10.0.7 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Microsoft.Extensions.Options, .Primitives | 10.0.13 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Onigwrap (includes Oniguruma) | 1.0.11 | MIT; Oniguruma: BSD-2-Clause | Copyright (c) 2024 Aikawa Yataro; Oniguruma: Copyright (c) 2002-2021 K.Kosako | https://github.com/aikawayataro/Onigwrap |
| Oracle.ManagedDataAccess.Core | 23.26.400 | [Oracle Free Distribution, Hosting, and Use Terms and Conditions](https://www.nuget.org/packages/Oracle.ManagedDataAccess.Core/23.26.400/License) | Copyright © 2026, Oracle and/or its affiliates | https://www.oracle.com/database/technologies/appdev/dotnet.html |
| SharpCompress | 0.50.12 | MIT | Copyright (c) 2014 Adam Hathcock | https://github.com/adamhathcock/sharpcompress |
| SQLitePCLRaw.bundle_e_sqlite3, SQLitePCLRaw.config.e_sqlite3, SQLitePCLRaw.provider.e_sqlite3, SQLitePCLRaw.core | 3.0.2 | [Apache-2.0](https://www.apache.org/licenses/LICENSE-2.0) | Copyright 2014-2025 SourceGear, LLC | https://github.com/ericsink/SQLitePCL.raw |
| SourceGear.sqlite3 | 3.50.4.2 | Package metadata does not declare a licence. SQLite is [public domain](https://sqlite.org/copyright.html) | Copyright 2014-2025 SourceGear, LLC | https://sqlite.org/ |
| System.IO.Abstractions, TestableIO.System.IO.Abstractions, TestableIO.System.IO.Abstractions.Wrappers | 22.2.0 | MIT | Copyright © Tatham Oddie & friends 2010-2026 | https://github.com/TestableIO/System.IO.Abstractions |
| Testably.Abstractions.FileSystem.Interface | 10.3.0 | MIT | Copyright (c) 2024-2026 Testably | https://github.com/Testably/Testably.Abstractions |
| TextMateSharp, TextMateSharp.Grammars | 2.0.4 | MIT | Daniel Peñalba (author) | https://github.com/danipen/TextMateSharp |
| Tomlyn | 2.11.1 | BSD-2-Clause | Copyright (c) Alexandre Mutel | https://github.com/xoofx/Tomlyn |
| Wcwidth | 4.0.1 | MIT | Patrik Svensson and contributors (authors) | https://github.com/spectreconsole/wcwidth |
| YamlDotNet | 18.1.2 | MIT | Copyright (c) Antoine Aubry and contributors | https://github.com/aaubry/YamlDotNet |
| Everything SDK (`Everything64.dll`, `EverythingARM64.dll`, in `third-party/everything-sdk`); Windows builds only, used when Everything is running | as vendored (no version recorded) | MIT | Copyright (C) 2022 David Carpenter | https://www.voidtools.com/support/everything/sdk/ |
| JSON Schema meta-schemas (draft-04, -06, -07, 2019-09, 2020-12; embedded in cfgedit) | as fetched 2026-11-27 | BSD-3-Clause (offered as BSD-3-Clause or AFL-3.0; used under BSD-3-Clause) | Copyright (c) 2022 JSON Schema Specification Authors | https://github.com/json-schema-org/json-schema-spec |
| W3C XML namespace schema, `xml.xsd` (embedded in cfgedit) | as fetched 2026-11-28 | W3C Document License (2023 version), unchanged copy | W3C (the file has no copyright line; the licence's notice form is Copyright © 2023 W3C®) | https://www.w3.org/2001/xml.xsd |

Where the package declares no copyright line, the table names its authors as the package metadata gives them.

The Microsoft.Extensions packages and Onigwrap carry their own `THIRD-PARTY-NOTICES.TXT` for code they incorporate.
Those notices apply as published with the packages; for the Microsoft packages see
https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT. Oniguruma's licence, from Onigwrap's notices, is
reproduced below.

## MIT License

Applies to every component above marked MIT, with that component's copyright line.

```
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## BSD 2-Clause License

Applies to Markdig, Tomlyn and Oniguruma, with each component's copyright line.

```
Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following
   disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following
   disclaimer in the documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF
THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## W3C Document License (2023)

Applies to `xml.xsd` (the XML namespace schema), embedded unchanged. The file has no licence or copyright statement of its
own. The W3C publishes its public documents under this licence (https://www.w3.org/copyright/document-license-2023/); the
full text is also in `src/Cfgedit.Core/Schema/Embedded/W3C-DOCUMENT-LICENSE-2023.txt`.

```
W3C Document License (2023 version), as published at https://www.w3.org/copyright/document-license-2023/
Status: this document is in effect since 1 January 2023.

Public documents on the W3C site are provided by the copyright holders under the following license.

License

By using and/or copying this document, or the W3C document from which this statement is linked, you (the licensee) agree that you have read, understood, and will comply with the following terms and conditions:

Permission to copy, and distribute the contents of this document, or the W3C document from which this statement is linked, in any medium for any purpose and without fee or royalty is hereby granted, provided that you include the following on ALL copies of the document, or portions thereof, that you use:

  1. A link or URL to the original W3C document.
  2. The pre-existing copyright notice of the original author, or if it doesn't exist, a notice (hypertext is preferred, but a textual representation is permitted) of the form: "Copyright © [$date-of-document] World Wide Web Consortium. https://www.w3.org/copyright/document-license-2023/"
  3. If it exists, the STATUS of the W3C document.

When space permits, inclusion of the full text of this NOTICE should be provided. We request that authorship attribution be provided in any software, documents, or other items or products that you create pursuant to the implementation of the contents of this document, or any portion thereof.

No right to create modifications or derivatives of W3C documents is granted pursuant to this license, except as follows: To facilitate implementation of the technical specifications set forth in this document, anyone may prepare and distribute derivative works and portions of this document in software, in supporting materials accompanying software, and in documentation of software, PROVIDED that all such works include the notice below. HOWEVER, the publication of derivative works of this document for use as a technical specification is expressly prohibited.

In addition, "Code Components" (Web IDL in sections clearly marked as Web IDL; and W3C-defined markup (HTML, CSS, etc.) and computer programming language code clearly marked as code examples) are licensed under the W3C Software License.

The notice is:

Copyright © 2023 W3C®. This software or document includes material copied from or derived from [title and URI of the W3C document].

Disclaimers

THIS DOCUMENT IS PROVIDED "AS IS," AND COPYRIGHT HOLDERS MAKE NO REPRESENTATIONS OR WARRANTIES, EXPRESS OR IMPLIED, INCLUDING, BUT NOT LIMITED TO, WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE, NON-INFRINGEMENT, OR TITLE; THAT THE CONTENTS OF THE DOCUMENT ARE SUITABLE FOR ANY PURPOSE; NOR THAT THE IMPLEMENTATION OF SUCH CONTENTS WILL NOT INFRINGE ANY THIRD PARTY PATENTS, COPYRIGHTS, TRADEMARKS OR OTHER RIGHTS.

COPYRIGHT HOLDERS WILL NOT BE LIABLE FOR ANY DIRECT, INDIRECT, SPECIAL OR CONSEQUENTIAL DAMAGES ARISING OUT OF ANY USE OF THE DOCUMENT OR THE PERFORMANCE OR IMPLEMENTATION OF THE CONTENTS THEREOF.

The name and trademarks of copyright holders may NOT be used in advertising or publicity pertaining to this document or its contents without specific, written prior permission. Title to copyright in this document will at all times remain with copyright holders.

Versions

This version: https://www.w3.org/copyright/document-license-2023/
Latest version: https://www.w3.org/copyright/document-license/
Previous version: https://www.w3.org/copyright/document-license-2015/

Changes since the previous document

The 2023 version updates the identification of the copyright holder.
```

## BSD 3-Clause License

Applies to the JSON Schema meta-schemas, with their copyright line.

```
Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following
   disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following
   disclaimer in the documentation and/or other materials provided with the distribution.
3. Neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote
   products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF
THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
