# 09: Close the phase

**What to do:** Prove it on a real install and document it.

**Blocked by:** 08.

**Status:** in progress (reviewed and fixed; merge and release remain)

- [ ] Real run: clear the server cache, then a Reset option, then Restore; FiveM joins after each (resets,`n      Restore and the second client's server cache done; the main 33 GB cache only by hand, in check A)
- [ ] Real run: Clear all, with `game-storage` unchanged
- [x] Full suite green; clean rebuild with zero warnings
- [ ] Two-axis code review done and its findings fixed
- [x] `AGENTS.md`, `README.md`, the changelog and the spec status updated

**Spec:** `.scratch/fivem-cleanup/spec.md`

## Comments

Review of the branch, 2026-12-25: correctness and unsafe deletes, with adversarial tests in a scratch
copy. No unsafe delete was found. Found and fixed, each with a regression test:

1. Only the newest five backups were kept, so small clears and restores could push out the only
   backup of something else. The last backup of each item now stays.
2. FiveM making a folder again in the middle of a restore ended it with an exception. The item is now
   reported and the others are restored.
3. A read-only `fivem.cfg` left a temporary file behind at each try (`AtomicFile`).
4. A read-only file came back writable.
5. A backup cut short stayed on disk for good; it may hold logins.
6. A backup folder that cannot be written told the user to close FiveM. A full drive gets the same new
   message; that case is mapped from the Windows error and was not reproduced.
