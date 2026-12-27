# Archives in termex: design

Status: agreed on 2026-12-28. Steps 1 and 2 are done.

An archive is a file, not a directory, and termex does not show it as one. There are two features: extracting an archive from the
browser, and an archive tab to look into one and change it.

| Step | Content |
| --- | --- |
| 1 | Extract, for zip, tar and tar.gz |
| 2 | SharpCompress, so that 7z, rar, tar.xz, tar.bz2 and tar.zst can be extracted too |
| 3 | Archive tab: browse, preview, open read-only, copy out, with a split browser |
| 4 | Add, replace, delete and save, for zip, tar and tar.gz |

Not included: archives with a password, and creating a new archive.

## Extract

Alt+X, or Extract… in the menus, on one file in a permanent browser. The dialog says first what the archive contains, and offers only
the layouts that differ for it. `target` stays that literal word, so the choices do not move while a location is typed.

One top-level directory:

```
foo-1.2.zip contains directory: foo-1.2 with 214 items
Target location: [~/downloads                ]
Choose layout
(•) target/foo-1.2/<214 items>
( ) target/<214 items>
( ) target/[foo-1.2    ]/<214 items>
```

No top-level directory:

```
foo-1.2.zip contains 214 items without a top-level directory
Target location: [~/downloads                ]
Choose layout
(•) target/[foo-1.2    ]/<214 items>
( ) target/<214 items>
```

- **Items** are what lands directly in the folder that holds `<214 items>`, folders and files, not what is nested below them.
- **Top-level directory:** every entry is below one folder. An archive of one file has none, and its default is `target/<1 item>`.
- **New name:** the archive's name without its extension (`.tar.gz` is one extension). It can be edited.
- **Target:** the other side's folder in a split, else the browser's folder. It completes folders as Copy does, and has the same
  Create intermediate directories option.
- **Reading:** a zip has a list of its entries, but a tar.gz must be read to its end. The dialog opens at once, says
  `Reading foo.tar.gz…`, and shows the layouts when the list is known. Closing it stops the reading.
- **Left out:** when entries are unsafe or not supported, a line below the layouts says how many.
- **Colours:** the archive's name is in the file colour, folder names in the folder colour, the counts in a colour of their own, labels in
  the section colour, and `without a top-level directory` and warnings in the warning colour.

### The job

Extract is a file job (`FileJobKind.Extract`), so it runs in the background, shows its progress and can be cancelled as Copy can.

1. The archive is unpacked into a new folder `.termex-….tmp` in the target, already in the chosen layout. Nothing else is touched.
2. The results are moved into the target by the existing move job, on the same volume, so by renames. Name conflicts, merges, open
   documents and overwriting work as for a move, with its dialogs. They name the archive and not the temporary folder.
3. The temporary folder is removed, whatever happened. What the user skipped is still in the archive.

A cancel or an error in the first part leaves the target as it was, and folders created for it are removed.

### Rules for entries

The content of an archive is not trusted.

| Entry | What happens |
| --- | --- |
| A path that is absolute or has a `..` part | Left out and reported |
| A name that the system does not allow | Left out and reported |
| A symbolic link whose target is absolute, leaves the extracted tree, or has `..` after another part | Left out and reported |
| A symbolic link otherwise | Created after all files, so that nothing is written through a link |
| A hard link | A copy of the file it names, which must be in the archive before it |
| A device or a pipe | Left out and reported |
| The same path twice | The last one counts, as with tar. Names that only differ in case on Windows: the later one is left out and reported |
| A damaged entry, a wrong checksum, more data than declared, a password | The whole extraction stops, and nothing is placed |

- `.` parts and empty parts of a path are dropped. In a zip `\` separates folders too, since some Windows tools write it.
- **Space:** when the total size is known and larger than the free space, the job stops before writing.
- **Kept:** the modified time, and on Linux the permission bits as the umask allows, never setuid, setgid or sticky. A folder is always
  writable for its owner. The owner is not kept.
- On Windows the mark of a file downloaded from the internet is not passed on to the extracted files yet.

### 7z, rar and the other tar formats

These are read with SharpCompress (pure C#, MIT) behind `IArchiveReader`. zip, tar and gzip stay with .NET. Only its readers and decompressors
are used, never its own extraction to disk, so that the rules above apply to every format.

- **Version:** 0.50.12 or later. Version 1.0.0 is withdrawn, although its number is higher: it reads every file of a solid 7z from the start of the
  block, which takes minutes for a small archive. Versions up to 0.47.4 have a known vulnerability in the extraction to disk.
- **7z:** the library does not compare the checksum of the contents, so termex does.
- **rar:** read with the forward reader, which checks CRC-32 and BLAKE2. The random access one does not. A split archive (`.part1.rar`, or `.rar` with
  `.r00` …) is read from all its parts, whichever part is chosen, and is refused when a part is missing.
- **xz:** the library stops after the first stream. termex goes on, since a file may hold several.
- **bz2, xz, zst** are only read when they hold a tar, as gzip is.
- **zst:** its checksum is optional. The zstd program writes one by default; without it, damage to the contents of a file may go unnoticed.
- **Quick scan:** 7z and rar have a list of their entries, so the dialog does not wait for the contents to be unpacked, except when the
  target of a link is stored as contents.
- **Split 7z or zip** (`.7z.001`): refused with a message that says so.

## Archive tab

A tab of its own (an editor session) rather than a virtual directory in the browser:

- The browser's code works on paths of the file system: opening, copying, Git, recent files and Find in files. An entry has no such path.
- A change means that the archive is written again, so it waits for Ctrl+S, with `*` in the tab. In a folder it would look immediate.
- Delete has no Trash. In the tab it can be undone until the save.
- Archives have duplicate and invalid names, which can be shown and marked there.

It uses the browser's columns, colours, marks, sorting and keys. Files are previewed with Right and opened read-only with Enter.

**Split browser.** Ctrl+O shows a directory browser above the archive, F6 changes sides, and the divider can be dragged, as in editor
tabs. Alt+C copies the marked entries to the folder of the other side: out of the archive at once, or into the folder under the archive's
cursor as a change that waits for the save. Unlike the browser above a document, this one has marks and copy and stays open after a copy.
There is no move, since it would delete files before the archive is saved.

**Memory.** Only the list of entries is kept in memory. Contents are streamed, or written to a temporary folder that is removed with the tab.
A tar.gz is unpacked to disk once, so that single files can be read.

**Save.** A new archive is written beside the old one and then takes its place, so a failure leaves the old one. Entries of a zip that did
not change are copied without compressing them again. .NET's own update mode is not used: it holds changed entries in memory.
