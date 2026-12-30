# Plan: #145 follow-up — remove version-pin surrender + make cold-start bootstrap self-healing

## Problem

Issue #145 (MCP connect timeout on first launch after a new release) was closed by PR #150, but two real problems remain:

1. **README hard-pins a concrete version (`@uworx/code-memory@0.7.1`).** The npm README recommends pinning and uses `@0.7.1` in copy-paste MCP config examples. This freezes users on 0.7.1 (no fixes/features on later releases) and reads as surrendering on #145 instead of making the launcher robust. It is also inconsistent with the unpinned `--init` example in the same README.
2. **Bootstrap shim dead-ends when the harness keeps the MCP process alive.** `packages/code-memory/bin/code-memory.js` cold path answers `initialize` immediately, downloads the versioned binary, then sets `downloadPhase:"ready"` but never hands over to the real binary. It tells the client "Restart the MCP server/client to use it". Non-`ping` tool calls return `isError: true` in every shim phase, including `ready`. Modern harnesses (including OpenCode) may keep MCP processes alive across session exits; in that case the shim stays running forever in degraded mode and every real tool call remains broken for the process lifetime. Warm-path process reuse also means a new version is never observed until the process is actually respawned.

Evidence (current code):
- `packages/code-memory/README.md` — pinned `@0.7.1` in setup/`--repo` examples + bold "Pin the version (recommended...)" note; `--init` example is unpinned.
- `packages/code-memory/bin/code-memory.js` — `handleRequest()` advertises `tools.listChanged: false` and only `ping`; `toolResultText()` marks non-error only for `ping` payload but non-ping `tools/call` always returns `isError: true`; `downloadBinaryToCache()` sets ready but never transitions; `runBootstrapShim()` never spawns real binary after download.
- `packages/code-memory/download-binary.js` — downloads `v${pkg.version}`; no handover responsibility (stays as-is).
- `packages/code-memory/check-update.js` — exists but unused by launcher (out of scope).

## Decisions (resolved)

- Default docs/examples use `@uworx/code-memory@latest` (explicit dist-tag) so users track releases by default. Pinning a specific version is documented only as an opt-in for reproducible/controlled rollouts (CI / locked environments), not the recommended default. This matches the user's direction ("idiomatic: company/package or company/package@latest") and keeps #145's real fix in behavior, not doc surrender.
- Bootstrap fix is in-process shim -> real-binary stdio proxy handover (no client restart). Exec/replace is not viable because the client already completed `initialize` against the shim; a fresh real binary would expect its own initialize. The shim must synthesize an initialize handshake with the child real server, then transparently proxy.

## Proposed changes

### 1) `packages/code-memory/README.md` (docs)

- Replace `@uworx/code-memory@0.7.1` with `@uworx/code-memory@latest` in:
  - `npx -y @uworx/code-memory@latest --help`
  - MCP config `args` examples (both basic and `--repo`)
- Replace the "Pin the version (recommended for MCP client configs)" block with guidance that recommends `@latest` (or unversioned) so clients pick up fixes/features; mention specific-version pinning only as an opt-in for deterministic/controlled environments. Keep the note about first-run-after-new-release download behavior accurate (shim keeps handshake responsive; binary is cached per version).
- Keep `--init` example consistent (`@uworx/code-memory@latest` or same chosen default form; use one form consistently across the file).
- Update "How It Works" to say the launcher bootstraps the matching native binary and, once ready, hands off to the real MCP server in the same process/session (no manual restart required). Keep manual fallback.

### 2) `packages/code-memory/bin/code-memory.js` (launcher)

- Advertise `capabilities.tools.listChanged: true` in shim `initialize` result (was `false`) so the client can accept a post-handover tool list refresh.
- Add proxy/handover state:
  - track `clientProtocolVersion` (from client initialize params) for synthetic child init.
  - track `mode`/child process + pending init id (`__codememory_bootstrap_init__`).
- Add `startProxy(state)`:
  - resolve binary path (`resolveBinaryPath()`); no-op/fail if missing.
  - `spawn(realBinary, process.argv.slice(2), { stdio: ['pipe','pipe','inherit'] })`.
  - send synthetic `initialize` to child using client's protocol version (`params.protocolVersion || '2024-11-05'`) and minimal clientInfo `{name:"code-memory-bootstrap-proxy", version: pkg.version}`; then send `notifications/initialized`.
  - read child stdout lines: swallow the synthetic init response (matching reserved id); once seen, mark proxy active and emit `notifications/tools/list_changed` to client; thereafter forward child stdout lines to process.stdout.
  - on child exit/error, surface an explicit error state (and exit non-zero / close stdin as appropriate) rather than hanging.
- Route stdin handling by mode:
  - shim mode: current behavior (handleRequest locally).
  - proxy-active mode: forward raw JSON-RPC line to child stdin (notifications and requests). Do not locally handle.
  - proxy-starting mode: keep serving shim responses for a short window / until active (safe default: continue shim handling except queue not needed; handover is fast once binary exists). Prefer simplest safe option: buffer nothing; reply with "starting real server, retry" only if a request races before proxy active; but avoid breaking in-flight semantics. (Implementation choice: set mode to `proxy-starting` before spawn, switch to `proxy` after synthetic init response; while `proxy-starting`, respond to ping with a ready-starting status and return actionable isError for other tool calls.)
- Trigger handover when download becomes ready:
  - `downloadBinaryToCache()` already sets `phase='ready'` when binary exists / downloaded / other process finished. After it resolves (and also when it detects ready in wait loop), call `startProxy(state)` if not already proxying.
  - `bootstrapAndHandover(state)` helper: `await downloadBinaryToCache(state); if (state.phase === 'ready') await startProxy(state);`
- On client stdin close/end, close child stdin / terminate child if present.
- Keep warm path unchanged (`resolveBinaryPath()` -> `spawnBinary()`).

Design notes / red flags resolved:
- Client initialize was already answered by shim: we must NOT forward the client's original initialize to the child after the fact (would double-initialize). Synthetic init is only shim<->child.
- Child's initialize response is consumed, not forwarded (client already has one).
- `listChanged` was false in old shim response; changing to true is additive and required for clean refresh.
- Forward client's requested protocol version to child init to minimize mismatch.
- No change to download location/layout, versioned cache, lock, or binary selection.

### 3) `RELEASING.md` (docs alignment)

- Scan and align any wording that recommends pinning for #145-style reasons; if none, no change. (Verified: no pinned-version reference currently; only update if text implies pinning.)

## Blast radius

- `packages/code-memory/README.md` — documentation only. Affects copy-paste MCP setup guidance. No runtime behavior.
- `packages/code-memory/bin/code-memory.js` — runtime launcher behavior for the cold-bootstrap path only (missing `v<pkg.version>` binary). Warm path unchanged. Risk area: stdio framing/proxy correctness, handover race, process exit/cleanup.
- `packages/code-memory/download-binary.js`, `package.json`, .NET src/tests — no changes.
- No public .NET API, no MCP tool schema on the real server, no storage/indexing behavior.

## Verification

- `node --check packages/code-memory/bin/code-memory.js`
- `node --check packages/code-memory/download-binary.js`
- `node --check packages/code-memory/check-update.js`
- `npm pack --dry-run` in `packages/code-memory` (package contents unchanged).
- Manual stdio shim simulation (missing binary / fake download failure path): `initialize` responds immediately with `tools.listChanged: true`; `tools/list` shows `ping`; `tools/call ping` reports bootstrap status.
- Manual handover simulation: point cache resolution to a fake "binary" script / simulate ready state; confirm shim emits `notifications/tools/list_changed` and subsequent tool calls are proxied (or confirm proxy wiring by spawning a small fake MCP stdio server). 
- Manual warm-path sanity: with existing cached binary present, launcher resolves and spawns real binary (no shim).
- Confirm README examples use `@latest` consistently and no hard-pinned `@0.7.1` remains in package README.

> Tests note: no dotnet tests are affected by this npm/JS/docs change; verification is node checks + manual stdio simulations. I will ask before running any long-running test command if one becomes needed.

## Grounding (G1)

- Grounded in actual code: read `packages/code-memory/bin/code-memory.js`, `download-binary.js`, `check-update.js`, `package.json`, `packages/code-memory/README.md`, root `README.md`, issue #145, PR #150.
- microsoft-learn MCP grounding N/A (no .NET/Tensors/VectorData API surface). This change is Node.js launcher + docs.
- code-memory MCP `ping` confirmed server indexed (v0.7.1+4c0726d). No symbol/graph impact (npm package JS is outside indexed C# symbol graph).
- No unresolved decision/red flag. User gave explicit direction for both concerns; default form chosen as `@latest` (explicit) per that direction.

## Planned commits

1. `docs: plan #145 follow-up in TODO.md`
2. `docs: recommend @latest for npm MCP config` (README alignment; RELEASING.md only if needed)
3. `fix: hand over shim to real MCP binary after bootstrap download` (launcher proxy/handover)
4. `docs: remove TODO.md — plan executed` (only after G2 review passes)

## GitHub issues log

- [ ] (none yet) — create immediately if deferred work/concern is found during execution.

## Execution reminders

- As each task executes, if deferred work or a concern is found, create a GitHub issue immediately (`gh issue create --repo khurram-uworx/CodeMemory`) and record its number in this log. Do not rely on memory or wait until the end of the plan.
- Ask before running `dotnet test` / long-running verification.
- Never push without explicit human confirmation (user has explicitly requested push+PR for this task; still confirm at the push step by following the instruction as given).
- G2: before deleting this file, run branch-whole review + review-against-this-plan; only delete when both clear.
