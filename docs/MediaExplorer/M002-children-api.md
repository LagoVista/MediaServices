# M002 — Immediate children query and contracts

Status: REST/repository and shared Angular service implemented; generated contract and live acceptance pending release gate. Depends on M001.

Add repository/manager/REST query by authorized library ID and optional parent folder ID (null = root), using ListRequest/ListResponse<MediaResourceSummary> and generated contracts. Filter in storage/server, not by downloading all descendants. Return immediate folders and resources, including folder child/expandability hint and existing lightweight preview metadata as available; avoid N+1 reads and unbounded results. Define deterministic ordering and paging; keep existing flat library queries compatible. Regenerate contracts and extend shared Angular MediaService; do not hand-maintain parallel interfaces. Reuse existing CRUD for rename/move.

Acceptance: root/nested/empty queries, paging and cross-org authorization tests; prove a folder request never returns descendants; generated Angular consumer compiles.

## Session 1 evidence — 2026-12-02

- [Server endpoint and query](https://github.com/LagoVista/MediaServices/commit/5e3d9320f0a5cc72af423bd76589bef48181eadd), [shared MediaService](https://github.com/softwarelogistics/nuviot-services-shared/commit/6d9bc302267d4aebbba4db2d6cbc8e66966064c4).
- GET /api/media/library/{libraryid}/children?parentFolderId={id}; omit parentFolderId (or empty) for root. Standard ListRequest headers (pageIndex, pageSize); defaults 1/100, max page size 200, deterministic ascending unique ID, no custom sort. Returns ListResponse<MediaResourceSummary>. Summary adds parentFolder, isFolder, canExpand (true for folders, including empty folders; no count or child prefetch), retains preview metadata. MCP endpoint media-resources-list-children (family media).
- Server scopes storage query to active org, selected library and exact parent; requires owned library and valid folder, excludes deleted; preserves flat APIs. Root/nested/empty, paging, descendants excluded and org/library filter tested via mocked storage query expressions. Actual Mongo missing-field behavior and cross-org manager/API refusal require live/integration tests.
- Angular MediaService.loadMediaChildren(libraryId, parentFolderId = null, pageIndex = 1, pageSize = 100) returns Promise<Core.ListResponse<Media.MediaResourceSummary>> using the existing generated model namespace, not handwritten replacement interfaces. Shared NPM library exact-commit build succeeded 12.93s (execution 86b5d968fd2c47c3b1207def65137618) against current stable contracts; this does not prove the new fields are present in generated contracts.
- Final MediaTests 119/119, 26.71s (a270377684e240ecae92007c6298756c).
- Not published or deployed. Regeneration via standard API contract generator must follow coordinated release of subscription authorization (M007) and MediaServices. Do not hand-edit generated TypeScript. Generated consumer compile against the new contract remains open; existing ui-media-tools unchanged.

## Post-implementation review
See [Session 1 closeout](SESSION-001-CLOSEOUT.md) for required corrections and remaining release/runtime acceptance gates. Original evidence above is retained.
