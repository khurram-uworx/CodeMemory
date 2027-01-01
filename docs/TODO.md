# TODO — Align host docs and version to 0.8.2

## Problem
- After SPLIT-2 this repo is the ASP.NET host/product only, but `GETTING-STARTED.md` and `ARCHITECTURE.md` still describe the pre-split monorepo/STDIO-MCP layout.
- README/CONTAINER-README have small stale split leftovers.
- Host version is `0.8.0` while the consumed core NuGet is pinned to `0.8.2`.

## Blast radius
- Docs only: `README.md`, `GETTING-STARTED.md`, `ARCHITECTURE.md`, `CONTAINER-README.md`.
- Version metadata only: `src/CodeMemory.AspNet/CodeMemory.AspNet.csproj` (`Version`/`FileVersion`/`InformationalVersion`).
- No runtime behavior changes. No storage/schema/API changes.

## Planned changes
- [ ] Rewrite `GETTING-STARTED.md` for ASP.NET host onboarding (run host, config, dashboard, `/api/mcp/{repoName}`), with short pointer to core repo for STDIO/npm.
- [ ] Rewrite `ARCHITECTURE.md` to actual host repo structure; document "core via NuGet CodeMemory 0.8.2" boundary; remove moved `src/CodeMemory`, `src/CodeMemory.Mcp`, `packages/code-memory`, `CodeMemory.Storage` project claims.
- [ ] Align `README.md` small stale bits (both-hosts wording, core package labeling, split-context note).
- [ ] Align `CONTAINER-README.md` (host image context, minor casing/note).
- [ ] Bump `CodeMemory.AspNet` version metadata to `0.8.2`.

## Verification
- `dotnet build CodeMemory.slnx -c Debug` passes.
- Ask before running tests (`dotnet test` not expected to be needed for docs/version-only change; confirm if desired).

## Planned commits
- docs: plan host docs/version alignment in TODO.md
- docs: rewrite getting started for asp.net host
- docs: align architecture/readme/container docs to host repo
- chore: bump asp.net host version to 0.8.2
- docs: remove TODO.md — plan executed

## GitHub issues log
- #157 — Upgrade host to CodeMemory 0.8.3 when SqliteVec supports CosineSimilarity (existing; not in scope)
