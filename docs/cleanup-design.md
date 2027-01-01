# Cleanup design

A tab of smgr that shows what can be deleted to free disk space, how much each part would free, and deletes what the user
chose. It replaces a shell script (`clean-disk.sh`), whose categories and conditions are the starting point.

Linux and Windows share `src/Cleanup.Core` and `src/Cleanup.Tui`. On 2026-12-19 the Linux scanner listed the same
22,991 items (19.4 GB) as the script's dry run with `--all`, in 6 to 8 seconds instead of 67.

## Decisions (2026-12-19)

- **Built-in logic, parameters in a config.** The categories, how their items are found and when an item is safe to delete
  are code. The config sets only parameters: allowed and excluded locations, folders, idle times, other thresholds, and
  whether a category is on and starts ticked. A config cannot define a category or remove a safety check.
- **Every parameter has a default**, so the tab works with no config. The defaults name only places every user has (the temp
  folder and the caches in the home folder). Folders of projects and build output come from the config.
- **Opening the tab only scans.** Deleting is always a key, then a question. Nothing is automatic or scheduled.
- **One check, with its time shown.** The items are not checked again before they are deleted, as that adds little. The tab shows
  when the check was made, and the question warns when that is more than an hour ago and offers a new check.
- **Deletion is permanent**, since the Trash would free nothing.
- **Platform checks.** Linux takes a process snapshot from `/proc`. Windows checks sharing during the tree walk,
  uses the current user SID for ownership and reads allocation, link counts and change times from file handles.
  See the [Windows investigation](cleanup-windows-questions.md) for measurements and open questions.
- **One config for both systems.** A category exists on some systems and is not shown on the others. A path of the other
  system is valid and ignored.

## Decisions (2026-12-30)

- **It is a tab of [smgr](smgr.md)**, the third, and no longer of termex. termex opens a cleanup config in its config editor.
- **Files open in termex are no longer known to it**, and so are no longer kept: it runs in another program.
- **Enter opens termex** on the folder, in the same terminal, and returning does not check again.
- **Several configs.** smgr lists cleanup configs in its settings and the tab switches between them with Ctrl+O. One config is loaded at a time:
  switching replaces the tab's check, list and ticks, after the same questions as quitting. The command line has no option for this.

## Decisions (2026-12-31)

- **It runs elevated after a notice.** As root or administrator the tab first says what is at risk and checks nothing until the user
  continues; then it works in full, on the items of any user. Deleting with these checks and questions is safer than deleting with
  sudo commands, which is what a refusal leads to. The answer holds until smgr closes and is not stored. The scan refuses an elevated
  run by itself unless its caller says that the user agreed (`CleanupEnvironment.AllowElevated`).
- **Under sudo it stands for the user who ran it** (`SUDO_UID`): for the owner of an item and for `/tmp/claude-<uid>`.
- **The deletion on Linux goes by folder handles**, elevated or not (see [Deletion](#deletion)).

## Decisions (2027-01-02)

- **SQL Server transaction logs are shown for information only.** They are often large, but deleting one damages its database.
  The tab shows their sizes and says to truncate them with dbx. No category deletes a `*.ldf` file, on either system and on any
  letter case.
- **A closed folder is not an empty one.** This category says which folder it cannot read, as SQL Server's folders are usually
  closed to ordinary users.

## Configuration

`cleanup.json`, with `schemas/cleanup-config.schema.json`. Comments and trailing commas are allowed, an unknown member is an
error, and a newer `version` is refused, as in cmdr and logvu.

```jsonc
{
  "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cleanup-config.schema.json",
  "version": 1,
  "allowed": ["/srv/devshare/projects", "/srv/devshare/artifacts"], // added to the built-in ones
  "excluded": ["XldrHelper", "~/projects/keep"],
  "categories": {
    "dotnetBuildOutput": { "selected": false, "idle": "14d", "folders": ["/srv/devshare/artifacts/*/bin"] },
    "vitestCaches": { "enabled": false }
  }
}
```

- `allowed`: folders whose contents may be deleted, besides the built-in ones. Absolute (`/x`, `C:\x` or `C:/x`), starting
  with `~/`, or relative to the folder of the file (`x`, `./x`, `../x`, with `/`).
- `excluded`: such a path protects that path and all below it. A relative one needs a `/`, such as `./keep`. A name without a `/`, which may have `*` and `?`,
  protects every entry of that name and all below it. An item is also refused when something protected is inside it.
- Each category takes `enabled`, `selected` and `folders`. `folders` replaces the default, and a `*` stands for one folder
  name. The categories whose items have no telling names (`dotnetBundles`, `dotnetBuildOutput`, `nugetHttpCache`, `claudeScratch`,
  `workerLogs`) take only folders with the expected name, so that a wrong folder offers nothing. All but `dotnetPipes` take `idle`: a whole number and `m`, `h` or `d`. `goBuildCache` also takes `largeIdle` and
  `largeSize` (a whole number and `KB`, `MB` or `GB`, of 1,024).

| Category | Items | Idle | Ticked |
| --- | --- | --- | --- |
| `goBuildCache` | Cache entries `xx/<hex>-a` and `-d` in `$GOCACHE`, or `~/.cache/go-build`. Entries over 20 MB after 4 hours | 2d | yes |
| `goBuildTemp` | `go-build<digits>` in the temp folder | 3h | yes |
| `msbuildTemp` | `MSBuildTemp<name>`, and `MSBuild<pid>` whose process has ended | 6h | yes |
| `dotnetPipes` | `clr-debug-pipe-<pid>-…` and `dotnet-diagnostic-<pid>-…` whose process has ended | | yes |
| `vitestCaches` | 21-character folders that hold only `ssr` | 1d | yes |
| `testRepositories` | `tmp` and 8 characters, holding only a `.git` with no remote. Only the times of files count | 7d | yes |
| `emptyTempFolders` | Empty folders with a name of 6 letters and digits | 6h | yes |
| `dotnetBundles` | `<app>/<version>` in `~/.net` | 3d | yes |
| `testOutput` | `TestResults`, `test-results`, `playwright-report`, `coverage`, `lazygitk/test/_results/*`, `__debug_bin<digits>`, `*.log` below `.treesheet`, at most 6 levels down | 3d | yes |
| `dotnetBuildOutput` | `<project>/debug*` and `release*` in a `bin` folder, with no file in an `App_Data`. The change time counts, as copied files keep their modification time | 14d | no |
| `nugetHttpCache` | Files in `~/.local/share/NuGet/http-cache` | 1d | no |
| `npmCache` | `~/.npm/_cacache` | 1h | no |
| `claudeScratch` | `s/<number>` and `-<project>/<session>` in `/tmp/claude-<uid>`. Cannot be rebuilt | 7d | no |
| `workerLogs` | Files in `/tmp/worker-agent-logs-*`. Cannot be rebuilt | 7d | no |

## Safety

One function decides whether an item may go, and the scan calls it for each item. It refuses an item when:

1. it is not strictly below an allowed location, by its physical path, or a link, a mount point or another user's (when elevated and agreed, the
   owner does not matter; on Windows a reparse point or an offline entry is still refused);
2. it is, or contains, the home folder, an allowed location, a folder of a category, the config or the current folder;
3. it is excluded, or something excluded is inside it;
4. it is in a git repository that does not ignore it, or that tracks something in it;
5. a process has it, or something in it, open, mapped, as its program or as its current folder;
6. something in it changed within the idle time, or has a time in the future;
7. part of it cannot be read, or is on another file system;
8. the category's own condition does not hold.

Only rules 5 and 6 allow an override. If a process of the same user cannot be inspected, rule 5 flags usage as unknown.
The scan completes the other checks even after either warning. Only a fully measured item that passed all other checks
can be selected for an override. The additional confirmation lists counts and sizes by reason and defaults to Cancel.
The deletion uses the approved items from that scan without repeating the walk.

Processes of other users in the same container can never be read, so the result counts them for the tab to show. As root every process should
be readable, so one that is not makes the usage unknown, whoever owns it. A `.git` that a program leaves in
a shared folder such as `/tmp` makes rule 4 refuse everything in it, with the path of that `.git` as the reason. Links are never followed. Processes of the host or of other containers cannot be seen, so the idle time is the only guard
against them.

git is run from the `PATH`, never from the current folder, with its optional locks, its file system monitor, its hooks, every
transport and its traces switched off, so that no config, of a repository or of the user, makes it run a program or write a file. git
itself refuses a repository of a user other than the current one and, under sudo, the one who ran it.

**Size** is the disk space that deleting the item gives back: allocated blocks, with a file that has more hard links than
the item holds counted as nothing.

## Deletion

The deletion takes only what the check listed and the user ticked, and never follows a link.

On Linux it does not go by path, as another program that can write to a folder on the way (in `/tmp`, or in a user's own folder) could
replace a folder by a link between the look and the removal, and lead the deletion elsewhere. Each item is reached from `/`, one name at a
time along the physical path that the check resolved, opening each folder from its parent's handle without following a link; a name on the way
that has become a link is an error. Folders are listed through their handles, and entries are removed from their parent's handle. A folder on
another device than the item's parent is not entered. A folder that is mounted a second time on the same device (a bind mount) is not told apart
by this. It is an option of a delete job (`FileJobRequest.ByFolderHandles`); termex's deletions go by path. At most 32 folders of an item are held
open; one further up is opened again as `..` of its child, and checked to be the same folder.

Windows has no such protection: the deletion goes by path, and a folder that is swapped for a junction while it runs can lead it elsewhere,
with the rights that smgr has.

## A config in a repository

The same file can be used on several machines, with Windows and Linux. A path that does not apply is no error:

- A path of the other system (`C:\x` on Linux, `/x` on Windows) is ignored.
- A folder in `folders` that does not exist is skipped. A category with none of its folders shows that in place of a size.
- A folder in `allowed` that does not exist allows nothing.
- A path in `excluded` that does not exist protects nothing. It may be a typing error, so the tab lists the configured paths of
  this system that are not there.
- `~/` is the home folder on both systems.
- **A relative path must stay in the repository** (decided 2026-12-19): when the file is in a git repository, the nearest one, a
  relative path that leads out of it is an error, by its text or through a link. So a file that came with a checkout cannot reach
  the rest of the disk with one. Absolute and `~/` paths have no such limit, and without a repository a relative path has none.
  A file that is reached through a link counts where it really is.

## The tab

The tab shows two expanded sections, **Safe to delete** and **Not safe to delete**. Both have totals and start
with collapsed categories. Within a category the browser’s `PathRuns` algorithm groups path-ordered items in a
single pass. Groups of three or more items start expanded. Siblings are sorted by size after grouping.
A group checkbox acts only on eligible items below it. The group path itself is never a deletion target.

Enabled categories appear in built-in order while waiting or checking. Active rows have a spinner and report
candidate counts every 256 items. Results replace the progress text as each category finishes. A partial total
shows `≥` and an unknown size shows `?`. Empty items remain selectable. The name column stops at 52 columns,
with warnings after Last used. Narrow screens show a warning marker and details under the list.

| Key | Action |
| --- | --- |
| Up, Down, PgUp, PgDn, Home, End, wheel | Move |
| Right, Left | Expand; collapse, or go to the row above |
| Alt+0 | Expand or collapse all, as in the browser |
| Space, or a click on the box | Tick or untick an item, folder group or whole category |
| Enter, double-click | Open termex on the folder of the item or category |
| Del | Delete the ticked items, after a question |
| F5 | Check again. Only safe selections carry over |
| F4 | The config, in the same tab. The check runs again when it was saved |
| Ctrl+O | The menu of configs |
| Esc | Stop the check or the deletion |
| Ctrl+P, right-click | All commands |

- Categories are ordered by size once the check has ended.
- The two rows above the hints explain the row under the cursor: why it is safe and what it costs, or the path and the reason.
- After a deletion its items leave the list, and the time of the check stays. What could not be deleted stays, with the reason.
- It is a tab of smgr, which uses `cleanup.json` beside smgr's settings, or another config that was chosen or named by `smgr cleanup <file>`,
  whose `$schema` names the schema. Without the default file all parameters have their defaults, and F4 offers to make it.
