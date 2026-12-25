# 06: Reset options, with a backup first

**What to build:** The cleaner removes the options that cannot be downloaded again (browser data,
keybinds, FiveM settings, graphics, KVP), always after a verified backup beside the launcher.

**Blocked by:** 03, 05.

**Status:** open

- [ ] One zip per clean in `fivem-backups`, holding only the options that need it, plus a manifest
- [ ] The zip is reopened and checked before anything is removed
- [ ] A failed backup stops the whole clean with nothing changed, caches included
- [ ] The five newest backups are kept; an older one is removed only after the new one is verified
- [ ] `fivem.cfg` is rewritten atomically, never deleted
- [ ] Clear all works in one run: backup, then every option
- [ ] A full disk while writing the backup counts as a failed backup

**Spec:** `.scratch/fivem-cleanup/spec.md`
