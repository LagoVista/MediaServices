# M001 — MediaResource hierarchy

Status: Pending. Dependencies: none.

Add nullable EntityHeader ParentFolder to MediaResource and MediaResourceSummary, and Folder to MediaResourceTypes with standard resource metadata. Folder records use existing CRUD and persistence, have no media bytes or revision history. Preserve null/missing ParentFolder as library root, with no migration. Ensure summary factory and persisted projection carry folder type and parent identity. Validate parent exists, is a folder in same authorized organization/library, and is not self or a descendant. Reject deleting nonempty folders; reject upload/download/revision operations on folders. Protect hierarchy invariants against concurrent conflicting edits using existing persistence concurrency facilities; keep implementation proportionate. Preserve resource identity, key, links, storage references and history on rename/move. Initial moves within same library only.

Acceptance: tests for root/empty/deep hierarchy, invalid parents, cross-org/library, cycles, nonempty deletion, folder media guards and unchanged existing resource behavior.
