# Archives in termex: design

Status: agreed on 2026-12-28. All steps are done.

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
tabs. Alt+C copies the marked entries to the folder of the other side: out of the archive at once, or into the folder that the archive
shows, as a change that waits for the save. Unlike the browser above a document, this one has marks and copy and stays open after a copy.
There is no move, since it would delete files before the archive is saved.

**Memory.** Only the list of entries is kept in memory. Contents are streamed, or written to a temporary folder that is removed with the tab.
A tar.gz is unpacked to disk once, so that single files can be read.

**Save.** A new archive is written and then takes the place of the old one, so a failure leaves the old one. In a folder that cannot be written the archive is written in place; if that fails part way, the new archive is kept and the error names it. Entries of a zip that did not
change are copied without compressing them again. .NET's own update mode is not used: it holds changed entries in memory.

### How it is built

Three layers. The first two are in `Shared.Core/Archives` and know nothing of the UI.

**`ArchiveStore`** (internal) is one opened archive: its path, its format and a stamp of the file (length, modified time).
- Contents are always read by a forward pass of `ArchiveOpener`, which stops after the last entry that is wanted. An entry is known by its raw
  name and its occurrence (the n-th entry of that name), since 7z may list its entries in another order than it unpacks them.
- A compressed tar is first unpacked to one plain `.tar` in the temporary folder, and read from there. Everything else is read from the archive.
- Before a read the stamp is compared, and a changed file is an `ArchiveException` that says to refresh.
- It is reference counted, since a copy may still read from it when the tab is closed or the archive is read again. The last release removes
  the temporary folder.
- The temporary folder is `termex-archive-….tmp`, for the user only, in `TMPDIR`, else `/var/tmp` on Linux (`/tmp` is often in memory), else the
  temporary folder of the system. It holds a lock file that stays open. Folders whose lock is free were left by a crash, and are removed when the
  next one is made.

**`ArchiveListing`** is an immutable tree of what the tab shows: the entries that `ArchivePlanner` accepts, with the pending changes laid over them.
It gives the children of a folder, opens the content of a file, and makes an `ArchiveSelection` for the extract job. Entries that the planner refuses
are not in the tree. The tab says how many there are, and lists them with their reasons.

**`ArchiveDocument`** holds the store, the listing, the pending changes and the undo history. It is used on the UI thread; a listing can be read
on any thread.

**Copying out** is the extract job with a selection: the entries are read relative to the folder shown, so the staging, conflicts, checks and
link rules are those of Extract. The content of a file that several selected entries share (hard links) is written once and copied.

**Pending changes** are a set of removed paths and a map of added paths, each naming a file on disk that is read when the archive is saved. They
do not depend on positions in the archive, so when the archive changed on disk they are applied again to its new version, and the user is told to
check them before saving.

**Saving**
1. The new archive is written in the temporary folder. A tar.gz is compressed as it is written, so the progress is that of the compression.
2. It is read back and compared with what the tab shows: names, kinds and sizes.
3. It replaces the archive with `AtomicFile`, as the editors save: written beside it, then swapped, keeping owner, mode and links. An archive with hard links is written in place, from a complete copy beside it.

- **zip:** the local header, data and data descriptor of an unchanged entry are copied as they are, and so is its record in the central directory,
  with the new offset. Names, comments, extra fields and compression methods stay as they were.
- **tar, tar.gz:** the blocks of an unchanged entry are copied, with the extended headers before it, so devices, sparse files and owners are kept.
- **A path that is replaced or deleted** loses every entry of that path, so that an older duplicate does not come back. Entries the planner refused
  stay, unless they are in a deleted folder.
- **A hard link** whose file is replaced or deleted becomes a file with the old contents.
- **Read-only:** a zip that is split or has data before it or overlapping entries, a tar whose blocks do not match what .NET reads, and every
  other format. The tab says why.

**Tab**
- The list is the browser's `FileListView` with another source of folders. An entry's path in it is the archive's path followed by its own.
- A State column shows `added`, `replaced` and `deleted` in green, yellow and red. It is there only while there are changes. Deleted entries stay
  listed until the save.
- Enter opens a text file in a read-only text tab. Other files must be copied out first.
- Keys: Space, Right, Enter, Backspace, Alt+S, Ctrl+F and F5 as in the browser; Alt+C copy out, Alt+X extract the whole archive, Del, Ctrl+Z,
  Ctrl+Y and Ctrl+S.
- Questions and problems of a copy that the archive tab started are shown in that tab.
- The status names what runs: `Saving 45%` and then `Checking…`, `Reading 45%`, `Reading files…`, `Opening a.txt…`. Esc cancels it. A percentage
  of a read is only known for a compressed tar, from the bytes read of its file. All of it runs on worker threads, so other tabs stay usable.
