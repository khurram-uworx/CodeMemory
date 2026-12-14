# TODO — 0.7.1 release

## Problem

Prepare a patch release `0.7.1` from current `main` (ahead of `v0.7.0` tag `580c16b` by 18 commits, including #145/#146/#147/#148). The user requested a `release/071` branch and the "needful" release prep (version bumps + README notes). npm publishing is **not** performed by the agent — human will handle it (explicitly requested).

## Proposed changes

1. **Bump versions to `0.7.1`** (source of truth for package/runtime version):
   - `src/CodeMemory/CodeMemory.csproj` — `<Version>0.7.0</Version>` → `0.7.1`
   - `src/CodeMemory.Mcp/CodeMemory.Mcp.csproj` — `<Version>`, `<FileVersion>` (`0.7.1.0`), `<InformationalVersion>` → `0.7.1` / `0.7.1.0`
   - `src/CodeMemory.AspNet/CodeMemory.AspNet.csproj` — same three fields
   - `packages/code-memory/package.json` — `"version": "0.7.0"` → `"0.7.1"`
   - `packages/code-memory/README.md` — pinned examples `@uworx/code-memory@0.7.0` → `@0.7.1` (npm package README; found during G1 grounding)

2. **README notes** — add a `What's new in 0.7.1:` subsection (patch notes) under/near the existing `What's new in 0.7:` section, summarizing post-v0.7.0 changes factually:
   - Kotlin language indexing support (#147)
   - Skip unresolved-receiver call edges to avoid false call graph links (#146)
   - npm MCP cold-start fix: avoid postinstall binary download blocking startup + version pinning/cold-start guidance (#145 / #150)
   - Dependency/runtime upgrades and container/docker compose refresh (#148)

   Keep notes scoped to what actually landed on main; do not overclaim.

## Blast radius

- Version metadata only in the 3 shipping csproj files + npm package manifest. No runtime code changes.
- README.md documentation only.
- No API/behavior changes, no storage/schema changes, no MCP tool contract changes.
- Risk: low. Main risk is missing a version location or inconsistent version string; mitigated by `rg "0\.7\.0"` / `rg "Version>0\.7"` verification.

## Verification steps

- `rg "0\.7\.0" src packages/code-memory/package.json packages/code-memory/README.md` confirms no stale 0.7.0 version strings remain where 0.7.1 is intended (root README "What's new in 0.7" heading remains as section label — intentional).
- `rg "<Version>0\.7\.1|\"version\": \"0\.7\.1\"|0\.7\.1\.0|@uworx/code-memory@0\.7\.1" src packages/code-memory` confirms bumps.
- Build: `dotnet build CodeMemory.slnx -c Release` (or solution build) — ask human before running tests.
- Tests: ask human before running `dotnet test`.

## Planned commits

1. `docs: plan 0.7.1 release in TODO.md`
2. `chore: bump versions to 0.7.1` (csproj + package.json + packages/code-memory/README.md pins)
3. `docs: add 0.7.1 release notes to README`
4. `docs: remove TODO.md — plan executed` (only after G2 review clears)

## Release / PR flow (per human instruction)

- After PR is ready: **prompt human to review and merge** (do not merge). Push/PR only with explicit confirmation.
- After merge: human goes to `main`, pulls latest, tags the release, then does npm publishing. **Agent must ask human for assistance for npm publishing** (do not publish).
- Tagging/publishing happen on merged `main`, not on this branch.

## Grounding / G1 notes

- Grounding: confirmed version fields by grepping codebase (`rg` over `src/` + `packages/`); confirmed post-v0.7.0 delta via `git log v0.7.0..HEAD`. No external API behavior change; no Microsoft/.NET API changes involved.
- code-memory MCP: not needed for this doc/version-only change; repo navigation done via rg/git.
- G1 finding (needs human confirmation): `packages/code-memory/README.md` contains pinned `@uworx/code-memory@0.7.0` examples — I included bumping these to `0.7.1` in scope. Please confirm this is desired.
- Decision/red flag check: npm publishing explicitly out of scope per human instruction ("ask human for assistance"). No other decisions detected.

## GitHub issues log

- [ ] #145 — npm cold-start timeout / postinstall download blocking MCP startup (referenced; already closed/merged on main via #150)
- [ ] #146 — unresolved-receiver call edges (referenced; merged via #149)
- [ ] #147 — Kotlin language indexing support (referenced; merged via #147)
- [ ] #148 — upgrades (referenced; merged via #148)

No new issues created during this release-prep task.

