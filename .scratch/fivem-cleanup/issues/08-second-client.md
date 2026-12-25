# 08: The second client's own options

**What to build:** The second client keeps its own server cache, in-game browser profile and KVP.
Each becomes a separate option in a **Second client** group.

**Blocked by:** 07 for browser data and KVP (they need the backup). The two caches only need 04.

**Status:** in progress (the two caches are built; browser data and KVP wait for 07)

- [ ] Four options: server cache, browser cache, browser data, KVP
- [x] The group is shown only when any second-client data exists
- [x] Clearing the main client's options leaves the second client's data alone, and the reverse
- [x] Select all includes the group
- [ ] Backups and restore keep the two clients' data apart
- [x] The names say which client they belong to, also for screen readers and in the confirmation

**Spec:** `.scratch/fivem-cleanup/spec.md`
