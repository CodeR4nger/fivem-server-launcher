# slim-catalog-server

Status: done

See ../spec.md.

## Measurement (2026-12-24)

| | before | after |
| --- | --- | --- |
| live catalog objects | 111 MB | 15.4 MB |
| private working set, compressed exe | 263 MB | 161–165 MB |

The live payload decoded both ways (31,941 servers): 0 mismatches over id, data presence,
players, endpoints, display name, game build and pool sizes (throwaway probe, not committed).
