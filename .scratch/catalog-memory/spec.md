# Catalog memory

The launcher idled at ~263 MB of private memory. Two causes, measured 2026-12-24 by running
isolated copies of the published exe:

| run | private working set |
| --- | --- |
| published exe | 263 MB |
| uncompressed single file | 195 MB |
| published exe, catalog never downloaded | 130 MB |
| uncompressed, catalog never downloaded | 50 MB |

1. `ServerCatalog` kept every decoded `Master.Server` (~32k objects, each with a dictionary of
   every published var): ~111 MB live from a 19 MB payload.
2. `EnableCompressionInSingleFile` unpacks the assemblies into private memory: ~70–80 MB.

GC settings (`GCConserveMemory`, non-concurrent) changed nothing: the memory was in use.

## Decision

- Slim the catalog: decode each frame to an immutable `Service/CatalogServer` holding only the
  fields the launcher reads; unknown protobuf fields are discarded while parsing.
- Compression stays: without it the exe, and every auto-update download, grows from ~64 to
  ~137 MB (user decision).

## Contract

- Behaviour is unchanged for every consumer (resolver, enrichment, browser).
- `Info.ProjectName` is the published `sv_projectName` even when blank, else the hostname (the
  connect route's rule); `DisplayName` also falls back to the hostname when it is blank (the
  browser's rule).
- A server published without data stays in the snapshot with `HasData = false`.
