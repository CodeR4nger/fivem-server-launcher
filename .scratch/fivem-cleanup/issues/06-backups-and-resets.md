# 06: Reset options, with a backup first

**What to build:** The cleaner removes the options that cannot be downloaded again (browser data,
keybinds, FiveM settings, graphics, KVP), always after a verified backup beside the launcher.

**Blocked by:** 03, 05.

**Status:** in progress (the backup store is built; the resets that use it are not)

- [x] One zip per clean in `fivem-backups`, holding only the options that need it, plus a manifest
- [x] The zip is reopened and checked before anything is removed
- [ ] A failed backup stops the whole clean with nothing changed, caches included
- [x] The five newest backups are kept; an older one is removed only after the new one is verified
- [ ] `fivem.cfg` is rewritten atomically, never deleted
- [ ] Clear all works in one run: backup, then every option
- [ ] A full disk while writing the backup counts as a failed backup

**Spec:** `.scratch/fivem-cleanup/spec.md`

## Comments

- 2026-12-24: `FiveMBackupStore` also covers what ticket 07 needs from it: unpacking one item,
  refusing damaged or edited zips and paths outside the target, and keeping the backup being restored.
- Tried on a real install, reading only: KVP of both clients, `fivem.cfg`, `gta5_settings.xml` and
  the browser data without its caches. 1,383 files, 50 MB zip, 1.6 s to write and verify; every file
  came back identical.
