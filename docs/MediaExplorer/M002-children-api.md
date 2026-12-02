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

## Closeout execution — 2026-12-02
- Legacy org, library and media-type flat queries now filter out folders in storage; nested media remains visible. Audited shared service, ui-media-tools composition/production workbenches, ui-media-controls picker, ui-modals image library, and server gallery (uses flat library query). Regression 125/125 at 5127e16cf209f199326a8e72ffded13ec1d6a7f8, 31.80s, execution 4c03672c26b547d79ae8c9ac377bef07. No UI changes.
- DEV scenarios added at 2aa10363e66b8172056b5999ed502002edcd27c6; catalog validates, but authenticated runner fails before first request with AUTH001 Invalid Credentials at jwt-acquisition. No new contracts or shared package published; runtime query/paging proof remains open. Header names are x-pageindex/x-pagesize (standard ListRequest).

## Release proof — 2026-12-02
- Standard contract generation and publication succeeded: `@nuviot/contracts` 5.0.155, generated commit `e54e0c916d742e81c9324e9131d9dfb7542bc624`, execution `00517d6dfa554bce885f1cc401bce2c1`. Generated MediaClient exposes listLibraryByLibraryidChildren and resource/folder/summary types; no handwritten replacement contracts.
- Shared Angular service uses generated MediaClient directly with compile-time type proof in `types/media-explorer-contract-proof.ts`. First publication `639f9a6ba4c7456ab96ba9fcb4018eed` failed TS2339 against stale 5.0.137 lock entry. Targeted lock repair `da2952bfdd02291c93679e9ca75bb4e844703d8d` pins 5.0.155 and removes stale resolved/integrity metadata (npm resolves exact immutable version; no fabricated hash). Rebuild and publication succeeded: `@nuviot/services` 22.0.53, execution `09957d911b3844fba333c982a60b7804`, 41.77s, platform `5751515c42e1db88b3d944cfb8fc53fc8b5e1e39`. Both versions verified in stable catalog. Consumers must resolve contracts >= 5.0.155 on the 5.0 line. Actual authenticated DEV paging/query/authorization integration deferred by owner; no UI implementation.
