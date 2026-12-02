# M007 — Media change notifications

Status: Pending. Depends on M001.

Follow existing VideoCompositionManager INotificationPublisher pattern in actual MediaServicesManager (use established DI/composition). Add one strongly typed MediaResourceChangedNotification with operation Created, Updated, Renamed, Moved, Deleted, RevisionAdded; library ID, resource ID, parent and previous parent IDs, display name and IsFolder. Include correlation/event identity and actor only if supported by existing envelope; avoid full records or private media bytes. Use existing WebSocket delivery and authorize library audience (organization channel only if all recipients are entitled to the metadata). Publish after successful persistence, not on validation failure or unsaved upload. Audit create/update/delete, generation, import, clone, revisions and direct repo writes from other managers; prevent duplicate events on nested calls and account for previous location on moves. Log publisher failures without misreporting already-persisted mutations.

Register human-facing AppTrex / Media / media.library.changed, Information, WebSocket default, using existing notification registry resources. Desk-check how operational INotificationPublisher messages and registered human notifications connect; do not create a second transport or make state invalidation depend on human notification preferences. Avoid duplicate toast paths.

Acceptance: event payload and timing tests for all mutation paths, no event on failed writes, no duplicates, correct affected folders, authorization isolation and visible publish diagnostics. Document any existing transport limitation and prove actual delivery before completion.
