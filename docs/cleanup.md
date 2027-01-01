# Clean up disk

A tab of [smgr](smgr.md) that shows what can be deleted to free disk space, and how much each part would free, and deletes what you
tick. It works on Linux and Windows, as your own user or, after a [notice](#as-root-or-administrator), as root or administrator. The design is in
[cleanup-design.md](cleanup-design.md).

It is the third tab of smgr. Run `smgr cleanup`, or `smgr cleanup <config.json>` to use a [config](#config) of your own, or choose the
tab from smgr's Alt+T menu. Showing it only checks; nothing is deleted until you press Del and answer the question.

## As root or administrator

An elevated smgr (see [smgr.md](smgr.md#running-as-administrator)) first shows what is at risk, in place of the list, and checks nothing
until you press **Continue as root** (**Continue as administrator** on Windows) with Enter, Space or a click. Until then F4, Ctrl+O and
Ctrl+P work, and the other keys of the list do nothing. You are asked once: the answer holds until smgr closes, whatever config you load or save.

After that it works as for your own user, with these differences:

- Files of other users, and of the system, may be deleted too, when they pass the other checks.
- The questions before a deletion say that smgr runs as root or administrator, and how many of the items belong to other users.
- Under sudo, you are still the one the check is for: `~`, the config, and the folders of Claude in `/tmp` are yours, and an item is another
  user's when it is not yours.
- As root, a process that cannot be looked into makes the use of every item unknown, whoever owns the process. This can be so in a
  container. Such items are under **Not safe to delete**, where you can tick them.
- git refuses a repository that belongs to a user other than you and root, so nothing in such a repository is safe to delete.

To clean up as yourself, quit and run `smgr cleanup`.

## Use

Each category shows **Waiting**, **Checking** with a spinner, or its result. Once the check finishes, the largest
categories appear first in each section. Expand a category to see its items grouped by folder. The two lines above
the hints show the full path and warning for an item, or explain what deleting a category costs.

- **Safe to delete** contains items that passed the checks. The config sets the initial ticks here.
- **Not safe to delete** shows why other items failed. After the scan you can tick recently changed items, items
  with future timestamps, and items in use or whose use is unknown. Ticking a folder or category skips disabled boxes.
  Del asks you to confirm these warnings before the usual permanent deletion question.
- A disabled box means there is nothing selectable in that row. Empty files and directories can be ticked.
  A size of `?` is unknown. A total with `≥` counts only the sizes known so far.

| Key | Action |
|---|---|
| Right / Left | Expand a row / collapse it, or go to its parent |
| Alt+0 | Open or close all |
| Space, or a click on the box | Tick or untick an item, folder group or whole category |
| Enter, or double-click | Open [termex](termex.md) on the folder of the item or category, in the same terminal |
| Del | Delete what is ticked, after a question |
| F5 | Check again. Safe selections stay and unsafe selections reset |
| F4 | Edit the config, in the same tab. Saving it checks again |
| Ctrl+O | [Choose another config](#several-configs), also while the config is being edited |
| Ctrl+S | Save the config that is being edited |
| Esc | Stop the check or the deletion |
| Ctrl+P, or right-click | All commands |

- **Last used** colors dates like the directory browser, with separate colors for the last day, week, 30 days,
  365 days and older entries. The time of day keeps its own color.
- **The header** shows when the check was made, the size of what is ticked, and the free space before and after.
- **`cannot be rebuilt`** marks the categories whose items do not come back, such as logs. They start unticked.
- **`Paths not found`** lists the paths of the config that are not on this computer. Look at it after editing `excluded`: a path
  with a typing error protects nothing.

**Deleting is permanent.** Nothing goes to the Trash, as that would free no space. The items are not checked again when you
press Del, so look at the time of the check. When it is more than an hour old, the question says so and offers to check again.
A file that is open in another program, such as termex, is not known to the cleanup. Links are deleted as links; what they point to is not touched.
On Linux a folder that was swapped for a link after the check is not followed either: that item stays, with the reason.

**Enter** runs the termex beside smgr, or else the one on the `PATH`, on the folder: the folder itself, or the one that holds a file. Quit termex to
come back; the list is as you left it, without a new check.

## Windows

Windows scans the following locations by default. The installer and log categories start unticked.
Visual Studio can extract a fresh copy of its installer during a scheduled background check, even when
you have not started an update. Wait for setup and downloads to finish before removing these files. Removing diagnostic logs
permanently loses their troubleshooting history.

| Category | Windows location |
|---|---|
| `visualStudioInstaller` | Extracted Visual Studio installers in random 8.3 folders with matching setup executables, version metadata and resources. Idle for 3 days |
| `visualStudioPackages` | Individual Visual Studio and Windows SDK packages in a temporary setup cache identified by multiple Diagnostics Hub and Visual Studio packages. Idle for 7 days |
| `windowsInstallerDownloads` | Visual Studio bootstrapper files under `VS\Setup\<GUID>` and VS Code update executables beside update metadata in `vscode-stable-system-x64`. Idle for 7 days |
| `windowsDiagnosticLogs` | Excel primary logs in `Diagnostics\EXCEL` and Remote Desktop traces in `DiagOutputDir\RdClientAutoTrace`. Idle for 7 days |
| `windowsSwap` | `%TEMP%\<GUID>\swap.vhdx` appears under **Not safe to delete** for information only. No override is available |
| `sqlServerLogs` | [SQL Server transaction logs](#sql-server-transaction-logs) in the instances' data and log folders and in LocalDB's folders. For information only |
| `goBuildTemp`, `msbuildTemp` | `go-build<digits>` and `MSBuildTemp<letters or digits>` under the Windows temporary folder |
| `dotnetBundles` | Unpacked versions under `%TEMP%\.net` |
| `goBuildCache` | `%LOCALAPPDATA%\go-build` or a configured `GOCACHE` folder named `go-build` |
| `nugetHttpCache` | Files under `%LOCALAPPDATA%\NuGet\v3-cache` |
| `npmCache` | `%LOCALAPPDATA%\npm-cache\_cacache` |

Disabling `windowsSwap` hides the size. Windows cleanup still protects every file named `swap.vhdx`
and any candidate folder that contains one.

Windows also supports configured `testOutput` and `dotnetBuildOutput` folders. For example, with
`"allowed": ["C:/work"]` and `"dotnetBuildOutput": { "folders": ["C:/work/artifacts/bin"] }` under
`categories`, the scanner looks for paths such as `C:/work/artifacts/bin/MyApp/Debug`. Other categories in
the table below, apart from `sqlServerLogs`, are Linux-only.

The scanner compares the owner SID with the current user and refuses trees containing reparse points
(including junctions) or offline entries. It briefly requests exclusive delete access on each entry and
closes the handle without deleting anything. A sharing conflict triggers an in-use warning. Other failures
to establish exclusive access trigger an unknown-use warning. This check may briefly block a competing open.
It can miss activity such as mapped images without an open handle and use from another system. Stop builds
and applications that use the selected folders and refresh with F5 before deleting.

## What it finds

| Category | What | Unused for | Ticked |
|---|---|---|---|
| `goBuildCache` | Entries of the Go build cache. Those over 20 MB after 4 hours | 2 days | yes |
| `goBuildTemp` | Work folders of Go builds in `/tmp` | 3 hours | yes |
| `msbuildTemp` | Temp folders of MSBuild in `/tmp` whose process has ended | 6 hours | yes |
| `dotnetPipes` | Debugger pipes in `/tmp` of .NET processes that have ended | | yes |
| `vitestCaches` | Vitest transform caches in `/tmp` | 1 day | yes |
| `testRepositories` | Throwaway git repositories of tests in `/tmp`, with no remote | 7 days | yes |
| `emptyTempFolders` | Empty folders in `/tmp` with a name of 6 letters and digits | 6 hours | yes |
| `dotnetBundles` | Unpacked copies of single-file .NET apps in `~/.net` | 3 days | yes |
| `testOutput` | Test results, coverage, logs and debugger binaries of your projects | 3 days | yes |
| `dotnetBuildOutput` | `debug*` and `release*` build output of .NET projects | 14 days | no |
| `nugetHttpCache` | The NuGet download cache. Installed packages stay | 1 day | no |
| `npmCache` | The npm download cache | 1 hour | no |
| `claudeScratch` | Session folders of Claude in `/tmp`. Cannot be rebuilt | 7 days | no |
| `workerLogs` | Logs of worker agents in `/tmp`. Cannot be rebuilt | 7 days | no |
| `sqlServerLogs` | [SQL Server transaction logs](#sql-server-transaction-logs) in `/var/opt/mssql/data`. For information only | | never |

`testOutput` and `dotnetBuildOutput` look only in the folders that the config names.

In every category, an item is classified as safe only when it is yours (when [elevated](#as-root-or-administrator), anyone's), in an allowed folder, not excluded, not used by a process, and
unused for the time above. In a git repository it must also be ignored by git, with no tracked file in it. A process of the host
or of another container cannot be seen. A file that has another hard link elsewhere counts as freeing nothing.

## SQL Server transaction logs

The `*.ldf` files appear under **Not safe to delete** with their sizes, and cannot be ticked. No category ever deletes a `*.ldf`
file, or a folder that holds one, also when `sqlServerLogs` is disabled. To shrink a log, run [dbx](dbx.md), open
Transaction logs (Alt+T) and press F5. SQL Server's folders are usually closed to ordinary users. The category then says so:
run smgr as root or administrator to see the sizes. Logs of SQL Server in a container, or on another path, are found only when
`folders` names where they are. On Windows the folders are `MSSQL\DATA` of each instance under Program Files, the instances'
default data and log folders from the registry, your home folder and the LocalDB instance folders.

## Config

Every setting has a default, so no config is needed. The tab uses `cleanup.json` beside smgr's settings
(`~/.local/share/smgr` on Linux, `%LOCALAPPDATA%\smgr` on Windows), and F4 offers to make it. Any other `.json` file with this
`$schema` can be given as `smgr cleanup <file>`, so a config can be kept in a repository. termex opens such a file in its config editor.

```jsonc
{
  "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cleanup-config.schema.json",
  "version": 1,
  "allowed": ["/srv/devshare/projects", "/srv/devshare/artifacts"],
  "excluded": ["XldrHelper", "./keep"],
  "categories": {
    "testOutput": { "folders": ["/srv/devshare/projects"] },
    "dotnetBuildOutput": { "selected": false, "idle": "14d", "folders": ["/srv/devshare/artifacts/*/bin"] },
    "vitestCaches": { "enabled": false }
  }
}
```

- `allowed`: more folders whose contents may be deleted. `/tmp` and the caches in the home folder always are.
- `excluded`: a path protects itself and all below it. A name without a `/` protects every file and folder of that name, and
  may have `*` and `?`. For one entry beside the config, write `./keep`.
- `categories`: for each, `enabled`, `selected` (whether it starts ticked), `folders` (in place of its own; `*` stands for one
  folder name) and `idle` (a whole number and `m`, `h` or `d`). `goBuildCache` also has `largeIdle` and `largeSize`.

**Paths** are absolute, start with `~/`, or are relative to the folder of the config, with `/`. When the config is in a git
repository, a relative path must stay in it; the other forms may point anywhere. One config can serve several computers, with
Linux and Windows: a path that is not there, or is of the other system, is no error.

### Several configs

smgr keeps a list of cleanup configs, and Clean up disk shows one of them at a time. Ctrl+O opens the menu of configs, also while a config is
being edited:

- **Default**, which is `cleanup.json` beside smgr's settings, and the listed configs. A dot marks the loaded one. A config is shown as its folder
  and file, such as `devcontainer/cleanup.json`, with more folders where two would look the same. One whose file is missing is faint, and choosing
  it only says so.
- **Open config file…** chooses a `.json` file, adds it to the list and loads it. A file that is not a cleanup config or does not load is refused.
- **Remove from list…** takes a config out of the list. The file stays, and a loaded config stays loaded.

Loading another config checks the disk again. Unsaved changes of the config being edited are asked about first, and then a deletion that is still
running, which is stopped only if you say so.

The tab is named `Clean up disk` with the default config. With another, the window title and the Alt+T menu name it, such as
`Clean up disk: devcontainer/cleanup.json`, and the tab row has the short form `Cleanup: devcontainer`.

smgr starts Clean up disk with the config loaded last. When that file is missing, the default is used and the tab says so, and the file is tried
again the next time. `smgr cleanup <file>` adds the file to the list and loads it.
