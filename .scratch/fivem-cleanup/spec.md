# Feature: Clean up FiveM data (choose what to clear, or clear all)

Status: in progress (`issues/` 01–09). Options 1, 2 and 3 passed the safety check. All
options are built on the branch first; none is released before its check passes.

## Problem Statement

Clearing FiveM's cache is the usual first fix for a broken server, and the cache grows without
limit: a real install held 33 GB of it. Doing it by hand means finding the right folders among
others that must not be touched, and guides often tell people to delete whole folders that also
hold logins, keybinds or settings.

## Solution

A **FiveM data** tab in Settings lists everything the launcher can clear, one row per kind, with
its size and what the user loses. Each row has its own checkbox; nothing is preselected.
**Select all** plus one **Clear selected** button covers "clear all". Everything that cannot be
downloaded again is backed up first and can be restored.

FiveM Legacy only.

## What can be cleared

Paths are relative to the FiveM.app directory (`IClientInstallLocator.GetInstallDirectoryAsync`)
or to `%appdata%\CitizenFX`. Sizes are from one real install, 2026-12-24.

| # | Option | What it removes | Size | What the user loses | Backup |
| --- | --- | --- | --- | --- | --- |
| 1 | Server cache | `data\server-cache`, `data\server-cache-priv` | 33.3 GB | Servers download their files again | no |
| 2 | FiveM cache | `data\cache` | 325 MB | Rebuilt by FiveM; next start is slower | no |
| 3 | In-game browser cache | cache folders inside `data\nui-storage` (list below) | part of 1.4 GB | In-game pages load slower once | no |
| 4 | In-game browser data | `data\nui-storage` without the cache folders of option 3 | part of 1.4 GB | Logins, cookies and settings of in-game pages | yes |
| 5 | Logs | `logs` | 87 MB | Old logs | no |
| 6 | Crash reports | `crashes` | 94 MB | Reports needed when asking for support | no |
| 7 | Keybinds | the `bind` and `rbind` lines of `fivem.cfg` | 671 lines | Custom keys for server commands; GTA's own controls stay | yes |
| 8 | FiveM settings | the `seta` lines of `fivem.cfg` | 230 lines | In-game FiveM options | yes |
| 9 | Graphics settings | `gta5_settings.xml` | 2 KB | FiveM's graphics options | yes |
| 10 | Saved server data (KVP) | `kvs` | 10 MB | What servers saved on this PC (HUD layouts, preferences), RedM's included | yes |

Shown in two groups: **Free up space** (1, 2, 3, 5, 6) and **Reset** (4, 7, 8, 9, 10).

- The browser cache folders (3), at the profile root and inside each `context-*` and `Default`
  folder: `Cache`, `Code Cache`, `GPUCache`, `GrShaderCache`, `ShaderCache`,
  `GraphiteDawnCache`, `component_crx_cache`. Option 4 is everything else and
  leaves those folders in place, on a clean and on a restore. (Changed 2026-12-25: it first took the
  cache along, which surprised the tester.)
- **Second client.** `-cl2` keeps its own server cache (`server-cache-cl2`,
  `server-cache-priv-cl2`: 112 MB), in-game browser profile (`nui-storage-cl2`: 496 MB) and KVP
  (`kvs_cl2`). Each is an option of its own, in a **Second client** group shown only when any of
  that data exists: server cache, browser cache, browser data, KVP. Select all includes them. The
  options of the main client never touch them. FiveM's own cache (`data\cache`), logs, crash
  reports and `fivem.cfg` have no second copy, so options 2 and 5 to 9 cover both clients.
  (Changed 2026-12-24: the first draft had one "Include the second client" switch, which could not
  clear one client's data without the other's.)
- **KVP is all or nothing.** It is one LevelDB keyed by resource name, not by server, so
  "only this server" cannot be offered.

### Never touched

`data\game-storage` (15.6 GB: game and Rockstar launcher files), `plugins`, `CitizenFX.ini`,
`favorites.json`, `ros_id.dat`, `redm.cfg`, `rdr3_settings`, and anything not in the table. The code holds an allowlist of what to
remove; there is no "everything except" rule.

## User Stories

1. As a user, I want to see how much space each kind of data takes, so I know what is worth clearing.
2. As a user, I want to choose each kind separately, so I can free space without losing my keys.
3. As a user, I want to select everything at once, so a full clean is two clicks and a confirmation.
4. As a user, I want to read what I will lose before confirming.
5. As a user, I want keybinds, settings, logins and KVP backed up first and restorable.
6. As a user, I want the launcher to refuse while FiveM is open, so it cannot corrupt its files.
7. As a user, I want to see progress on a large clean and an honest result if something could not
   be removed.

## Behaviour

- **Outcome line.** The tab has its own; the status line lives on the Servers page.
- **Tab.** `SettingsTab` gains `FiveMData`. Sizes are measured in the background each time the tab
  opens and after a clean; a row shows "Calculating..." until then. A row whose data does not exist reads "Nothing
  to clear" and cannot be selected. FiveM Legacy not installed → one explanatory line, no rows.
- **Select all** selects every available row in both groups; pressed again it clears the
  selection. The button shows the total: "Clear selected (34.9 GB)", disabled with nothing selected.
- **Confirmation** uses the existing confirm overlay and lists the selected options. When any
  Reset option is selected it is the destructive (red) style and says a backup is made first; the
  cache-only text says those files are deleted for good.
- **FiveM running** → refused with "Close FiveM first", checked after the confirmation and again
  before each folder. Detection covers `FiveM.exe` and its `FiveM_*` subprocesses.
- **Busy.** A clean uses the shared busy state, so connect, open client and Dev mode launch are
  disabled meanwhile. A web link or tray connect is ignored, as during any other busy flow.
- **Order.** All backups are written and verified first; any backup failure stops the clean with
  nothing changed. Then each option runs on its own; one failing does not stop the others.
- **Result.** "Freed 34.9 GB", or "Freed 34.1 GB. Could not clear: Logs". A folder with a file
  in use is left whole and reported, never retried in a loop.
- **`fivem.cfg`** (7, 8) is rewritten, never deleted: only the matching lines are removed, every other line stays
  byte-exact, through the existing atomic write.

## Backups

- `fivem-backups\<yyyy-MM-dd HHmmss>.zip` beside the launcher exe (portable), with one entry
  folder per option and a small manifest of the options inside.
- The five newest are kept.
- **Restore** lists the backups by date and contents, asks for confirmation, refuses while FiveM
  is open, and backs up the current state first. A restored option replaces the current data; for
  7 and 8 only that option's lines are replaced.
- Zip entries are resolved against the allowlisted targets, so an edited zip can never write
  elsewhere.

## Safety rules

1. A target must resolve inside the FiveM.app directory or `%appdata%\CitizenFX`, and that root must
   really look like FiveM (contains `data`, or `fivem.cfg` / `kvs`). Otherwise refuse.
2. Links and junctions are never followed: the link itself is skipped and reported. People move
   the cache to another drive this way.
3. Never run elevated or ask for elevation; access denied is a reported failure.
4. A cache folder is moved into `data\cfxlauncher-trash` in one step and deleted there, the folder
   itself included: that is the state the safety check tested. FiveM never sees a half-emptied
   cache, and an interrupted clean is counted and finished by the next one. (Amended while building:
   the first draft kept the empty folder and deleted file by file in place.)

## Implementation Decisions

- `Domain/FiveMDataOption`: the catalogue above as pure data (id, group, needs backup).
- `Service/FiveMDataCleaner` (seam `IFiveMDataCleaner`): measure, clear, restore. Real I/O over
  injected root directories; runs off the UI thread and reports progress.
- `Service/FiveMConfigFile`: the pure `fivem.cfg` line rules, separate from file access.
- `ViewModels/FiveMDataViewModel`: rows, selection, total, progress. A child of `MainViewModel`,
  as `Browser` is; `MainViewModel` keeps the confirm overlay and busy flow.
- New strings ship in all 11 languages.

## Testing Decisions

- Cleaner tests use real files in a unique temp directory per test: each option removes exactly
  its targets, and a populated `game-storage` and every "never touched" file survive Clear all.
- Also covered: a junction inside a target, a locked file, a missing folder, a wrong root, a failing
  backup (nothing changes), backup then restore round-trip, a zip entry escaping its target.
- `fivem.cfg` tests cover mixed lines, quoted values, non-ASCII bytes and line endings.
- View model tests: selection, select all, totals, FiveM running, partial failure, busy gating.
- Layout test: the new tab at the minimum size in every language.
- Tests never touch the real FiveM install.

## To verify before building (first ticket)

Folder meanings come from one real install, and only the KVP location is backed by FiveM's
source; no official list of safe folders was found. On a COPY of the data, or after a manual
backup:

1. FiveM starts and joins a server after each option on its own, and after Clear all.
2. FiveM rebuilds `data\cache` by itself, and `game-storage` is not downloaded again.
3. Removing the `rbind` lines gives back the default keys. The file runs `unbindall` before them,
   so the defaults may need that line removed as well; if so, option 7 includes it.
4. Removing cache folders alone keeps in-game page logins.
5. The process names to detect, including the second client.

An option that fails its check is dropped or changed here before its ticket is built.

## Delivery order

1. Verification above.
2. The tab with sizes, and the Free up space group.
3. Backups, the Reset group and restore.
4. Second client options.

Select all ships with step 2 and covers the Reset group from step 3.

## Out of Scope

- FiveM Enhanced and RedM: they store data differently and are not verified.
- Clearing one server's cache or KVP, scheduled cleaning, reinstalling or repairing FiveM, and
  Rockstar or GTA V files.
- Editing individual keybinds.
