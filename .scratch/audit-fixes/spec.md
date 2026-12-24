# Audit fixes

A code and memory audit (2026-12-24) found six defects. Each has a regression test that failed
before its fix.

1. **Catalog download.** ~20 MB uncompressed had to arrive within 15 s (~11 Mbps), and a live
   request occasionally stalled (one took 162 s where the others took ~1 s). CFX serves the same
   body gzipped at ~6 MB. The catalog now has its own client with automatic decompression and
   tries once more after a transport failure, stall or damaged body. Worst case for a connect by
   IP on a dead connection: 30 s instead of 15 s. Only the catalog client decompresses: the
   other services do not all treat a damaged compressed body as an outage.
2. **Update download.** `HttpClient.Timeout` ends at the headers, so a stalled body never ended.
   The limit is on silence between reads (1 min), not on the total time.
3. **Browse connect while busy** started a second launch. The busy guard moved into the shared
   connect path and the button is disabled.
4. **A slow save closed a later dialog**, and 5. **a second Save press reported a duplicate**:
   the dialog stayed open during the post-save refresh. It now closes once the save is persisted.
6. **Editing the list during a refresh** threw "collection was modified" and skipped the
   remaining rows. The refresh walks a copy.
