# M008 — WebSocket synchronization and toasts

Status: Pending. Depends on M003, M007.

Reuse existing Angular notification service and lifecycle. Treat events as invalidation hints; REST is authoritative. Refresh current affected folder, invalidate cached affected branches, do not fetch unopened folders. Refresh source and destination on move; reconcile tree/breadcrumbs after folder rename/delete and selected resource details after revision. Coalesce bursts and deduplicate self-originated/duplicate events; preserve active editing and valid selection. On reconnect re-query current folder and relevant expanded branches; clean up subscriptions on destroy and org change. Display small themed toasts for relevant changes, grouping bursts, with independent user preference; disabling toasts never disables synchronization.

Acceptance: two sessions and MCP/automated mutations, create/rename/move/delete/revision, reconnect/missed event, event bursts, no duplicate toasts, org switching and cleanup.
