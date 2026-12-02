# M000 — Media Explorer design system and interaction specification

Status: **In progress — specification established; visual proof pending**

## Design intent

Media Explorer is a desktop-class work surface, not a new application shell. Its interaction model may be specialized, but its visual language remains the existing AppTrex / NuvIoT language: high information density, clear hierarchy, restrained emphasis, fast navigation and an inspector that does not compete with the browser.

The component belongs in `@nuviot/ui-media-controls`. The host supplies library context, child loading and application actions. The reusable component does not own routes, authentication, editor forms, uploads, management operations or WebSocket connections.

## Shared design authority

- Semantic cross-platform values: `@nuviot/ui-tokens`, canonical `tokens/core.tokens.json`.
- Web theme and layout implementation: `@nuviot/ui-styles`.
- Reuse `.nv-workbench`, `.nv-workbench--three-pane` and `.nv-workbench__pane` when the host has sufficient space.
- Use existing semantic theme variables including `--nuv-color-surface-page`, `--nuv-color-surface-panel`, `--nuv-color-text-primary`, `--nuv-color-text-secondary`, `--nuv-color-text-placeholder`, `--nuv-color-border-panel`, `--nuv-color-border-control` and `--nuv-color-brand-identity`. Component styles may define layout and state composition, but must not hard-code theme colors.
- No component-local palette, theme selector, parallel token file or unrelated application restyling.

## Workspace composition

1. **Navigation pane** — libraries at the root, recursive folder hierarchy below each library. Expand/collapse is independent from current-folder navigation. Fetch only immediate children when a folder is first expanded. Selected, expanded, hovered, focused, loading and failed states must be distinguishable without relying on color alone.
2. **Browser pane** — compact back/forward/up/refresh toolbar, interactive breadcrumbs, view mode, thumbnail density, sort controls and content. Folders precede resources. Grid cards are compact; details view is dense and sortable. Single click selects; double click / Enter opens a folder or invokes the host resource-open action.
3. **Inspector pane** — selected-resource preview and properties. Collapsible and resizable independently. Image, video and audio use native browser preview elements; supported documents use an embedded viewer when safe/available, otherwise a clear download affordance. Include metadata, revision information and semantic description where present. Edit and download are host callbacks.
4. **Status bar** — current folder, folder/resource counts, selection information and loading/refresh state.

## Interaction contract

- Navigation is lazy and immediate-child only. Root is `parentFolderId = null`.
- Fetch every page using the generated `ListResponse` operation; honor server paging through all pages (server maximum page size 200). Never infer completeness from the first page.
- Cache successful branch pages for the component lifetime. Deduplicate concurrent requests by library/folder/page. Refresh revalidates the active folder without clearing displayed contents first.
- Increment a navigation generation for each location change. An older response may populate its cache, but must not replace the active view.
- Back/forward history stores library and folder identity. Breadcrumb navigation truncates forward history.
- `CanExpand` is a navigation hint, not a child count. It is true for every folder, including empty folders; empty folders display an intentional empty state.
- Keyboard: tree arrows expand/collapse and move among visible nodes; Enter opens; Space selects; browser arrows navigate history; Tab reaches toolbar, tree, content and inspector; focus indicators remain visible.
- Pane resizing is keyboard-accessible as well as pointer-accessible. Collapsed panes remain reachable through toolbar toggles.
- Selection is independent from navigation. Clearing selection restores the inspector empty state.
- Exclude rename, drag/drop, upload/generation, WebSocket synchronization and persistent preferences from this session.

## Responsive behavior

- Desktop: three panes with draggable separators and sensible minimum widths.
- Tablet/narrow: panes become individually collapsible; navigation and inspector may become drawers while the browser remains primary.
- Small screens: preserve navigation and preview access without forcing three columns or horizontal page scrolling.

## Visual state requirements

Every pane needs intentional loading, empty, error and retry states. Hover, selected, expanded and keyboard focus states must work in default, light, dark and custom themes. Use semantic status roles and accessible labels. Avoid large empty cards and decorative whitespace.

## Evidence plan

Exercise the component in the Design System workbench with representative libraries, nested/empty folders, mixed media, missing thumbnails, long names, large result sets and pagination. Capture the same fixture in default, light, dark and custom themes. Record viewport, theme, source commit and screenshot evidence here. Visual proof is pending.

## Deferred decisions

- M005 management operations; M006 contextual upload/generation; M008 WebSocket invalidation/toasts; M009 persistent preferences.
- Session 1 authenticated runtime acceptance. Session 2 consumes the released contract and shared service but does not claim Session 1 integration acceptance.
