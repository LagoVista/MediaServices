# M006 — Contextual upload and generation

Status: Pending. Depends on M002, M003.

Create/upload media in the selected library and ParentFolder, including desktop file drop. Carry destination through existing creation/generation flows, including audio and image generation and video outputs where supported. If a generation surface cannot yet accept destination, identify the contract gap explicitly; do not silently save to root. Preserve new revision semantics and existing editor capabilities. Show per-file progress/error and refresh after persistence.

Acceptance: upload and supported generation routes persist to selected folder; existing callers without folder continue at root; revisions stay on original resource; failed upload does not create phantom visible item.
