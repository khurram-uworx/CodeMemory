# SPLIT-1 — Copy core slice into the new company repo

Status: complete (copied/reviewed/checked in).

- Target repo: `uworxltd/CodeMemory` (https://github.com/uworxltd/CodeMemory), local `E:\uworxltd\CodeMemory`
- Handoff commit: `f7dfc635451599d95f73a70e89770dc92392dd68` (short `f7dfc63`)
- Source baseline: `khurram-uworx/CodeMemory` @ `0c0ea31`
Run this in a session pointed at the **new core repo** (with this repo available as the source to copy from).
Parent plan: `docs/plan/SPLIT.md`.

## Pre-reqs (manual, by owner)

- [x] Company/foundation repo created: `uworxltd/CodeMemory` (https://github.com/uworxltd/CodeMemory), checked out to `E:\uworxltd\CodeMemory`.
- [ ] Decisions confirmed: keep/rename package IDs + npm scope + branding; copy-only vs history-preserving extraction. (Default being applied for this copy pass: keep IDs/names/scope/`uWorx` metadata, update repo URLs to `uworxltd/CodeMemory`, copy-only.)
- [x] Source repo available: `E:\khurram-uworx\CodeMemory` (baseline commit to record at handoff).

## Goal

Create a reviewed, buildable, releasable core repo containing the MCP + core library + npm package, with no ASP.NET host code.

## Source -> destination copy list

Copy these from `E:\khurram-uworx\CodeMemory` (source) into the new repo root (adjust paths as needed):

### Code (required)

- `src/CodeMemory/` (entire directory) — core library.
- `src/CodeMemory.Mcp/` (entire directory) — stdio MCP host.
- `packages/code-memory/` (entire directory) — npm launcher (`bin/`, `download-binary.js`, `check-update.js`, `package.json`, `README.md`).

### Tests (required, but split/clean up)

- Core/MCP-relevant parts of `tests/CodeMemory.Tests/` -> new `tests/CodeMemory.Tests/` (or renamed). **Do not** carry the ASP.NET host test dependency or the source-link hack:
  - Remove `<ProjectReference ... CodeMemory.AspNet.csproj>` from the core test project.
  - Remove `<Compile Include=..\..\src\CodeMemory.Mcp\... Link=Includes\...>` source-links; instead reference `CodeMemory.Mcp` (and rely on `InternalsVisibleTo`) or move tests to target the right assembly.
  - Keep/bring only fixtures/helpers/tests that exercise `CodeMemory` + `CodeMemory.Mcp` (indexing, parsing, storage, graph/query, SQL/MCP tool behavior). Leave AspNet/dashboard/EF/pgvector tests behind for Repo B.
- `tests/CodeMemory.Probes/` — include only if probes are core/MCP-relevant; otherwise leave in Repo B. (Confirm during review.)

### Build / repo scaffolding (required)

- `.editorconfig`, `.gitattributes`, `.gitignore` (trim to core scope).
- `AGENTS.md` (trim to core/MCP scope; remove AspNet-only guidance that no longer applies).
- New solution file for core (e.g. `CodeMemory.slnx`) containing: `src/CodeMemory`, `src/CodeMemory.Mcp`, core tests (and probes if kept). Do NOT include AspNet/AppHost/ServiceDefaults/Extensions.
- `.github/workflows/ci.yml` — scoped to core build/test/pack.
- `.github/workflows/cd.yml` (release) — scoped to core: build MCP binary matrix, attach release assets, (optionally) pack/publish NuGet + dotnet tool. Keep version/tag contract (`vX.Y.Z`).
- `RELEASING.md` — updated for the new repo/release origin.

### Docs (required, scoped)

- `README.md` — core+MCP+npm focused (remove AspNet host/dashboard/docker-as-product sections; keep library/MCP quick start).
- `ARCHITECTURE.md` — core/MCP focused (remove AspNet/AppHost/ServiceDefaults/Extensions sections or clearly mark out-of-scope). Fix known drift while here (e.g. `CodeMemory.Storage` listed as a project but not present as `src/CodeMemory.Storage`).
- `GETTING-STARTED.md` — core/MCP focused.
- `docs/TASKS-TEMPLATE.md` and core-relevant `docs/adr/*` (review which ADRs are library-level vs host-level; carry library-level ones).

### Explicitly DO NOT copy

- `src/CodeMemory.AspNet/`, `src/CodeMemory.AspNet.Extensions/`, `src/CodeMemory.ServiceDefaults/`, `src/CodeMemory.AppHost/`
- `docker-compose.yml`, `monitoring/`, `CONTAINER-README.md`, `download-models.ps1` (unless a core use is confirmed), `.dockerignore`
- AspNet-only workflows/assets, dashboard/UI code, EF/pgvector/sqlserver host wiring.
- `bin/`, `obj/`, `.vs/`, `.codememory/`, `.memori/`, `.delta/` and other generated/local state.

## Rewire after copy (in the new repo)

- [ ] **Solution/project refs:** new `.slnx` references only core projects; `CodeMemory.Mcp` -> `CodeMemory` ProjectReference remains valid.
- [ ] **Package metadata:** update `RepositoryUrl` / `PackageProjectUrl` / authors/company/copyright in `src/CodeMemory/CodeMemory.csproj` and `src/CodeMemory.Mcp/CodeMemory.Mcp.csproj` to the new org/repo (and apply rename decisions).
- [ ] **npm package:** update `packages/code-memory/package.json` (`name`/scope if renamed, `repository`, `bugs`, `homepage`, author/license metadata). Update `packages/code-memory/download-binary.js` `REPO` constant to `<COMPANY_ORG>/<CORE_REPO>` so it downloads from the new release origin. Confirm `RID_MAP` / asset names match `cd.yml` output.
- [ ] **CI/release:** `cd.yml` builds `src/CodeMemory.Mcp` for the RID matrix, zips as `code-memory-{rid}.zip`, publishes GitHub Release on `v*` tag; confirm asset names match the npm downloader. `ci.yml` builds/tests/packs core.
- [ ] **Docs:** README/GETTING-STARTED/ARCHITECTURE/RELEASING point to the new repo, new package names, and new install commands. Remove this-repo-specific paths that no longer exist.
- [ ] **AGENTS.md / opencode config:** keep only guidance valid for the core repo; update MCP/tooling references (e.g. `.mcp.json` / `opencode.json`) to point at the local core project.
- [ ] **License/governance:** confirm LICENSE (MIT), add CONTRIBUTING/SECURITY/CODEOWNERS as required by the destination org.

## Build & verify (in the new repo)

- [ ] `dotnet restore` / `dotnet build` for the core solution.
- [ ] `dotnet test` for core/MCP tests (no AspNet dependencies).
- [ ] `dotnet pack` for `CodeMemory` and `CodeMemory.Mcp` produces expected packages.
- [ ] `node --check packages/code-memory/bin/code-memory.js` / basic npm pack sanity.
- [ ] Local smoke: `dotnet run --project src/CodeMemory.Mcp/CodeMemory.Mcp.csproj -- --help` (or stdio ping flow) works.
- [ ] Release dry run: confirm `cd.yml` asset naming == npm `getZipName/getDownloadUrl` expectations.

## Commit / handoff

- [ ] Review the copied tree (no secrets, no `bin/obj`, no host code).
- [ ] Commit in the new repo with a clear message (body via `--body-file` / `git commit -F` per agent rules).
- [ ] Record the new repo URL + baseline commit SHA back in `docs/plan/SPLIT.md` (this repo).
- [ ] Proceed to **SPLIT-2** in this repo only after the core package/release is available (or at least the new repo is green and the version to consume is decided).

## Notes / options

- **History-preserving alternative (optional):** instead of copy, use `git filter-repo` / `git subtree split` to keep blame/history, then do the rewiring commits on top. Pick this only if history continuity matters more than a clean import.
- **Versioning:** prefer an explicit first coordinated release (e.g. bump to next semver) so Repo B can switch to a real NuGet version.

