# TODO — Issue #152: `sql_query` exact `SymbolRecord.Name` silently misses signature-qualified methods

## Problem

`sql_query` filters on `SymbolRecord.Name` silently return zero rows for methods/constructors when the caller uses the bare identifier (e.g. `WHERE Name = 'ValidateOrder'`). For most member symbols, `Name` stores the full signature (`ValidateOrder<T>(T item, int retries)`) while type names are bare (`OrderValidator`). The query succeeds with `rowCount: 0` and no diagnostic, so callers wrongly conclude the symbol/edges don't exist. (GitHub #152)

Confirmed live (code-memory MCP, this repo index): `Name LIKE 'findDeclaredTypeName%'` returns signature-qualified rows; `Name = 'findDeclaredTypeName'` returns `success:true,rowCount:0`.

## Decision (G1 input, recorded)

- **Primary fix: Option 1** — add a `SimpleName` column (bare identifier) to `SymbolRecord`/`Symbol`, keep `Name` as the existing signature-qualified display value. Additive, non-breaking.
- **Guardrail: Option 3 (lightweight)** — when an exact `Name` equality/IN lookup on `SymbolRecord` returns 0 rows but a `SimpleName`/prefix match exists, attach a non-fatal warning hinting at `SimpleName` / `Name LIKE 'X%'`.
- **Rejected as primary:** Option 2 (rename `Name` semantics to simple identifier) — breaking semantic/data change for limited gain; `FullName` would remain signature-qualified.

`SimpleName` semantics (pinned): the bare identifier only, for all kinds — no generic type parameters, no parameter list. Examples: method `ValidateOrder<T>(T item, int retries)` -> `ValidateOrder`; generic type `List<T>` (currently `Name` includes type params in Roslyn) -> `List`; ctor -> type/ctor identifier; property/field/event/enum -> identifier (same as today).

## Grounding (G1)

- **Codebase (code-memory MCP):** `SymbolRecord` model (`src/CodeMemory/Storage/Models.cs:26-48`, only `Name`/`FullName`); Roslyn extractor sets method/ctor `Name` to signature via `buildMethodName` (`src/CodeMemory/Indexing/Extraction/RoslynSymbolExtractor.cs:80-119,260-283`) and type `Name` to identifier+type params (`25-45`); TreeSitter rewrites method-like leaf to signature (`src/CodeMemory/Indexing/Extraction/TreeSitterSymbolExtractor.cs:44-52,84-122,609-629`); indexing maps `Name=s.Name, FullName=s.FullName` (`src/CodeMemory/Services/IndexingEngine.cs:30-45`); `sql_query` compares literally / no normalization (`src/CodeMemory.Mcp/SqlQuery/SqlQueryService.cs`); schema/describe exposes `Name` as plain string (`src/CodeMemory.Mcp/SqlQuery/TableSchemaProvider.cs`, `src/CodeMemory.Mcp/Tools/SqlQueryTool.cs`). Symbol-path resolution uses `FullName` (`IStorageService.GetSymbolByFullNameAsync`), not `Name`.
- **Data shape (this index):** 2319/2407 `Method` names contain `(`; type/property/field names do not.
- **Microsoft Learn (MEVD / VectorData):** record models are attribute-based (`[VectorStoreData]`/`[VectorStoreKey]`/`[VectorStoreVector]`); adding a new `[VectorStoreData]` property is additive to the model. The in-memory vector store used by the MCP host is rebuilt by reindexing (IndexingEngine clears & rebuilds), so no storage migration is required for this repo's default path — a rescan/reindex repopulates the new field. (Refs: "Define your data model", VectorStoreDataAttribute/VectorStoreDataProperty API docs.)

## Blast radius

- **Model/storage (additive):** `SymbolRecord` gains `SimpleName` (new `[VectorStoreData]` string, nullable/default-safe for old records); `Symbol` extraction record gains `SimpleName`.
- **Extraction (both paths):** `RoslynSymbolExtractor` and `TreeSitterSymbolExtractor` must emit `SimpleName` (bare identifier). Roslyn: method/ctor use identifier; types use `Identifier.Text` (not the `<TParams>`-suffixed `name`); others already identifier. TreeSitter: capture original `nameNode.Text` before `buildFullName` rewrites method-like names to signature.
- **Indexing:** `IndexingEngine.mapToSymbolRecord` copies `SimpleName`.
- **Query/schema surface:** `TableSchemaProvider` auto-surfaces properties via reflection (no hardcoded list) — `SimpleName` will appear in DESCRIBE; `SqlQueryTool` description/examples updated to mention `SimpleName` for exact method-name filters. Lightweight warning (Option 3) in SQL execution path (service or tool) — scoped to SymbolRecord Name-exact-miss case.
- **No change to:** symbol-path resolution (`FullName`-based), relationship extraction/matching, `Name`/`FullName` semantics, non-SymbolRecord tables.
- **Risk:** low-medium. Additive field; main risk is extractor inconsistency (SimpleName not truly bare) or missing mapping in one extractor. Mitigated by tests over both extractors + a sql_query integration test reproducing #152.

## Proposed changes

1. **`src/CodeMemory/Storage/Models.cs`** — add `SimpleName` to `SymbolRecord`:
   - `[VectorStoreData] public string SimpleName { get; set; } = string.Empty;` (placed near `Name`).

2. **`src/CodeMemory/Indexing/Extraction/Interfaces.cs`** — add `SimpleName` to `Symbol` record (positional param with default `""` or explicit) so existing construction sites remain source-compatible where possible; prefer explicit named arg at call sites.

3. **`src/CodeMemory/Indexing/Extraction/RoslynSymbolExtractor.cs`** — emit `SimpleName`:
   - types: `simpleName = typeDecl.Identifier.Text`; `name` remains identifier+typeparams (current behavior) for display.
   - methods: `simpleName = methodDecl.Identifier.Text` (and for ctor `ctorDecl.Identifier.Text`); `name` remains signature from `buildMethodName`.
   - properties/fields/events/enum: `simpleName` = identifier (same as name).
   - pass `SimpleName` into `new Symbol(...)`.

4. **`src/CodeMemory/Indexing/Extraction/TreeSitterSymbolExtractor.cs`** — emit `SimpleName`:
   - capture `simpleName = nameNode.Text` (original identifier) before `buildFullName` mutates/qualifies method-like names.
   - pass `SimpleName` into `new Symbol(...)`.

5. **`src/CodeMemory/Services/IndexingEngine.cs`** — map `SimpleName = s.SimpleName` in `mapToSymbolRecord`.

6. **`src/CodeMemory.Mcp/Tools/SqlQueryTool.cs`** — document `SimpleName` in schema/behavior/examples (e.g. "For methods/ctors `Name` is signature-qualified; use `SimpleName` for exact identifier matches" and an example `WHERE SimpleName = 'ValidateOrder'`).

7. **Option 3 diagnostic (lightweight):** when a SymbolRecord query succeeds with `rowCount == 0` and the query contains an exact `Name = 'X'` (or `IN` list) for a bare identifier (no `(`), probe for `SimpleName == X` (or prefix `Name LIKE 'X(%'/'X<%'`) and, if found, return a `warning` suggesting `SimpleName` / `LIKE`. Implement in the least-invasive layer (SqlQueryService result or tool post-check) without changing success/row semantics.

8. **Tests** (NUnit, extend existing suites):
   - Roslyn extractor: method has signature `Name` and bare `SimpleName`; generic method SimpleName is identifier only; generic type SimpleName is identifier only; property/field unchanged.
   - TreeSitter extractor: method/function signature `Name` + bare `SimpleName`.
   - SQL query / integration: reproduce #152 — exact `Name` miss + `SimpleName` exact hit; JOIN on `SimpleName` works; warning present on the bare-Name miss case (if Option 3 implemented).

## Verification

- `dotnet build CodeMemory.slnx` (confirm compiles).
- Targeted tests (ask before running): extractor + sql query tests covering #152.
- `dotnet test CodeMemory.slnx` (ask before running) — confirm no regressions.

## Planned commits

1. `docs: plan #152 simple symbol name in TODO.md`
2. `fix: add SimpleName to symbol model and extractors (#152)` (model + extractors + indexing map + tests)
3. `fix: expose SimpleName in sql_query schema/docs and add name-miss hint (#152)` (tool/describe + diagnostic + tests)
4. `docs: remove TODO.md — plan executed` (only after G2 reviews clear)

(Commits 2/3 may be merged/split by logical unit during execution, but each stays single-purpose.)

## GitHub issues log

- [ ] #152 — sql_query exact SymbolRecord.Name silently misses methods because Name stores the full signature (this plan)

## Notes

- As each task executes, if deferred work/concern is found outside this plan, create a GitHub issue immediately (`gh issue create --repo khurram-uworx/CodeMemory --body-file <file>`) and record it here.
- Do not push / do not open PR without explicit human confirmation (per skill) — but the user has explicitly requested push+PR+test in this session; proceed with those steps when reached.
