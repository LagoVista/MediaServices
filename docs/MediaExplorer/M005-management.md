# M005 — Explorer management interactions

Status: Pending. Depends on M003.

Implement create folder, explicit Refresh, inline rename for folders and resources (F2, selected text, Enter save, Escape cancel), multi-select Ctrl/Cmd and Shift, drag/drop move, cut/paste, context menu and delete confirmation. Use existing CRUD and generated contracts; name changes never change stable key/URL. Refresh immediate children without losing current location, expansion or valid selection; F5 while explorer focused. Scope keyboard shortcuts to explorer, not text inputs. Show clear target feedback; failed operations retain state and report actionable errors. For multi-item operations report partial failures accurately. No recursive destructive deletion or cross-library moves initially.

Acceptance: keyboard and pointer operations, cancellation, server rejection, duplicate names per existing key policy, invalid move targets, mixed selection, refresh and partial failure.
