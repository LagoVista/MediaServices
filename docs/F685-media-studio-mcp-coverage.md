# F685 — Media Studio MCP coverage

Phase 1: use existing service managers; no SOP runtime, scheduler or new rendering pipeline. All new MCP endpoints are in the existing media family and require authentication. Existing manager-level org/user authorization remains authoritative.

## Authoring/catalog operations

| Controller | Existing REST operation | New MCP operation |
|---|---|---|
| VideoProductionController | `[HttpGet("/api/media/videoproduction/factory")]` | `video-production-factory` |
| VideoProductionController | `[HttpPost("/api/media/videoproduction")]` | `video-production-create` |
| VideoProductionController | `[HttpPut("/api/media/videoproduction")]` | `video-production-update` |
| VideoProductionController | `[HttpPost("/api/media/videoproduction/{id}/cost/estimate")]` | `video-production-cost-estimate` |
| VideoProductionController | `[HttpPost("/api/media/videoproduction/{id}/preview/audio")]` | `video-production-preview-audio` |
| VideoProductionController | `[HttpPost("/api/media/videoproduction/{id}/secondary/{locale}/preview/audio")]` | `video-production-secondary-preview-audio` |
| VideoProductionController | `[HttpPost("/api/media/videoproduction/{id}/status")]` | `video-production-status-refresh` |
| VideoProductionController | `[HttpPost("/api/media/videoproduction/{id}/vimeo/publish")]` | `video-production-vimeo-publish` |
| VideoProductionController | `[HttpPost("/api/media/videoproduction/{id}/vimeo/refresh")]` | `video-production-vimeo-status-refresh` |
| VideoAvatarController | `[HttpGet("/api/media/videoavatar/factory")]` | `video-avatar-factory` |
| VideoAvatarController | `[HttpGet("/api/media/videoavatar/{id}")]` | `video-avatar-get` |
| VideoAvatarController | `[HttpGet("/api/media/videoavatars")]` | `video-avatar-list` |
| VideoAvatarController | `[HttpPost("/api/media/videoavatar")]` | `video-avatar-create` |
| VideoAvatarController | `[HttpPut("/api/media/videoavatar")]` | `video-avatar-update` |
| VideoAvatarController | `[HttpDelete("/api/media/videoavatar/{id}")]` | `video-avatar-delete` |
| VideoAvatarController | `[HttpDelete("/api/media/videoavatar/{id}/look/{lookId}")]` | `video-avatar-delete-failed-look` |
| VideoAvatarController | `[HttpPost("/api/media/videoavatar/{id}/provider/ensure")]` | `video-avatar-provider-ensure` |
| VideoAvatarController | `[HttpPost("/api/media/videoavatar/{id}/provider/status")]` | `video-avatar-provider-status` |
| VideoAvatarController | `[HttpPost("/api/media/videoavatar/{id}/provider/reconcile")]` | `video-avatar-provider-reconcile` |
| VideoCompositionTemplateController | `[HttpGet("/api/media/videocompositiontemplate/factory")]` | `video-composition-template-factory` |
| VideoCompositionTemplateController | `[HttpGet("/api/media/videocompositiontemplate/{id}")]` | `video-composition-template-get` |
| VideoCompositionTemplateController | `[HttpGet("/api/media/videocompositiontemplates")]` | `video-composition-template-list` |
| VideoCompositionTemplateController | `[HttpGet("/api/media/videocompositiontemplate/{key}/keyinuse")]` | `video-composition-template-key-in-use` |
| VideoCompositionTemplateController | `[HttpPost("/api/media/videocompositiontemplate")]` | `video-composition-template-create` |
| VideoCompositionTemplateController | `[HttpPost("/api/media/videocompositiontemplate/fromcomposition/{compositionId}")]` | `video-composition-template-from-composition` |
| VideoCompositionTemplateController | `[HttpPut("/api/media/videocompositiontemplate")]` | `video-composition-template-update` |
| VideoCompositionTemplateController | `[HttpDelete("/api/media/videocompositiontemplate/{id}")]` | `video-composition-template-delete` |
| VideoCompositionBlockTemplateController | `[HttpGet("/api/media/videocomposition/blocktemplate/factory")]` | `video-composition-block-template-factory` |
| VideoCompositionBlockTemplateController | `[HttpPost("/api/media/videocomposition/blocktemplate/fromblock")]` | `video-composition-block-template-from-block` |
| VideoCompositionBlockTemplateController | `[HttpPut("/api/media/videocomposition/blocktemplate/{id}/fromblock")]` | `video-composition-block-template-update-from-block` |
| VideoCompositionBlockTemplateController | `[HttpGet("/api/media/videocomposition/blocktemplate/{id}/block")]` | `video-composition-block-template-block-from-template` |
| VideoCompositionBlockTemplateController | `[HttpGet("/api/media/videocomposition/blocktemplate/{id}/block-reference")]` | `video-composition-block-template-block-reference-from-template` |
| VideoCompositionBlockTemplateController | `[HttpGet("/api/media/videocomposition/blocktemplate/{id}")]` | `video-composition-block-template-get` |
| VideoCompositionBlockTemplateController | `[HttpGet("/api/media/videocomposition/blocktemplates")]` | `video-composition-block-template-list` |
| VideoCompositionBlockTemplateController | `[HttpGet("/api/media/videocomposition/blocktemplate/{key}/keyinuse")]` | `video-composition-block-template-key-in-use` |
| VideoCompositionBlockTemplateController | `[HttpPost("/api/media/videocomposition/blocktemplate")]` | `video-composition-block-template-create` |
| VideoCompositionBlockTemplateController | `[HttpPut("/api/media/videocomposition/blocktemplate")]` | `video-composition-block-template-update` |
| VideoCompositionBlockTemplateController | `[HttpDelete("/api/media/videocomposition/blocktemplate/{id}")]` | `video-composition-block-template-delete` |
| EntityVideoCompositionController | `[HttpGet("/api/media/entityvideocomposition/sources/{entityType}")]` | `entity-video-composition-sources` |
| EntityVideoCompositionController | `[HttpGet("/api/media/entityvideocomposition/source/{entityType}/{entityId}")]` | `entity-video-composition-source-get` |
| EntityVideoCompositionController | `[HttpPost("/api/media/entityvideocomposition")]` | `entity-video-composition-create` |
| EntityVideoCompositionController | `[HttpPost("/api/media/entityvideocomposition/{entityType}/{entityId}/sync")]` | `entity-video-composition-sync` |
| EntityVideoCompositionController | `[HttpPost("/api/media/entityvideocomposition/production")]` | `entity-video-composition-production-prepare` |
| EntityVideoCompositionController | `[HttpPost("/api/media/entityvideocomposition/from-production")]` | `entity-video-composition-from-production` |
| EntityVideoCompositionController | `[HttpPut("/api/media/entityvideocomposition/{entityType}/{entityId}/info")]` | `entity-video-composition-info-update` |
| VideoProviderController | `[HttpGet("/api/media/video/providers/heygen/voices")]` | `video-provider-heygen-voices` |
| VideoProductionController | POST .../{id}/submit | `video-production-submit` |
| VideoCompositionController | POST .../{id}/mcp/assemble | `video-composition-assemble` |
| VideoCompositionController | POST .../{id}/mcp/vimeo | `video-composition-vimeo-publish` |
| VideoMediaImportController | POST .../{id}/mcp/media/ensure | `video-production-media-ensure` |

Existing production get/list and cost reconciliation, composition CRUD and nested block/label factories, media resource/image/brand/image-family tools remain available. Worker callback endpoints and raw worker request/upload URLs are intentionally not exposed as new agent-facing tools.

## Execution semantics

- Create drafts using factories and existing complete-record update contracts.
- Preview narration is an explicit provider call; use generated audio revision in production rather than regenerating unnecessarily.
- Submit returns saved production/provider ID; use get/refresh status and import ensure rather than blocking on provider rendering. In-flight submissions are serialized using existing cache leases and guarded by persisted status.
- Assembly and Vimeo jobs use existing worker preparation/launch and persisted composition state. Agent-facing job receipts omit raw internal request, callback token and signed upload URLs.
- Poll via the existing get operations. Retry a failed render/assembly explicitly, not on a status read. A completed retake remains a separate operator decision.
- Do not automatically publish. DEV commissioning calls and actual provider charges require the applicable authorization.

## Verification still required at DEV runtime

Confirm tool discovery and schemas after API Host consumes the published package. Commission production draft, existing avatar/voice lookup, narration, submission, provider completion, authorized media import, portrait/landscape compositions and assembly. Verify duplicate submission, retry/reconnect and tenant permission boundaries. Inspect remaining Studio-specific operations, including image/narration timing, output preview and supported cancellation/resume behavior; document unsupported operations rather than invent new processing infrastructure. Keep publication private unless explicitly authorized. No LIVE deployment.
