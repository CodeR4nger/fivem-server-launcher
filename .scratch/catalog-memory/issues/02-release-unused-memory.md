# release-unused-memory

Status: done

Follow-up of 01: the live heap was only ~26 MB, but the process kept more.

- `MemoryTrimmer` returns freed heap to Windows after a catalog download and when the window is
  left (minimized, inactive, tray).
- The Browse page releases its rows after 5 minutes off screen; filters, search and sort stay,
  the scroll position does not.
- Browser rows hold their icon weakly; before, every icon scrolled past stayed for as long as
  the list did (~16 KB each).
- The per-minute refresh maps only the saved servers.

## Measurement (2026-12-24, compressed exe, private working set)

| | before | after |
| --- | --- | --- |
| idle | 157 MB | 135 / 143 MB |
| minimized | 161 MB | 127 / 131 MB |
| per-minute refresh | 7.0 MB, 29 ms on the UI thread | ~0 MB, 1.5 ms |

A trim pauses the app for 24–31 ms.
