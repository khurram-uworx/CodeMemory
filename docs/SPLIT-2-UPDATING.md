# SPLIT-2 — Update this repo after the core split

Status: execute only after SPLIT-1 is complete.
Run this in a session against **this repo** (`khurram-uworx/CodeMemory`).
Parent plan: `docs/plan/SPLIT.md`. Prerequisite: `docs/SPLIT-1-COPY.md`.

## Pre-reqs

- [x] SPLIT-1 completed: core repo exists, reviewed, and checked in (`uworxltd/CodeMemory`, https://github.com/uworxltd/CodeMemory, local `E:\uworxltd\CodeMemory`) @ `f7dfc635451599d95f73a70e89770dc92392dd68` (`f7dfc63`).
- [ ] Core release/package available to consume (NuGet `CodeMemory` version decided/published) OR a deliberate temporary feed/reference strategy agreed. (Preferred: consume a published NuGet version.)
- [ ] Decision recorded: package IDs/names kept or renamed; npm scope ownership clarified.
- [ ] This repo on a clean working tree.

## Goal

Remove the core/MCP/npm slice that now lives in the core repo, and make this repo a host/product repo that depends on the core via versioned package reference.

## Remove (moved to core repo)

- [x] `src/CodeMemory/` (core library) — removed.
- [x] `src/CodeMemory.Mcp/` (stdio MCP host) — removed.
- [x] `packages/code-memory/` (npm launcher) — removed (empty `packages/` dir removed too).
- [ ] Core-only docs/workflows that were fully moved (confirm against SPLIT-1): e.g. core-only sections trimmed from README/ARCHITECTURE/GETTING-STARTED; remove/relocate `RELEASING.md` content that belongs to core releases. Keep host-facing docs here.
- [ ] Core-only CI/release responsibilities from `.github/workflows/cd.yml` (MCP binary matrix / npm publish) — remove or repurpose; keep host/docker workflows as appropriate (`docker.yml`, host CI).
- [ ] Core-only tests that moved. For the mixed `tests/CodeMemory.Tests` project: remove `Compile Include` source-links to `..\..\src\CodeMemory.Mcp\...` and remove tests that only target core/MCP internals moved out; keep/reshape tests that cover AspNet host behavior.

## Rewire this repo

- [x] **Solution (`CodeMemory.slnx`):** removed core/MCP entries; kept AspNet, AspNet.Extensions, ServiceDefaults, AppHost, tests, probes. Removed stale `release.yml`/`RELEASING.md` solution entries.
- [x] **Project references -> PackageReference:** `CodeMemory.AspNet` and `CodeMemory.AspNet.Extensions` now use `PackageReference Include="CodeMemory" Version="0.8.2"` (+ `Memori 0.3.0` where needed). `0.8.3` is published but currently incompatible with this host's SqliteVec connector stack (`CosineSimilarity` vs `CosineDistance`); upgrade tracked as #157. Other NuGet refs bumped. `ServiceDefaults`/in-repo refs kept.
- [x] **Tests (partial):** removed MCP source-links and `CodeMemory` project ref from `tests/CodeMemory.Tests.csproj`; added `CodeMemory 0.8.3` package ref. Removed moved MCP-SQL/core-only tests (`SqlQueryService*Tests`, `CodeMemoryInitServiceTests`). **Remaining host tests need follow-up** (see notes).
- [x] **Docker / runtime:** checked `src/CodeMemory.AspNet/Dockerfile` — no removed-path references (`COPY . .` + restore/publish AspNet & Extensions; restores core via NuGet).
- [x] **CI:** removed core-binary `cd.yml` from this host repo (core release lives in `uworxltd/CodeMemory`). Kept `ci.yml` (builds/tests solution) and `docker.yml` (host image).
- [x] **Local dev config:** `.mcp.json` / `opencode.json` now point to `E:/uworxltd/CodeMemory/src/CodeMemory.Mcp/CodeMemory.Mcp.csproj` (core repo).
- [ ] **Docs:** refresh `README.md`, `ARCHITECTURE.md`, `GETTING-STARTED.md`, `CONTAINER-README.md` to describe this repo as the AspNet/host product that depends on CodeMemory core. Add a clear pointer/link to the new core repo for library/MCP/npm usage. Fix known drift (stale `CodeMemory.Storage` project mention, workflow naming mismatch) while touching docs.
- [ ] **AGENTS.md:** remove/adjust instructions that assume core/MCP source lives here (e.g. local MCP server path, core-only SQL-parser notes) or re-scope them to host work; keep host-relevant guidance.

## Build & verify (this repo)

- [x] `dotnet restore` / `dotnet build` for the host solution (core resolves via NuGet) — **passes** (0 errors, warnings incl. NU1608 ModelContextProtocol version constraint).
- [x] `dotnet test` for remaining host tests (with `CodeMemory 0.8.2` pin): **PASS** — `488 passed, 0 failed` (`Category!=Integration`).
- [ ] AspNet host runs (`dotnet run --project src/CodeMemory.AspNet`); dashboard and MCP endpoint behave as before.
- [ ] Docker compose build/start still works (if applicable to the change).
- [ ] No dead references to removed paths (`src/CodeMemory/`, `src/CodeMemory.Mcp/`, `packages/code-memory/`) remain in sln/csproj/CI/docker/docs/scripts.

## Release / communication

- [ ] Publish a host release that documents the split and the minimum core package version.
- [ ] Add a prominent note in README pointing to the new core repo for `CodeMemory` library / MCP / npm.
- [ ] Close/update tracking issues referencing the split.

## Rollback / safety

- Do SPLIT-2 on a branch/PR; keep the last pre-split commit/tag easy to reference.
- If the core package is not yet published, pause here (do not merge a broken host build). The safe gating condition is: "host solution restores and builds against the chosen core version."




