# M003 — Reusable explorer shell

Status: **Core source implemented; host/package integration blocked at NPM packaging**. Depends on M000 and released M002 contract/service.

## Ownership and integration

- Reusable standalone Angular component: `@nuviot/ui-media-controls`, exported as `MediaExplorerComponent` / `nuviot-media-explorer`.
- Host: `softwarelogistics/ui-media-tools`; host supplies libraries, `MediaService.loadMediaChildren`, editor navigation and download callbacks.
- No application-specific route or editor implementation is moved into the reusable library. Existing media editor and generated-audio action remain host-owned.

## Implemented

- Three-pane layout: recursive library/folder navigation, resource browser and preview/properties inspector.
- Lazy immediate-child retrieval through the generated-contract-backed host loader; page size 200 and subsequent pages fetched until a short page.
- Component-lifetime branch cache, in-flight request deduplication, active-navigation generation guard, cached history and breadcrumbs.
- Expand/collapse tree, library root, folder-first contents, back/forward/up/refresh, grid/details mode, sort by name/type, thumbnail density and resource selection.
- Navigation and inspector collapse controls; accessible range controls for pane widths; tree arrow-key focus and expand/collapse; keyboard activation for folder/resource open.
- Host callbacks preserve resource creation, generated-audio, editor and download flows.
- Folder inspector displays an Open Folder action rather than resource edit/download actions.
- PDF preview URL is restricted to HTTP(S) and passed through Angular `DomSanitizer` as a resource URL.
- Shared styles use semantic theme variables; no local color palette.

## Source evidence

- Reusable component repository: [softwarelogistics/ui-media-controls](https://github.com/softwarelogistics/ui-media-controls), main commit `c2f69d4d26cef73e9d63d1e736a90be60cec5a87`.
- The reusable explorer was merged from PR #1, then refined with PDF URL validation, keyboard focus and folder inspector handling.
- Host integration repository: [softwarelogistics/ui-media-tools](https://github.com/softwarelogistics/ui-media-tools/tree/feature/media-explorer-foundation), branch commit `77ad706f562fd75bd82b5e3cae3973d79af5929f`.
- Session 1 generated dependencies: `@nuviot/contracts` 5.0.155 and `@nuviot/services` 22.0.53. Both are pinned in the host lockfile; controls lockfile resolves the same versions.

## Build evidence

- Baseline existing-code builds passed: `ui-media-tools` execution `c6455541d3734b67ad8e6d2d45ed54bb`; controls execution `ccbee32dea184e8d81f6775660d20265`.
- Controls source compile passed after the initial implementation: `00d65f0c85e5450d8fda8a742b4d4e97` (restore/build passed; test step reported `npm_tests_not_available`).
- Latest controls source compile including sanitizer and keyboard fixes: `26553118353045079f07d9cdbff720e4` (restore/build passed; 7.0s build; test step reported `npm_tests_not_available`).
- A focused template build exposed TS2345 because Angular typed key modifiers as `Event`; corrected by explicitly narrowing the event at the template boundary. Latest compile passed.
- The package repository has no configured npm test script. No automated component test suite has run.

## Package and host integration blocker

- Forge `component-build` compile-only succeeds, but `shouldPackage=true` repeatedly fails at the package step with `npm_pack_failed`: `NPM package preparation failed: InvalidDataException`. Representative executions: `12c67aa1b61d475c9b349dff78fe4704`, `60ae88c21f4e4d6f895ae807882c55ce`, `95f694c45e774777a6d8bd8ad0b4dc4e`, `7c88b57a7814441982dfc5e1483cd392`, `db9b17f585684c498af42cd5393f4a2e`. Build and test-preparation stages succeeded; failure is isolated to NPM package preparation.
- Canonical `npm_publish` produced package versions 22.0.17 and 22.0.18, but they are not acceptable substitutes for the Angular package build: host consumption still fails with `TS2305: Module '@nuviot/ui-media-controls' has no exported member 'MediaExplorerComponent'`.
- Host component build `671ad296166b4075963b94c4e5ea0061` failed at Angular build with TS2305 and consequent NG1010. The host has not passed integration compilation.
- The DEV SoftwareComponent catalog still reports current version 22.0.13; failed package attempts reserved subsequent 22.1.x versions. Do not reuse reserved versions. Latest observed vNext was 22.1.5.
- Do not claim a usable package publication, host integration acceptance or DEV deployment.

## Remaining acceptance / next action

1. Diagnose and repair Forge NPM package preparation (`npm_pack_failed / InvalidDataException`) or provide a supported Angular-package publication path that emits the ng-packagr `dist` package with its generated declarations and exports.
2. Publish a valid reusable package, verify the published package exports `MediaExplorerComponent`, then pin the exact immutable version in ui-media-tools manifest and lockfile.
3. Rebuild the host; resolve any additional compiler/template errors. Preserve editor and generated-audio actions.
4. Add focused component/Playwright tests for lazy fetch, >200 paging, deduplication, stale navigation, cache, refresh, tree keyboard navigation and editor callbacks.
5. Capture theme screenshots in default/light/dark/custom and complete Design System workbench proof.
6. Deploy ui-media-tools to DEV only after package and host builds pass; owner visual review remains pending.
7. Session 1 authenticated runtime acceptance remains separately outstanding and is not waived by Session 2.

## Layout limitations still requiring review

- Pane widths currently use accessible range controls; pointer drag splitters are not implemented.
- Revision metadata and semantic descriptions are not yet surfaced in the inspector.
