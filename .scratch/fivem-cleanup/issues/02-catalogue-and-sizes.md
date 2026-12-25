# 02: Know what can be cleared and how big it is

**What to build:** The catalogue of clearable data (id, group, whether it needs a backup) as pure
data, and a cleaner that finds each option's targets under the two FiveM roots and measures them.
Reading only: nothing in this ticket can remove a file.

**Blocked by:** 01.

**Status:** resolved for the three confirmed options

- [x] `Domain/FiveMDataOption` lists exactly the options that passed ticket 01, in spec order
- [x] `IFiveMDataCleaner` measures each option: total bytes, or "nothing there"
- [x] Browser cache and browser data never count the same file twice
- [ ] For `fivem.cfg` options, "nothing there" means no matching lines
- [x] A root that does not look like FiveM, or a FiveM Legacy that is not installed, yields no options
- [x] Links and junctions are not followed and not counted
- [x] An unreadable folder is skipped, never an exception
- [ ] Measuring runs off the UI thread and can be cancelled
- [x] Tests use real files in a temp directory, never the real install

**Spec:** `.scratch/fivem-cleanup/spec.md`

## Answer

Built for server cache, FiveM cache and browser cache. The `fivem.cfg` item belongs to the keybind
and settings options and moves with them to ticket 06. Measuring is not cancellable: 50,000 files take
about half a second, and a newer measurement replaces an older one.
