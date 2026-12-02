# M004 — Grid, details and preview

Status: **Initial source implemented; integration and visual acceptance blocked by M003 package publication**. Depends on M003.

## Implemented

- Grid and details modes.
- Folder-first ordering in both modes; sortable name/type controls.
- Thumbnail-size control; image thumbnails load lazily.
- Media-type fallbacks for folders, images, video, audio, documents and generic resources.
- Selection independent of navigation; inspector shows image/video/audio preview where a usable link is available.
- PDF preview is restricted to HTTP(S) links and uses Angular `DomSanitizer` resource-URL handling.
- Inspector shows resource name, type, description and ID, plus host edit/download actions. Folder selection has an Open Folder action.
- Host callbacks preserve the existing media resource editor, resource creation and generated-audio flows.

## Source evidence

- Reusable UI: [softwarelogistics/ui-media-controls](https://github.com/softwarelogistics/ui-media-controls), main commit `c2f69d4d26cef73e9d63d1e736a90be60cec5a87`.
- Host integration: [softwarelogistics/ui-media-tools](https://github.com/softwarelogistics/ui-media-tools/tree/feature/media-explorer-foundation), branch commit `77ad706f562fd75bd82b5e3cae3973d79af5929f`.
- Latest controls compile proof: `26553118353045079f07d9cdbff720e4` (restore/build succeeded; no npm test script configured).
- Host compile remains blocked: `671ad296166b4075963b94c4e5ea0061`, TS2305 because the published package does not expose `MediaExplorerComponent`. See M003 for the NPM packaging failure evidence.

## Remaining acceptance

- Resolve M003 NPM packaging and host compilation blocker.
- Add revision metadata and semantic descriptions when present; current inspector only surfaces summary name/type/description/ID.
- Add preview tests for image/video/audio/PDF, missing links, fallback icons, semantic description and long metadata.
- Verify double-click and Enter semantics, sorting, folder-first ordering and selection across mixed resources.
- Verify default/light/dark/custom themes with screenshot evidence and representative large/paged folders.
- DEV deployment and owner visual review remain outstanding.
- Session 1 authenticated runtime integration acceptance remains outstanding and is not claimed by Session 2.
