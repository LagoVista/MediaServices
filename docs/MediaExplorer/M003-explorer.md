# M003 — Reusable explorer shell

Status: **Implementation in progress**. Depends on M000 and released M002 contract/service.

## Ownership and integration

- Reusable standalone Angular component: `@nuviot/ui-media-controls`, exported as `MediaExplorerComponent` / `nuviot-media-explorer`.
- Host: `softwarelogistics/ui-media-tools`; host supplies libraries, `MediaService.loadMediaChildren`, editor navigation and download callbacks.
- No application-specific route or editor implementation is moved into the reusable library. Existing media editor remains the host's responsibility.

## Implemented on `feature/media-explorer-foundation`

- Three-pane layout: recursive library/folder navigation, resource browser, preview/properties inspector.
- Lazy immediate-child retrieval through the supplied generated-contract-backed loader; page size 200 and subsequent pages fetched until a short page.
- Component-lifetime branch cache, in-flight request deduplication, active-navigation generation guard, cached history and breadcrumbs.
- Expand/collapse tree, library root, folder-first contents, back/forward/up/refresh, grid/details mode, sort by name/type, thumbnail density and resource selection.
- Navigation and inspector collapse controls; accessible range controls for pane widths; keyboard activation for folder/resource open.
- Host integration switches the media-library resource browsing route to the reusable explorer. Existing editor and upload/revision form are retained and reached through host callbacks.

## Source evidence

- Repository: [ui-media-controls](https://github.com/softwarelogistics/ui-media-controls/tree/feature/media-explorer-foundation)
- Component implementation commits: `356e65618954ca08f340b81c3a549de7829d66c9`, `f1b492648010adb8822859fbf80fe7d3d53129c0`, `64a881d277f54e15449b4217ac567002e48cc8e7`, `c70dfa635ebdca4a194bb1bb0bc3d84b44a2cc09`, `55909c11f87d66b148d85017f8769354b78f675b`, `9ce81533a6e0ee07c847712c67a6071c51c5b270`, `d400019ac879650e7b02400f0368435087055ef2`.
- Host commits: `e728d5d58dc742909a100fdd8fd3b228c7ece65d`, `ba67977e890170b25e031c166a605f1d8d6de3e2`.
- Lockfile updated to contracts 5.0.155 and services 22.0.53 (no fabricated integrity values): controls commit `6a4981b536a14e01766c41d98f900cadda528e91`.

## Build evidence

- Baseline main builds passed before implementation (no npm test script configured).
- First implementation build `793a8ce0ca28453aa9cc1a95cd1ad422` failed with TS2341: template accessed private `history`. Fixed in `d400019ac879650e7b02400f0368435087055ef2`.
- Follow-up build `488c4d29128d4fd5a3ad0d1d4a2b73e2` succeeded, including restore and Angular partial compilation. Forge reports `npm_tests_not_available`; no npm test script exists.
- Lockfile-aligned build `f8d9c255e3f94ff79a390c70d8cd5224` is running; record final outcome before closing.
 
## Remaining acceptance

- Verify installed dependency resolutions from the post-restore build; test lockfile reproducibility.
- Improve pane resizing to full pointer splitter behavior if review expects drag handles (current accessible range controls resize panes).
- Add focused component tests / Playwright proof for lazy fetch, paging >200, deduplication, stale navigation, branch cache, refresh preservation, keyboard and editor callbacks.
- Verify PDF/document preview behavior and use a safe document preview implementation.
- Add Design System workbench fixture and capture default/light/dark/custom theme evidence.
- Finish visual review and fix accessibility/responsive issues.
- Publish component package and integrate the published version in ui-media-tools. Deploy host to DEV only after the integration build passes.
- Session 1 runtime acceptance remains separately outstanding.
