# M009 — Persistent explorer preferences

Status: Pending. Depends on M003.

Use existing user preference facilities where suitable, otherwise scoped local persistence (user/org). Remember last library/folder, expanded tree nodes, pane widths/visibility, grid/details mode, thumbnail size, sort order, toast enabled and grouping. Restore lazily and validate access; missing/deleted/inaccessible folder falls back to library root or list. Never persist authorization material or private content. Provide reset to defaults. Respect available viewport and restore sensible defaults if saved preferences are invalid.

Acceptance: reload/navigation restore, user and organization isolation, invalid folder fallback, toggling toasts does not disable live refresh, reset behavior.
