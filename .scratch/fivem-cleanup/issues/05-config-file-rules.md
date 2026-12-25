# 05: Edit fivem.cfg by lines

**What to build:** The pure rules that split `fivem.cfg` into keybinds, settings and everything
else, remove one kind, and put one kind back from a backup. No file access and no UI.

**Blocked by:** 01 (checks F, G and H decide which lines belong to keybinds).

**Status:** open

- [ ] Removing keybinds keeps every other line byte-exact and in order, and the same for settings
- [ ] `unbindall` is handled as ticket 01 found
- [ ] Quoted values, non-ASCII bytes, blank lines, comments and line endings survive
- [ ] Putting one kind back replaces only that kind's lines
- [ ] A file with nothing to remove comes out identical

**Spec:** `.scratch/fivem-cleanup/spec.md`
