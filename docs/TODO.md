# TODO — 0.8.0 release

## Problem

Prepare a minor release `0.8.0` from current `main` (ahead of `v0.7.1` tag by 11 commits, including #152/#153/#154). The user requested a `release/080` branch and release prep (version bumps + README notes), and explicitly confirmed: push + create PR after review, then run the PR test plan and fix any issues, then update PR description/comment when green.

## Proposed changes

1. **Bump versions to `0.8.0`** (source of truth for package/runtime version):
   - `src/CodeMemory/CodeMemory.csproj` — `<Version>0.7.1</Version>` → `0.8.0`
   - `src/CodeMemory.Mcp/CodeMemory.Mcp.csproj` — `<Version>`, `<FileVersion>` (`0.8.0.0`), `<InformationalVersion>` → `0.8.0` / `0.8.0.0`
   - `src/CodeMemory.AspNet/CodeMemory.AspNet.csproj` — same three fields
   - `packages/code-memory/package.json` — `"version": "0.7.1"` → `"0.8.0"`
   - `packages/code-memory/README.md` — pinned example `@uworx/code-memory@0.7.1` → `@0.8.0` (npm package README; confirmed by grep)

2. **README notes** — add a `What's new in 0.8.0:` subsection above the existing `What's new in 0.7.1:` section, summarizing post-v0.7.1 changes factually:
   - Symbol `SimpleName` field added to the symbol model and extractors, exposed in `sql_query` and AspNet `DESCRIBE` schema so agents can query/filter by short symbol name (#152 / PR #154)
   - npm MCP bootstrap hands off to the real MCP binary after download completes (fixes cold-start bootstrap path) and docs recommend `@latest` for MCP client configs (#145 follow-up / PR #153)

   Keep notes scoped to what actually landed on main; do not overclaim.

## Blast radius

- Version metadata only in the 3 shipping csproj files + npm package manifest. No runtime code changes.
- README.md + packages/code-memory/README.md documentation only.
- No API/behavior changes, no storage/schema changes, no MCP tool contract changes (SimpleName already landed on main; this branch only bumps versions/docs).
- Risk: low. Main risk is missing a version location or inconsistent version string; mitigated by `rg "0\.7\.1"` / version-string verification.

## Verification steps

- `rg "0\.7\.1" src/CodeMemory/CodeMemory.csproj src/CodeMemory.Mcp/CodeMemory.Mcp.csproj src/CodeMemory.AspNet/CodeMemory.AspNet.csproj packages/code-memory/package.json packages/code-memory/README.md` confirms no stale 0.7.1 version strings remain where 0.8.0 is intended (root README "What's new in 0.7.1" heading remains as section label — intentional).
- `rg "<Version>0\.8\.0|\"version\": \"0\.8\.0\"|0\.8\.0\.0|@uworx/code-memory@0\.8\.0" src packages/code-memory` confirms bumps.
- Build: `dotnet build CodeMemory.slnx -c Release` (ask-before-tests rule noted; user explicitly confirmed running test plan for this PR).
- Tests: run the PR test plan / relevant tests after PR is created (user explicitly confirmed) and fix any identified issue.

## Planned commits

1. `docs: plan 0.8.0 release in TODO.md`
2. `chore: bump versions to 0.8.0` (csproj + package.json + packages/code-memory/README.md pin)
3. `docs: add 0.8.0 release notes to README`
4. `docs: remove TODO.md — plan executed` (only after G2 review clears)

## Release / PR flow (per human instruction)

- User explicitly confirmed: create branch `release/080`, implement plan, review branch changes, then push and create PR.
- After PR is created: test branch changes / PR test plan and fix any identified issue (user confirmed running tests).
- When issues are sorted: update PR description marking things are dandy; add concluding PR comment stating what was tested and how.
- npm publishing/tagging remains a human/release follow-up (not done by agent) unless separately requested.

## Grounding / G1 notes

- Grounding to perform after this plan commit (before implementation): confirm version fields via codebase grep (`rg` over `src/` + `packages/`), confirm post-v0.7.1 delta via `git log v0.7.1..HEAD`, and sanity-check release-note claims against merged PRs (#153/#154). No .NET/Microsoft API behavior change is introduced by this version/docs-only bump; microsoft-learn grounding is not applicable beyond confirming no API claims are made.
- code-memory MCP: use for a light sanity check (ping/symbol lookup) if available; not required for this doc/version-only change.
- Blast radius is trivial (metadata/docs only). No decisions/red flags identified so far; if grounding surfaces one, stop and ask human.

## GitHub issues log

- [ ] #152 — SimpleName in symbol model / sql_query / AspNet schema (referenced; merged on main via PR #154)
- [ ] #145 — npm cold-start/bootstrap follow-up (referenced; merged on main via PR #153)

No new issues created during this release-prep task.
