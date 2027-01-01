# CodeMemory Repo Split Plan

Status: agreed direction, pending execution.
Owner record: this repo (`khurram-uworx/CodeMemory`).

## Goal

Split CodeMemory into two repositories:

- **Core repo (to donate/transfer to company/foundation):** NPM + MCP + core library work.
- **This repo (kept):** ASP.NET host/product and the rest of the hosted stack.

This document captures the full plan. Execution is split into two follow-up docs:

- `docs/SPLIT-1-COPY.md` — copy/review/check in the core slice into the new company repo (run in a session against the new repo once it exists).
- `docs/SPLIT-2-UPDATING.md` — remove the copied slice from this repo and rewire this repo to consume the core as a package (run after SPLIT-1 is complete).

## Agreed boundary (based on current codebase)

### Repo A — core / foundation (donate/transfer)

Platform-agnostic, MCP-facing surface:

- `src/CodeMemory/` — core library (no ASP.NET dependency): indexing, parsing/extraction, storage abstractions, query/graph/architecture services. Packaged as NuGet `CodeMemory`.
- `src/CodeMemory.Mcp/` — stdio MCP host + SQL-over-in-memory query (`SqlQuery/*`). Packaged as dotnet tool `code-memory`.
- `packages/code-memory/` — npm launcher (`@uworx/code-memory`) that downloads the MCP binary.
- Core-facing docs/tests/workflows needed to build, test, release, and use the above (scoped copy; see SPLIT-1).

### Repo B — host / product (this repo, keep)

Opinionated hosted product built on top of core:

- `src/CodeMemory.AspNet/` — ASP.NET host, dashboard, multi-repo, EF/pgvector/sqlserver, scheduled rebuild, AspNet SQL tool.
- `src/CodeMemory.AspNet.Extensions/` — ONNX/Ollama embedding generators.
- `src/CodeMemory.ServiceDefaults/` — shared Aspire/OpenTelemetry/health/service-discovery defaults.
- `src/CodeMemory.AppHost/` — Aspire orchestration.
- `docker-compose.yml`, `monitoring/`, `CONTAINER-README.md`, Docker/Grafana/Prometheus assets, deployment-oriented docs/scripts.

### Why this boundary

- Matches existing dependency direction: `CodeMemory.AspNet -> CodeMemory (+ServiceDefaults/+Extensions)`; `CodeMemory.Mcp -> CodeMemory`; `CodeMemory` has no ASP.NET dependency.
- `CodeMemory` is already a `Microsoft.NET.Sdk` library with NuGet packaging metadata; `CodeMemory.Mcp` is already a packable dotnet tool; npm package already wraps the MCP binary.

## Target shape

- **Repo A** owns the library/protocol contract: `CodeMemory` NuGet + `CodeMemory.Mcp` dotnet tool + npm package + MCP binary releases. CI builds/tests/packs/publishes these.
- **Repo B** consumes `CodeMemory` as a **versioned NuGet `PackageReference`** (not a cross-repo `ProjectReference`). It keeps its own Docker/Aspire/release flow.
- Version bumps are deliberate: Repo B pins a tested core version and upgrades intentionally (no floating on another repo's `main`).

## Coupling / risks to handle during the split

1. **Release coupling (real).** `packages/code-memory/download-binary.js` hardcodes `REPO = 'khurram-uworx/CodeMemory'` and downloads `https://github.com/${REPO}/releases/download/v${version}/code-memory-${rid}.zip`. `RELEASING.md` and `.github/workflows/cd.yml` build/publish that binary from this repo. When core moves, release origin, `REPO` constant, tags, and npm publish flow must move with it (version tag `vX.Y.Z` must stay aligned with npm `X.Y.Z`).
2. **Tests are cross-coupled.** `tests/CodeMemory.Tests/CodeMemory.Tests.csproj` references *both* `CodeMemory` and `CodeMemory.AspNet` and source-links MCP internals via `<Compile Include=..\..\src\CodeMemory.Mcp\... Link=Includes\...>`. Split into core/MCP tests (Repo A) and AspNet/host tests (Repo B). Remove the source-link hack (use the assembly surface / `InternalsVisibleTo`, or move shared logic to the right layer).
3. **Identity/branding baked in.** Package IDs/namespaces (`CodeMemory` / `uWorx`), repo URLs in csproj files, npm scope `@uworx`, license/copyright, README links all point at `khurram-uworx/CodeMemory`. Donation/transfer requires an explicit decision: keep IDs/names vs rename (renames break consumers).
4. **Doc/metadata drift to clean up while touching.** `ARCHITECTURE.md` mentions a `CodeMemory.Storage` project not present as a separate `src/` project; solution lists `release.yml` while the workflow file is `.github/workflows/cd.yml`.
5. **Cross-repo package dependency.** After split, Repo B depends on a published core package. Plan a compatibility window (last coordinated release) so existing users are not stranded.

## Migration sequence (low-risk order)

1. **Decide boundary & names** (this doc) — confirm scope + destination org/repo name + package/namespace ownership story.
2. **SPLIT-1 (new repo):** create company repo, copy the core slice, rewire names/URLs/CI/release/npm, review, and check in. (History-preserving extraction via `git filter-repo`/`git subtree split` is an alternative to plain copy; default here is copy/review/checkin as agreed.)
3. **Publish/verify core from Repo A:** NuGet + dotnet tool + npm + binary release all working from the new location; `npx @uworx/code-memory` (or renamed scope) downloads from the new release origin.
4. **SPLIT-2 (this repo):** remove moved core/MCP/npm code, switch this repo to `PackageReference` on the released core, update solution/CI/docker/docs/tests, and verify.
5. **Transfer/donate Repo A:** transfer GitHub repo to the foundation/company org (preserves stars/issues/redirects), set governance/ownership (LICENSE, CONTRIBUTING, SECURITY, CODEOWNERS, DCO/CLA as required), transfer NuGet/npm ownership, announce new source of truth.

## Donation / transfer checklist (non-code)

- Legal/governance: MIT license confirmed, CLA/DCO policy, trademark/name usage, SECURITY.md, maintainer rights.
- Distribution ownership: NuGet package owner/org, npm scope ownership (`@uworx` -> foundation/org scope or retained with documented ownership), GitHub Actions secrets, signing keys.
- Continuity: issue/PR migration (transfer preserves them), redirect from old URL, changelog/release history, support matrix, deprecation/redirect note in this repo.

## Open decisions (fill in before/during SPLIT-1)

- Destination: `<COMPANY_ORG>/<CORE_REPO>` = `uworxltd/CodeMemory` (https://github.com/uworxltd/CodeMemory), local checkout `E:\uworxltd\CodeMemory`
- Source baseline (this repo): `khurram-uworx/CodeMemory` @ `0c0ea31` (local working tree also contains uncommitted SPLIT plan docs)
- SPLIT-1 handoff: core slice copied/reviewed/checked in at `uworxltd/CodeMemory` @ `f7dfc635451599d95f73a70e89770dc92392dd68` (short `f7dfc63`)
- Keep package IDs/names (`CodeMemory`, `code-memory` dotnet tool, `@uworx/code-memory`) or rename? = **default for SPLIT-1 copy: keep IDs/names** (least breaking); confirm before publish
- Keep `uWorx`/author metadata or rebrand? = **default for SPLIT-1 copy: keep existing `uWorx`/author/copyright metadata**, update repo URLs to `uworxltd/CodeMemory`; confirm before publish
- Copy-only (default) or history-preserving extraction (`git filter-repo` / `git subtree split`)? = **copy-only** (review/check-in), as agreed
- Versioning scheme after split (independent semver per repo) + first coordinated release version = TBD (recommend first coordinated bump so Repo B can consume a published NuGet)
- Which ADRs/docs are "core" vs "host" (confirm during SPLIT-1 review) = carried `Library-Embeddings-01.md` as core; left host/web/storage ADRs (`Library-Storage-PgVector-01`, `Observability-01` review, `Web-LocalMetrics-01`, `Web-Storage-EF-01`) for Repo B unless confirmed core


