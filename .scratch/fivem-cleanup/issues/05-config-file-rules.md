# 05: Edit fivem.cfg by lines

**What to build:** The pure rules that split `fivem.cfg` into keybinds, settings and everything
else, remove one kind, and put one kind back from a backup. No file access and no UI.

**Blocked by:** 01 (checks F, G and H decide which lines belong to keybinds).

**Status:** resolved

- [x] Removing keybinds keeps every other line byte-exact and in order, and the same for settings
- [x] `unbindall` is handled as ticket 01 found
- [x] Quoted values, non-ASCII bytes, blank lines, comments and line endings survive
- [x] Putting one kind back replaces only that kind's lines
- [x] A file with nothing to remove comes out identical

**Spec:** `.scratch/fivem-cleanup/spec.md`

## Comments

- FiveM's source answers checks F and G. `unbindall` only empties the list and is always written
  first. When a server registers a key and no saved bind exists for that command, FiveM binds the
  server's default (`GameInput.cpp`, `RegisterBindingForTag`). So only `bind` and `rbind` lines go,
  and `unbindall` stays. GTA's own controls are not in this file.
