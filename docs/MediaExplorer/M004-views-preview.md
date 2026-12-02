# M004 — Grid, details and preview

Status: **Initial implementation in progress**. Depends on M003.

## Implemented

- Grid and details modes.
- Folder-first ordering in both modes; sortable name/type columns.
- Thumbnail-size control; image thumbnails load lazily.
- Media-type fallbacks for folders, images, video, audio, documents and generic resources.
- Selection independent of navigation; inspector shows image/video/audio preview where a usable link is available, resource name/type/description/ID and edit/download actions.
- Host callbacks preserve the existing media resource editor and existing download path behavior.

## Source evidence

- Reusable UI lives in [softwarelogistics/ui-media-controls](https://github.com/softwarelogistics/ui-media-controls/tree/feature/media-explorer-foundation).
- Component commits: `356e65618954ca08f340b81c3a549de7829d66c9`, `f1b492648010adb8822859fbf80fe7d3d53129c0`, `64a881d277f54e15449b4217ac567002e48cc8e7`, `55909c11f87d66b148d85017f8769354b78f675b`, `9ce81533a6e0ee07c847712c67a6071c51c5b270`.
- Host integration commits: `e728d5d58dc742909a100fdd8fd3b228c7ece65d`, `ba67977e890170b25e031c166a605f1d8d6de3e2`.
- First component build failure (private history template access) corrected; subsequent build `488c4d29128d4fd5a3ad0d1d4a2b73e2` succeeded. Lockfile-updated validation `f8d9c255e3f94ff79a390c70d8cd5224` pending final receipt. No automated npm test script is configured.

## Remaining acceptance

- Add safe PDF/document preview (current PDF iframe path needs sanitizer/URL validation or a safer viewer strategy before acceptance).
- Add revision metadata/details when present in the generated summary, including created/updated time and revision indicators.
- Add preview tests for image/video/audio/PDF, missing links, fallback icons, semantic description and long metadata.
- Verify double-click and Enter semantics, sortable details view, folder-first ordering and selection across mixed resources.
- Verify default/light/dark/custom themes with screenshot evidence and representative large/paged folders.
- Full host integration build, package publication, DEV deployment and owner visual review remain outstanding.
- Session 1 authenticated runtime integration acceptance remains outstanding and is not claimed by Session 2.
