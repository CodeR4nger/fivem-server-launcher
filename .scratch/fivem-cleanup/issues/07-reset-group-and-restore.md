# 07: The Reset group and Restore in the tab

**What to build:** The tab gains the Reset group and a way back.

**Blocked by:** 04, 06.

**Status:** resolved

- [x] Reset rows appear in their own group; Select all now covers both groups
- [x] With any Reset option selected, the confirmation is red and says a backup is made first
- [x] Restore lists backups by date and contents, newest first, and is absent when there are none
- [x] Restoring asks first, refuses while FiveM runs, and backs up the current state first
- [x] Backup then restore brings back the same bytes for every Reset option
- [x] A zip entry that points outside the allowed targets is refused, as is a damaged zip
- [x] The safety backup a restore makes never pushes out the backup being restored
- [x] Strings in all 11 languages; layout test covers the longer tab

**Spec:** `.scratch/fivem-cleanup/spec.md`
