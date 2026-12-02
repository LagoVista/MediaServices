# M002 — Immediate children query and contracts

Status: Pending. Depends on M001.

Add repository/manager/REST query by authorized library ID and optional parent folder ID (null = root), using ListRequest/ListResponse<MediaResourceSummary> and generated contracts. Filter in storage/server, not by downloading all descendants. Return immediate folders and resources, including folder child/expandability hint and existing lightweight preview metadata as available; avoid N+1 reads and unbounded results. Define deterministic ordering and paging; keep existing flat library queries compatible. Regenerate contracts and extend shared Angular MediaService; do not hand-maintain parallel interfaces. Reuse existing CRUD for rename/move.

Acceptance: root/nested/empty queries, paging and cross-org authorization tests; prove a folder request never returns descendants; generated Angular consumer compiles.
