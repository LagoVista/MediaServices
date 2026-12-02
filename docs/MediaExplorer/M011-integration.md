# M011 — End-to-end proof and DEV rollout

Status: Pending. Depends on M010.

Run backend tests, generated contract build, shared UI tests and ui-media-tools build/e2e. Validate actual authorized DEV library with nested folders, legacy root resources, upload, inline rename, moves, revisions, deletes, two-session live sync and reconnect. Validate no storage URL/identity/history changes from organizational operations and no cross-org leakage. Verify user preference persistence and visual acceptance. Record test counts, run durations, source commits, package versions and actionable failure summaries with detailed diagnostics. Publish/deploy via the established Forge workflow when authorized, verify desired/observed DEV rollout and smoke test; do not claim success on build acceptance alone.

Acceptance: evidence of successful tests and DEV smoke, or explicit blockers with originating failure; no unresolved critical correctness/theme/security issue.
