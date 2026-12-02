# Media Explorer — engineering plan

Status: Session 1 backend source implemented; unit/build proof recorded in M001, M002 and M007. Coordinated release, regenerated contracts and live authorization/delivery proof pending. This is the coordination point for the Media Explorer across MediaServices, Notifications, generated contracts/services, shared UI and ui-media-tools.

## Outcome
A polished, theme-native, desktop-style shared media workspace for people and Trexels: navigate a multi-level tree, browse media, preview, rename, move, create folders and receive live changes.

## Decisions
- A folder is a MediaResource of type Folder, with nullable EntityHeader ParentFolder; no separate folder entity, collection or migration. Existing resources remain at library root. Physical storage, keys, IDs, public URLs and revision history remain unchanged by organizational operations.
- Load only immediate children from the server when opening a folder/expanding a node; preserve existing flat-list APIs for other consumers. Cache loaded branches, invalidate on changes; explicit refresh and reconnect reconciliation.
- Use the existing INotificationPublisher and WebSocket transport, not a new socket stack. Backend publishes after persistence; client treats events as invalidation hints, not authoritative entities. Toast preferences do not disable synchronization.
- Reusable explorer belongs in @nuviot/ui-media-controls; ui-media-tools hosts management and preserves existing resource editor. Consume generated contracts, shared services, existing themes and tokens. No local color palette or duplicate design system.
- Keep server implementation small, use existing CRUD and standard authorization/envelopes. Scope is explorer, not broad restyling of primary forms-over-data screens.
- Default to nonempty-folder deletion rejection. No cross-library moves in initial scope unless explicitly agreed; a null destination means current library root.
- Persist explorer preferences scoped to user and organization; do not store private resource payloads in preference storage.

## Tasks (execute in order; UI design prototype can proceed in parallel)
| Task | Outcome | Depends on |
|---|---|---|
| [M000](M000-design-system.md) | Design/interaction specification | — |
| [M001](M001-hierarchy.md) | Model, validation and persistence | — |
| [M002](M002-children-api.md) | Immediate children endpoint and generated contracts | M001 |
| [M003](M003-explorer.md) | Reusable three-pane explorer | M000, M002 |
| [M004](M004-views-preview.md) | Grid, details, preview | M003 |
| [M005](M005-management.md) | Inline rename, refresh, selection and move | M003 |
| [M006](M006-contextual-media.md) | Upload and generation in current folder | M002, M003 |
| [M007](M007-notifications.md) | Backend change events and notification registration | M001 |
| [M008](M008-live-sync.md) | WebSocket synchronization and toasts | M003, M007 |
| [M009](M009-preferences.md) | Persistent explorer preferences | M003 |
| [M010](M010-polish.md) | Theme and accessibility verification | M004–M009 |
| [M011](M011-integration.md) | End-to-end proof and DEV rollout | M010 |

## Repository references
- [MediaServices](https://github.com/LagoVista/MediaServices) — model, cloud repo, manager and REST.
- [Notifications](https://github.com/nuviot/notifications) — human notification registry; confirm integration with existing operational publisher.
- [Angular platform](https://github.com/nuviot/nuvos-platform-angular) — existing WebSocket service.
- [ui-media-tools](https://github.com/softwarelogistics/ui-media-tools/tree/main/src/app/media-libraries) — existing list and resource editor.
- [ui-styles](https://github.com/softwarelogistics/ui-styles) and [ui-tokens](https://github.com/softwarelogistics/ui-tokens) — design authority.

Every task is pending until evidence is recorded. Capture source commit, build/test outcome, duration, failures and actionable diagnostics; no automatic publication or deployment assumed by this plan. Preserve existing functionality and use the standard package/build workflow.

## Session 1 closeout
See [SESSION-001-CLOSEOUT.md](SESSION-001-CLOSEOUT.md) for the post-implementation review findings and required closeout gates. Session 1 remains open until the corrections and release/runtime evidence are recorded. M000 can proceed independently.
