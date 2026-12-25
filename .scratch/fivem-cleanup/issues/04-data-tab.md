# 04: The FiveM data tab

**What to build:** A third Settings tab where the user sees sizes, ticks options and clears them.
First usable version, with the "Free up space" group only.

**Blocked by:** 03.

**Status:** resolved for the three confirmed options

- [x] `SettingsTab.FiveMData` with a `FiveMDataViewModel` child of `MainViewModel`
- [x] One row per option: checkbox, name, what is lost, size; "Calculating..." while measuring
- [x] "Nothing to clear" rows cannot be selected; not installed shows one explanatory line
- [x] Nothing is preselected; Select all selects every available row, pressed again clears it
- [x] The button shows the selected total and is disabled with nothing selected
- [x] The confirmation lists the selected options and says the files are deleted for good
- [x] A clean uses the shared busy state: connect, open client and Dev mode launch wait
- [x] FiveM running, success and partial failure each end in their own status line
- [x] Sizes are measured again after a clean
- [x] Strings in all 11 languages; layout test at the minimum size in every language
- [x] Usable by keyboard, and every row is named for screen readers

**Spec:** `.scratch/fivem-cleanup/spec.md`

## Answer

Built with the three options. Seen in English and Spanish as rendered images. Clearing was not run
on the real install; ticket 09 covers that.
