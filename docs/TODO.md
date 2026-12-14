# Plan: #146 — Call edges resolve by unqualified method name across the repo

## Problem

GitHub issue #146 (`khurram-uworx/CodeMemory`, bug): `RelationshipRecord` `Calls` edges are matched on the bare method name, not the resolved receiver. When a receiver exists but its type cannot be resolved (external/unindexed type, e.g. Apache POI `Sheet.createRow()`), extraction drops receiver information and falls back to bare-name global resolution. If exactly one same-named method exists in the index, it binds to that arbitrary definition.

Repro (from issue, Java / tree-sitter, v0.7.0+580c16b): `MonthlyExcelReportExporter.write*Row` calls POI `Sheet.createRow()` but stored Calls edges point to `ExcelUploadServiceTest.createRow` (a private test helper) because `Sheet` is not indexed, so `resolveReceiverType` returns null and bare-name resolution finds the single `createRow` candidate. Stored edges are not duplicated (GROUP BY count = 1); the symptom is many distinct sources collapsed onto one wrong target. `find_related_code` also does not group (minor presentation note, out of scope).

Expected (issue): a Calls edge points at the resolved method (or in-scope method). If the receiver cannot be resolved, omit the edge or mark it unresolved. Do not bind every same-named method in the index to one arbitrary definition.

## Grounding / evidence (code-memory MCP + source)

- Ping: `indexingCompleted=true`, `fileWatcherActive=true`, `version=0.7.0+580c16b660068eaa50a9fa3629e3d41b10d6ce45`, `relationshipCount=4445`.
- This repo index: `Calls=3470, References=933, Implements=23, Inherits=19`; common-name methods exist (`Dispose()` x13, `ToolAppearsInDiscovery()` x8).
- `src/CodeMemory/Indexing/Extraction/TreeSitterRelationshipExtractor.cs`
  - `processCall` (704-738) / `processMethodInvocation` (740-760): compute `receiverType = receiverNode == default ? null : resolveReceiverType(receiverNode, ctx)` then `resolveSymbol(methodName, ctx, receiverTypeFullName: receiverType)`. No distinction between "no receiver" and "receiver present but unresolved".
  - `resolveReceiverType` (201+): resolves identifier receivers via visible declarations (params/locals/fields) then type-symbol lookup; recurses member/field access; returns null for `this`/`super`/unnamed/unresolvable types (doc: "caller then falls back to the general resolution pipeline").
  - `resolveSymbol` (58-113): conservative (FQN/import/typed-receiver/same-file/same-package/wildcard, `preferFamily` returns null on ambiguous multi-family). BUT returns a single candidate immediately (`candidates.Count == 1`) and falls back to bare-name when `receiverTypeFullName` is null — this is the #146 binding.
  - `preferFamily` (154+): null when ambiguous across different declaring types; first when single family (overload tradeoff).
- `src/CodeMemory/Indexing/Extraction/RoslynRelationshipExtractor.cs`
  - Invocation handling (130-150): extracts only method name (identifier or member-access name) and resolves with `findSymbolByName` — **no receiver consideration**.
  - `findSymbolByName` (36-64): returns `First()` on any name/fullname/prefix match with no ambiguity guard (arbitrary).
- Existing tree-sitter tests already pin the intended "resolved receiver but member not in index => skip" case:
  - `ExtractRelationships_JavaReceiverType_ResolvesDeclaredTypeMember` (skips `missing()`; resolves `ping()` by declared receiver type)
  - `ExtractRelationships_JavaReceiverType_ImplicitEnumMethodSkipsEdge` (skips implicit enum `name()`, keeps real `getMessage()`)
  - `ExtractRelationships_CrossLanguageNameCollision_SkipsCallsEdge` shows unresolved-receiver fallback currently happens (passes only because cross-language candidates are filtered).

## Blast radius

- **Code (changed):** `src/CodeMemory/Indexing/Extraction/TreeSitterRelationshipExtractor.cs` (call resolution), `src/CodeMemory/Indexing/Extraction/RoslynRelationshipExtractor.cs` (call resolution / ambiguity guard).
- **Tests (changed/added):** `tests/CodeMemory.Tests/Indexing/Extraction/TreeSitterRelationshipExtractorTests.cs`, `tests/CodeMemory.Tests/Indexing/Extraction/RoslynRelationshipExtractorTests.cs`.
- **Callers of changed behavior:** extraction runs during indexing (`IndexingEngine` -> `IRelationshipExtractor` impls); stored `RelationshipRecord` rows; downstream MCP tools (`find_related_code`, `trace_dependency`, `impact_analysis`, `sql_query` over relationships). No public API signature change, no storage schema change.
- **Risk:** false negatives (missed call edges) where receiver type is genuinely unresolvable. This is the tradeoff the issue explicitly requests ("omit the edge..."). Must NOT regress: plain calls (`foo()`), `this/self/base.foo()` same-class calls, typed-receiver resolved calls, static calls on in-index types, existing Roslyn fixture tests.
- **Out of scope:** `find_related_code` grouping/duplicate display (issue minor note), SemanticModel pass (#22), `sql_query` unaliased column naming (issue minor note).

## Proposed changes

1. **TreeSitter (primary, fixes reported case)**
   - In `processCall` and `processMethodInvocation`: distinguish "no receiver" vs "receiver present".
     - no receiver (`receiverNode == default` / no object field): keep current bare-name resolution.
     - receiver present: `receiverType = resolveReceiverType(receiverNode, ctx)`; if `receiverType == null` => **skip** (do not fall back to bare-name). If resolved => resolve with `receiverTypeFullName`.
   - In `resolveReceiverType`: handle `this` / `self` / `base` identifier receivers by returning the enclosing type FullName (so `this.foo()` / `self.foo()` still resolves). `super` remains unresolved (conservative skip; false negative preferred over false binding per issue). Static call on an in-index type already works because unresolved-variable path falls through to type-symbol lookup.
   - Sketch:
     ```csharp
     // processCall / processMethodInvocation
     Symbol? target;
     if (receiverNode == default)
         target = resolveSymbol(methodName, ctx);
     else
     {
         var receiverType = resolveReceiverType(receiverNode, ctx);
         if (receiverType == null) return; // receiver present but unresolved -> omit edge
         target = resolveSymbol(methodName, ctx, receiverTypeFullName: receiverType);
     }
     ```

2. **Roslyn (harden same class of bug, minimal/safe)**
   - Add ambiguity guard to `findSymbolByName`: when multiple candidates match by name (not a single overload family), prefer same-file candidates; if still ambiguous, return null instead of `First()`. (Aligns with TreeSitter's `preferFamily` intent.)
   - For member-access invocations (`MemberAccessExpressionSyntax`) whose receiver is not `this`/`base`: do not bind by bare global name when ambiguous; prefer a uniquely-resolvable/same-file candidate, else skip. (Keeps existing fixture cases like `obj.BaseMethod()` where `BaseMethod` is unique; may drop truly ambiguous ones — which is correct.) Avoid building full Roslyn type resolution in this change.
   - Keep plain-identifier calls (`Foo()`) resolving as before except ambiguity guard.

3. **Tests (regressions first where practical)**
   - TreeSitter: `ExtractRelationships_JavaMethodInvocation_UnresolvedReceiverType_SkipsCallEdge` — the exact #146 shape: indexed `createRow()` helper + consumer calling `sheet.createRow()` where `Sheet` is not indexed => no Calls edge to helper; also assert no Calls at all (or none to wrong target). Cover `method_invocation` (Java) path.
   - TreeSitter: same shape for `call_expression`/member-access path (TS/JS/Python style) to guard `processCall`.
   - TreeSitter: `this.createRow()` / `self` still resolves to enclosing type (no regression) — add only if we implement enclosing-type resolution.
   - Roslyn: ambiguous same-name method across different types with member access on unresolved receiver does NOT bind to arbitrary target; unique-name member access still resolves (existing fixture stays green).

4. **Check-in requested command file**
   - Commit `.opencode/command/execute-plan.md` (user-requested) as its own logical unit.

## Verification

- Ask before running `dotnet test` (long-running).
- `dotnet build -c Release` (verify compile).
- Targeted: `dotnet test --solution CodeMemory.sln -c Release --filter "FullyQualifiedName~TreeSitterRelationshipExtractorTests|FullyQualifiedName~RoslynRelationshipExtractorTests"`
- Broader regression: `dotnet test --solution CodeMemory.sln -c Release` (confirm no unrelated breaks).
- Manual sanity (optional): re-index a small fixture / inspect via SQL that an unresolved-receiver call produces no Calls row.

## Planned commits

1. `docs: plan #146 call-edge receiver resolution in TODO.md`
2. `test: reproduce #146 unresolved-receiver call binding` (red/guard tests)
3. `fix: skip unresolved-receiver call edges in tree-sitter extractor` (+ this/base/self handling)
4. `fix: harden roslyn call resolution ambiguity` (if needed after tests)
5. `chore: add execute-plan opencode command` (user-requested check-in of `.opencode/command/execute-plan.md`) — may land earlier as its own unit
6. `docs: remove TODO.md — plan executed` (only after G2 reviews clear)

(Commit order may adjust; each remains one logical change. The command-file check-in is independent.)

## GitHub issues log

- [ ] #146 — call edges resolve by unqualified method name across the repo (this plan)

## Notes / decisions to confirm during G1

- `this`/`self`/`base` receiver handling: plan resolves them to enclosing type to avoid regression; `super` treated as unresolved (skip). Confirm no existing indexed languages rely on `super` resolution in a way this would harm (tree-sitter currently returns null for super too).
- Roslyn scope: full receiver-type resolution is out of scope; we add ambiguity guard + conservative member-access behavior. This fixes the same class for unambiguous-wrong-binding but not all Roslyn cases; acceptable given reported repro is tree-sitter/Java.
- No storage schema / public API change; behavior becomes stricter (fewer false-positive Calls edges).

*Reminder: as each task executes, if deferred work or a concern is found outside this plan, create a GitHub issue immediately (`gh issue create --repo khurram-uworx/CodeMemory`) and record its number in the log — don't rely on memory or wait until the end of the plan.*
