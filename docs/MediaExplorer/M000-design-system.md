# M000 — Design system and interaction specification

Status: **Specification established; visual acceptance pending**

## Design intent

Media Explorer is a desktop-class work surface, not a new application shell. Its interaction model is specialized, but its visual language remains the existing AppTrex / NuvIoT language: high information density, clear hierarchy, restrained emphasis, fast navigation and an inspector that does not compete with the browser.

The component belongs in `@nuviot/ui-media-controls`. The host supplies library context, child loading and application actions. The reusable component does not own routes, authentication, editor forms, uploads, management operations or WebSocket connections.

## Shared design authority

- Semantic cross-platform values: `@nuviot/ui-tokens`, canonical `tokens/core.tokens.json`.
- Web theme and layout implementation: `@nuviot/ui-styles`.
- Reuse `.nv-workbench`, `.nv-workbench--three-pane` and `.nv-workbench__pane` when the host has sufficient space.
- Use semantic theme variables including `--nuv-color-surface-page`, `--nuv-color-surface-panel`, `--nuv-color-text-primary`, `--nuv-color-text-secondary`, `--nuv-color-text-placeholder`, `--nuv-color-border-panel`, `--nuv-color-border-control` and `--nuv-color-brand-identity`. Component styles define layout and state composition only; no hard-coded theme colors.
- No component-local palette, theme selector, parallel token file or unrelated application restyling.

## Workspace composition

1. **Navigation pane** — libraries at the root, recursive folder hierarchy below each library. Expand/collapse is independent from current-folder navigation. Fetch only immediate children when a folder is first expanded. Selected, expanded, hovered, focused, loading and failed states are distinguishable without relying on color alone.
2. **Browser pane** — compact back/forward/up/refresh toolbar, interactive breadcrumbs, view mode, thumbnail density, sort controls and content. Folders precede resources. Grid cards are compact; details view is dense and sortable. Single click selects; double click / Enter opens a folder or invokes the host resource-open action.
3. **Inspector pane** — selected-resource preview and properties. Collapsible and resizable independently. Image, video and audio use native browser preview elements; supported PDFs use an embedded viewer only after protocol validation and Angular resource-URL sanitization. Edit and download are host callbacks.
4. **Status bar** — current folder, folder/resource counts, selection information and loading/refresh state.

## Interaction contract

- Navigation is lazy and immediate-child only. Root is `parentFolderId = null`.
- Fetch every page using the generated `ListResponse` operation; honor server paging through all pages (server maximum page size 200). Never infer completeness from the first page.
- Cache successful branch pages for the component lifetime. Deduplicate concurrent requests by library/folder/page. Refresh revalidates the active folder without clearing displayed contents first.
- Increment a navigation generation for each location change. An older response may populate its cache, but must not replace the active view.
- Back/forward history stores library and folder identity. Breadcrumb navigation truncates forward history.
- `CanExpand` is a navigation hint, not a child count. It is true for every folder, including empty folders; empty folders display an intentional empty state.
- Keyboard: Tab reaches toolbar, tree, content and inspector; Enter opens; tree arrow keys move focus and expand/collapse. Pane width controls are keyboard-operable.
- Selection is independent from navigation. Clearing selection restores the inspector empty state.
- Exclude rename, drag/drop, upload/generation, WebSocket synchronization and persistent preferences from this session.

## Responsive behavior

- Desktop: three panes with adjustable widths.
- Tablet/narrow: panes can be individually collapsed; navigation and inspector may become drawers while the browser remains primary.
- Small screens: preserve navigation and preview access without forcing three columns or horizontal page scrolling.

## Visual state requirements

Every pane needs intentional loading, empty, error and retry states. Hover, selected, expanded and keyboard focus states must work in default, light, dark and custom themes. Use semantic status roles and accessible labels. Avoid large empty cards and decorative whitespace.

## Evidence plan and current status

- The design specification is implemented in the reusable component library and uses semantic `@nuviot/ui-styles` variables.
- Visual evidence across default, light, dark and custom themes is **not yet captured**. The Design System workbench fixture and owner visual review remain pending because the reusable NPM package cannot yet be consumed by the host application (see M003 package blocker).
- Once package publication is repaired, exercise representative libraries, nested/empty folders, mixed media, missing thumbnails, long names and pagination in the Design System workbench. Record viewport, theme, source commit and screenshots here.

## Deferred decisions

- M005 management operations; M006 contextual upload/generation; M008 WebSocket invalidation/toasts; M009 persistent preferences.
- Session 1 authenticated runtime acceptance. Session 2 consumes the released contract and shared service but does not claim Session 1 integration acceptance.

## Session 2 source checkpoint — 2026-12-02

- Documentation branch: `feature/media-explorer-session-2`, current commit `0f9ce6a286753b5b1f7568cbceb8af0813d45476`.
- Reusable component source: `softwarelogistics/ui-media-controls`, main commit `c2f69d4d26cef73e9d63d1e736a90be60cec5a87`.
- Host integration: `softwarelogistics/ui-media-tools`, feature branch `feature/media-explorer-foundation`, commit `77ad706f562fd75bd82b5e3cae3973d79af5929f`.
- Theme screenshots and design-system workbench verification remain outstanding.
