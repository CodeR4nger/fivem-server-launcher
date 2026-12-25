# 03: Clear the "Free up space" options safely

**What to build:** The cleaner removes the options that need no backup: server cache, FiveM cache,
browser cache, logs and crash reports. All path safety rules land here, because this is the first
code that deletes.

**Blocked by:** 02.

**Status:** resolved for the three confirmed options

- [x] Each option removes exactly its own targets, proven against a full fake install
- [x] `game-storage`, `plugins` and every other "never touched" item survive clearing everything
- [x] A target outside the FiveM roots is refused
- [x] A junction inside a target is skipped and reported, and the files behind it survive
- [x] A locked file is skipped and reported; the rest of the option and the other options still run
- [x] Refused while FiveM runs, checked again right before the first removal
- [x] The result says how much was freed and which options were incomplete
- [x] Progress is reported while it runs
- [ ] An option that needs a backup is refused until ticket 06 exists

**Spec:** `.scratch/fivem-cleanup/spec.md`

## Answer

Built for server cache, FiveM cache and browser cache. Logs and crash reports wait for check E. No
option that needs a backup exists yet, so there is nothing to refuse. A locked file keeps its whole
folder (see the amended safety rule 4 in the spec).
