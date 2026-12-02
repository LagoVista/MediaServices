# M003 — Reusable explorer shell

Status: Pending. Depends on M000, M002.

Build reusable explorer in @nuviot/ui-media-controls; host in softwarelogistics/ui-media-tools, replacing resource table only. Library and recursive folder tree, breadcrumbs, back/forward/up, contents and collapsible/resizable preview. Load immediate children only when opening/expanding; cache branches, deduplicate in-flight queries and ignore stale responses after navigation. Preserve existing individual editor routes and return to originating folder. Handle narrow layouts with accessible pane toggles.

Acceptance: deep navigation, empty roots, collapsed tree branches do not fetch, direct route/back navigation, editor return and layout behavior; design system example.
