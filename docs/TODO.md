# TODO — Issue #145: MCP connect timeout on first launch after new release

## Problem

Issue: https://github.com/khurram-uworx/CodeMemory/issues/145 (bug, open)

Unpinned `npx -y @uworx/code-memory` can time out on first launch after a new npm release.
Root cause is install-time, not MCP runtime:

- `packages/code-memory/package.json` runs `postinstall: node download-binary.js`.
- `download-binary.js` downloads `https://github.com/khurram-uworx/CodeMemory/releases/download/v<version>/code-memory-<rid>.zip` (~96 MB) and extracts a self-contained .NET binary into `bin/`.
- A cold npx install after a new release pays that download/extract before `bin/code-memory.js` can launch the binary, so the MCP client startup handshake window (OpenCode default 30s) is exceeded -> "Request timed out".
- `bin/code-memory.js` exits with a stderr-only message when the binary is missing (opaque to MCP clients).
- `check-update.js` already contains versioned-cache helpers (`getVersionsDir`, `downloadAndExtract`, manifest/prune) but is not wired into the launcher.

The .NET MCP server itself is not the blocker: `src/CodeMemory.Mcp/Program.cs` starts stdio MCP immediately and indexes in background (ping reports `indexingCompleted:false` until ready). The failure happens before the binary launches.

## Grounding (G1)

- Codebase navigation (code-memory MCP, `ping` ok, `version 0.7.0+580c16b660068eaa50a9fa3629e3d41b10d6ce45`): used `sql_query` on `ChunkRecord`/`SymbolRecord` and `semantic_search` to locate package/release/startup surfaces. Observed package JS files are chunk-indexed; most working-tree `src/*` symbols are not symbol-indexed in this workspace index (cloned-repo fixtures dominate symbols) — so source reads were used as authoritative.
- Read authoritative sources: `packages/code-memory/package.json`, `packages/code-memory/download-binary.js`, `packages/code-memory/bin/code-memory.js`, `packages/code-memory/check-update.js`, `packages/code-memory/README.md`, `RELEASING.md`, `.github/workflows/cd.yml`, `src/CodeMemory.Mcp/Program.cs`, `src/CodeMemory.Mcp/CodeMemoryFileLogger.cs`.
- Release flow confirmed (`RELEASING.md`, `cd.yml`): tag builds win-x64/linux-x64 zips, GH release publishes assets, npm publish happens after release exists; asset name matches `code-memory-<rid>.zip`.
- MS Learn grounding: not directly applicable to MCP stdio JSON-RPC/npm postinstall behavior; no MS-doc contract governs this package. Protocol/behavior grounded in code + issue evidence.

## Blast radius

- **Changed (npm package only):** `packages/code-memory/package.json`, `packages/code-memory/bin/code-memory.js`, `packages/code-memory/download-binary.js`, `packages/code-memory/check-update.js` (reuse helpers / small export-safe additions), `packages/code-memory/README.md`.
- **Possibly updated for consistency:** `RELEASING.md` (postinstall wording) and root `README.md` only if it claims postinstall download / lacks pinning guidance (verify; keep minimal).
- **Not changed:** .NET server (`src/CodeMemory.Mcp/*`), indexing, storage, MCP tools, CI build/release workflows, Docker, tests projects.
- **Runtime impact:** npm install/npx install becomes fast (no postinstall download). First run where binary is absent enters a download/bootstrap path; warm runs unchanged (binary found). No C# behavior changes.
- **Risk:** MCP stdio shim must be JSON-RPC-correct enough for clients (`initialize`, notifications, `tools/list`, `tools/call`, `ping`). Download path must be locked to avoid concurrent double-download. Windows/Linux path handling must remain correct.

## Proposed changes

### 1) Remove blocking postinstall (fixes cold-install timeout trigger)

- `package.json`: remove `"postinstall": "node download-binary.js"` script (or replace with a no-op that does not download). Keep `download-binary.js` in `files` for manual fallback.
- Update package README "How it works" / install note accordingly.

### 2) Make launcher bootstrap-safe and MCP-handshake-responsive

Rework `bin/code-memory.js`:

- Resolve binary in order:
  1. packaged/local `bin/CodeMemory.Mcp(.exe)` (existing behavior / manual download)
  2. versioned user cache: `<getVersionsDir()>/v<pkg.version>/CodeMemory.Mcp(.exe)` (persisted across npx cache churn)
- If found: `spawnSync` as today (warm path unchanged).
- If missing: start background download of the *package's own version* binary to the versioned cache (reuse `download-binary.js`/`check-update.js` helpers; lock to prevent concurrent downloads). While downloading, run a minimal stdio MCP JSON-RPC shim that:
  - responds to `initialize` immediately with serverInfo/capabilities (tools) so clients do not time out;
  - handles `notifications/initialized` (no-op);
  - responds to `ping` / `tools/list` / `tools/call` with an actionable structured status: "CodeMemory native binary v<version> is downloading/extracting; retry shortly" (and download error details if failed);
  - returns JSON-RPC method-not-found for unknown methods.
- Shim exits when stdin closes. Next launch finds cached binary and spawns the real .NET MCP server.

Sketch (shim shape, minimal):

```js
// on request: initialize -> {protocolVersion, capabilities:{tools:{}}, serverInfo:{name,version}}
// tools/list -> [{name:'ping', ...}] (or honest tool set)
// tools/call/ping -> content text/JSON with downloading=true, message, version, cachePath
// notifications -> ignore
```

### 3) Shared download helper / reuse

- Factor/reuse download logic so launcher downloads the package version (not "latest from npm registry" like check-update's update path). Prefer a small helper exported from `download-binary.js` or a tiny new file included in `files` (decision: keep files minimal; avoid breaking manual `node download-binary.js`).
- `download-binary.js` keeps manual CLI behavior (downloads to `bin/` as before) but should also be safe/clear; may also populate cache or be used by launcher.
- Ensure linux chmod + redirect handling preserved.

### 4) Actionable errors (issue fix 4)

- When download fails, shim reports explicit error (HTTP/status/url/where to look) via tool responses and logs to stderr.
- When binary missing and no shim possible (shouldn't happen), keep clear stderr message.

### 5) Docs / guidance (issue fix 3, partial 5)

- `packages/code-memory/README.md`: add version-pinning guidance (`@uworx/code-memory@<version>`), explain first-run download/cache and that cold first run may show "downloading" status until binary ready; keep npx example but recommend pinning for MCP client configs.
- Root `README.md`: mirror pinning guidance where it shows MCP config (minimal).
- `RELEASING.md`: align "How it works / postinstall" note with new behavior.

## Decisions / red flags (need human confirmation before/if risky)

- **D1 (chosen):** Remove postinstall download and handle download at launcher first-run with a responsive MCP shim. This directly removes the install-time timeout trigger and gives actionable status. Tradeoff: first run after a new version still downloads ~96MB, but the MCP handshake stays responsive and tool calls report progress instead of timing out.
- **D2:** Cache location = versioned user cache (`getVersionsDir()/v<version>`), same scheme as `check-update.js`, so binaries survive npx cache churn.
- **D3:** No new runtime deps; plain Node.js. No MCP SDK added to the npm package.
- **D4:** Keep `download-binary.js` manual fallback working.
- **Red flag:** stdio shim must not break MCP clients; keep protocol minimal/correct. I will keep it narrow (initialize/ping/tools/list/tools/call) and test manually with a stdio JSON-RPC script.
- **Red flag:** concurrent npx launches could race downloads — use a lock file in cache dir.

If you want a different strategy (e.g. npm platform optionalDependencies / ship binary in tarball), stop me before implementation.

## Verification

- `node --check` / `node -c` syntax check for all package JS files.
- Manual stdio simulation (no network download needed for shim path by forcing missing-binary path / temp HOME): send `initialize`, `notifications/initialized`, `tools/list`, `tools/call` ping over stdin and confirm immediate JSON-RPC responses.
- Manual warm-path simulation: place fake binary in cache/bin resolution path and confirm launcher spawns it (or resolves path) unchanged.
- `npm pack --dry-run` in `packages/code-memory` to confirm packaged files.
- Confirm `gh issue view 145` acceptance mapping: no postinstall blocking download; initialize responsive during cold start; actionable error; pinning guidance documented.
- Ask before running any long-running/build/test commands (none required for this JS-only change).

## Planned commits

1. `docs: plan issue #145 npm cold-start timeout fix in TODO.md`
2. `fix: avoid postinstall binary download blocking MCP startup` (launcher bootstrap + shim + download path + package.json)
3. `docs: add MCP version pinning and cold-start guidance` (README/RELEASING updates)
4. `docs: remove TODO.md — plan executed` (only after G2 reviews clear)

## GitHub issues log

- [ ] #145 — MCP connect times out on first launch after a new release (postinstall downloads ~96 MB binary from GitHub Releases) (this plan)
