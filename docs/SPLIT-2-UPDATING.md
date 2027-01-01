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

- [ ] `src/CodeMemory/` (core library) — remove from this repo.
- [ ] `src/CodeMemory.Mcp/` (stdio MCP host) — remove from this repo.
- [ ] `packages/code-memory/` (npm launcher) — remove from this repo.
- [ ] Core-only docs/workflows that were fully moved (confirm against SPLIT-1): e.g. core-only sections trimmed from README/ARCHITECTURE/GETTING-STARTED; remove/relocate `RELEASING.md` content that belongs to core releases. Keep host-facing docs here.
- [ ] Core-only CI/release responsibilities from `.github/workflows/cd.yml` (MCP binary matrix / npm publish) — remove or repurpose; keep host/docker workflows as appropriate (`docker.yml`, host CI).
- [ ] Core-only tests that moved. For the mixed `tests/CodeMemory.Tests` project: remove `Compile Include` source-links to `..\..\src\CodeMemory.Mcp\...` and remove tests that only target core/MCP internals moved out; keep/reshape tests that cover AspNet host behavior.

## Rewire this repo

- [ ] **Solution (`CodeMemory.slnx`):** remove `src/CodeMemory/CodeMemory.csproj` and `src/CodeMemory.Mcp/CodeMemory.Mcp.csproj` entries (and any moved test/probe entries). Keep AspNet, AspNet.Extensions, ServiceDefaults, AppHost, and host tests.
- [ ] **Project references -> PackageReference:** in `src/CodeMemory.AspNet/CodeMemory.AspNet.csproj` and `src/CodeMemory.AspNet.Extensions/CodeMemory.AspNet.Extensions.csproj` (and any remaining test project that needs core types), replace `ProjectReference` to `..\CodeMemory\CodeMemory.csproj` with `PackageReference Include="CodeMemory" Version="<X.Y.Z>"` (the released core version). Keep `ServiceDefaults`/other in-repo refs as-is.
- [ ] **Tests:** `tests/CodeMemory.Tests/CodeMemory.Tests.csproj` should reference AspNet (and the core NuGet package) but must not source-link files from a removed `src/CodeMemory.Mcp` path. Re-home or delete tests that depended on MCP-only internals; ensure host tests cover AspNet behavior.
- [ ] **Docker / runtime:** confirm Dockerfile/docker-compose build contexts no longer copy removed `src/CodeMemory` / `src/CodeMemory.Mcp` paths except as needed; they should restore the core NuGet package.
- [ ] **CI:** update `.github/workflows/ci.yml` to build/test the host solution. Update/retire `cd.yml` so it no longer publishes core MCP binaries/npm (that moves to core repo). Keep `docker.yml` aligned with the host.
- [ ] **Local dev config:** update `.mcp.json` / `opencode.json` if they point at `src/CodeMemory.Mcp/CodeMemory.Mcp.csproj` in this repo; point to the installed/published tool or to the core repo path as appropriate for host development.
- [ ] **Docs:** refresh `README.md`, `ARCHITECTURE.md`, `GETTING-STARTED.md`, `CONTAINER-README.md` to describe this repo as the AspNet/host product that depends on CodeMemory core. Add a clear pointer/link to the new core repo for library/MCP/npm usage. Fix known drift (stale `CodeMemory.Storage` project mention, workflow naming mismatch) while touching docs.
- [ ] **AGENTS.md:** remove/adjust instructions that assume core/MCP source lives here (e.g. local MCP server path, core-only SQL-parser notes) or re-scope them to host work; keep host-relevant guidance.

## Build & verify (this repo)

- [ ] `dotnet restore` / `dotnet build` for the host solution (core resolves via NuGet).
- [ ] `dotnet test` for remaining host tests.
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

