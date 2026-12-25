# 01: Check on a real install what is safe to clear

**Type:** research (manual, in-game; no app code)

**What to do:** Confirm the spec's "To verify" list on a real FiveM Legacy install before anything
is built on it. Nothing is deleted: folders are RENAMED (instant, no copy of a 33 GB cache) and
small files are copied, so every step can be undone.

**Blocked by:** none.

**Status:** resolved

## Steps

Close FiveM before each change. After each one: start FiveM, join a usual server, note the result,
close FiveM, then undo (delete what FiveM recreated, rename the original back) unless noted.

Before starting, copy `%appdata%\CitizenFX` to a safe place and note the size of
`data\game-storage`.

| Check | Change | Must be true |
| --- | --- | --- |
| A. Server cache | rename `server-cache` and `server-cache-priv` | joins; the files download again |
| B. FiveM cache | rename `data\cache` | starts; the folder comes back by itself |
| C. Browser cache | rename only the cache folders listed in the spec inside `nui-storage` | in-game pages work and logins remain |
| D. Browser data | rename the whole `nui-storage` | starts; note which logins and settings were lost |
| E. Logs, crashes | rename `logs` and `crashes` | starts; the folders come back |
| F. Keybinds | delete the `rbind` lines of `fivem.cfg` | default keys work, both FiveM's and a server's |
| G. Keybinds, if F leaves no keys | also delete the `unbindall` line | default keys work |
| H. FiveM settings | restore `fivem.cfg`, delete its `seta` lines | starts with default options; keys unchanged |
| I. Graphics | rename `gta5_settings.xml` | starts; the file comes back |
| J. KVP | rename `kvs` | starts and joins; note what was reset |
| K. Everything | all of the above at once | starts and joins; `game-storage` kept its size |

Also record, with FiveM open and then with a second client open: the names of its processes, and
whether the second client writes its own settings or keybinds file.

- [x] Checks A to K have a recorded result
- [x] Process names recorded for one and two clients
- [x] The install is back to its original state
- [x] The spec is updated: verified options marked, failed ones changed or dropped

**Spec:** `.scratch/fivem-cleanup/spec.md`

## Comments

Run on a real FiveM Legacy install, 2026-12-24. Backup and parked folders: `D:\FiveM-safety-check`.

**Process names.** Every process name starts with `FiveM`; match the prefix, because the rest
varies with the game build.

- One client: `FiveM`, `FiveM_b3889_GTAProcess`, `FiveM_ChromeBrowser`, `FiveM_DumpServer`,
  `FiveM_ROSLauncher`, `FiveM_ROSService`.
- Second client adds: another `FiveM`, `FiveM_cl2_b3889_GTAProcess`, `FiveM_cl2_ChromeBrowser`,
  `FiveM_cl2_ROSLauncher`, `FiveM_cl2_ROSService`.

**Second client's files.** It has no settings or keybinds file of its own. The shared
`fivem.cfg` was written while both clients were open, so options 7 and 8 affect both; which
client wrote it was not established.

| Check | Result |
| --- | --- |
| A. Server cache | PASS. Started, downloaded again and joined; both folders came back; `game-storage` unchanged (15,565.4 MB, 112 files) |
| B. FiveM cache | PASS. Slower start; joined; `data\cache` came back by itself. The join downloaded 7 of the server's 14 cached files (22 MB): exactly the ones the original cache did not hold (they were first seen in check A, while `data\cache` was in place). The other 7 were reused and the 33 GB cache was kept, so clearing `data\cache` does not clear the server cache |
| C. Browser cache | PASS. Pages worked; logins and saved page settings remained. `nui-storage` went from 1.4 GB to 93 MB; FiveM recreated only the folders it needed. Browser data is kept per server (`context-server_<id>`), so clearing one server's page data is possible later; small `DawnGraphiteCache` / `DawnWebGPUCache` folders (~0.5 MB each) were left in place |

**Paused 2026-12-24 after check C.** The install is back to its original state. Resume at check D
(whole `nui-storage` aside), then E to K. A, B and C cover the server cache, FiveM cache and browser
cache options; logs and crash reports still need check E.

**Changed order.** The remaining options are built first and stay on the branch; the checks are then
done with the launcher itself (clear one option, look in the game, Restore). Nothing is released
before its check passes. Extra checks for options that did not exist when the table was written:

- L. Second client server cache: `-cl2` starts, downloads again and joins.
- M. Second client browser cache: `-cl2` pages work and its logins remain.
- N. Second client browser data: `-cl2` starts and joins; note which logins were lost.
- O. Second client KVP: `-cl2` starts and joins; note what was reset.
- P. Restore: after a reset, the old keys, settings, logins and KVP are back in the game.

**From the source, still to confirm in the game.** F: default keys come back by themselves, so G is not
needed. I: without `gta5_settings.xml` FiveM copies an existing GTA V settings file or uses defaults.
J: RedM keeps its KVP in the same folder, so it is reset too.

**Round 1, with the launcher itself (2026-12-25, test build of `a5d9a76`).** FiveM cache, logs and crash
reports cleared together.

| Check | Result |
| --- | --- |
| B again, by the launcher | PASS. FiveM started and joined; `data\cache` came back (100 MB) |
| E. Logs, crashes | PASS. Both folders came back by themselves |

Server cache, browser data, `game-storage` and KVP kept their size, the 671 keybinds are still there,
and no trash folder was left. No backup was made, as designed: these options need none.

Found: with no backup yet the Backups section is hidden, so the tester could not tell where Restore
would be.

**Round 2, with the launcher itself (2026-12-25, test build of `c3c5e33`).**

| Check | Result |
| --- | --- |
| F. Keybinds | PASS. The server's default keys worked in the game with `unbindall` left in place, so G is not needed |
| P. Restore, keybinds | PASS. The user's keys came back in the game. On disk: the same 671 lines as the copy taken before all checks, and the 230 settings lines still there |

The restore made its own safety backup first (3 keybinds, those FiveM had saved since the reset).

**Round 3, with the launcher itself (2026-12-25).** FiveM settings and graphics settings together.

| Check | Result |
| --- | --- |
| H. FiveM settings | PASS. 185 of the 230 saved options changed while reset, among them the custom crosshair, nickname, FPS counter and Discord presence, and the game-profile options (`profile_*`); the 671 keybinds stayed |
| I. Graphics settings | PASS. FiveM created the file again by itself, with other values |
| P. Restore, settings and graphics | PASS. The user saw everything come back; on disk all 230 options and the graphics file match the backup exactly |

The option's description should name what people notice: crosshair, nickname, FPS counter.

**Round 4, with the launcher itself (2026-12-25), partly done.** Browser data and KVP were cleared and
restored without opening FiveM in between, so D and J still have no result in the game.

| Check | Result |
| --- | --- |
| P. Restore, browser data and KVP | PASS on disk. All 1,365 browser files and 12 KVP files match an independent copy taken before |

Found: clearing browser data also took the browser cache (1.35 GB), which a restore cannot bring back.
Fixed: the cache now stays, on a clean and on a restore. D must be checked with the cache kept, a
state no earlier check covered.

**Round 4 in the game (2026-12-25, test build of `d4e7795`).** Browser data and KVP cleared together,
with the browser cache kept.

| Check | Result |
| --- | --- |
| D. Browser data | PASS. FiveM started and joined with a fresh profile beside the kept cache folders. What the user lost meanwhile was not reported |
| J. KVP | PASS. FiveM started and joined; it made a new KVP database |
| P. Restore, browser data and KVP | PASS. The user saw everything come back. FiveM ran again after the restore, so 47 of 1,377 files differ from the backup: logs, cookies, databases and small GPU cache indexes it rewrites or rotates at every start |

The cache folder made while the data was reset survived the restore, as intended.

**Round 5, second client (2026-12-25), not finished.** All four options were cleared and the backup
restored. The user thinks not everything came back, without naming what.

| Check | Result |
| --- | --- |
| P. Restore, second client | PASS on disk. The backup held all 765 original files, byte for byte. After the restore none is missing; 725 are identical and the 40 others are files FiveM rewrites at every start |
| L, M, N, O | OPEN. The second client started, but nothing shows it joined a server: its server cache is still empty and its restored KVP and per-server page data were never touched |

The user meant the two caches, which are not in a backup by design. Found: the tab did not say which
options can be restored. Fixed: every row says "Can be restored" or "Deleted for good", and the
confirmation lists the two kinds apart.

**Round 5, second report (2026-12-25 03:52).** The user reports that the second client joined and all
looks right. The install does not show that join: FiveM's logs hold two second-client sessions
(03:40:01-03:40:46 after the clean, 03:42:55-03:43:13 after the restore), neither with a connection,
and no FiveM file was written after 03:45. So: starting after a clean and after a restore PASS; joining
a server with the second client is still OPEN (L to O).

**Round 5 finished (2026-12-25 04:00, test build of `78aeb75`).** The second client's four options were
cleared again, it joined a server, and the backup was restored.

| Check | Result |
| --- | --- |
| L. Second client server cache | PASS. The log shows the connection; 55.5 MB downloaded again |
| M, N. Second client browser cache and data | PASS. Joined with a fresh profile |
| O. Second client KVP | PASS. Joined with no KVP |
| P. Restore, second client | PASS. The user saw it done correctly; the 7 KVP files are identical. FiveM ran again right after, so 79 browser files differ from the backup: logs, databases, and the browser's own components (text-to-speech, certificate lists), which it had updated |

The main client kept its 671 keybinds and its KVP throughout.

**Not run:** K, everything at once, as one step in the game. Every option passed alone or in a group, and
clearing and restoring all of them together was compared file by file on a copy of a real install.
