# Plan: Add Kotlin language support (`.kt`, `.kts`)

## Problem

CodeMemory indexes C#, TS/JS, Java, Python, Go, Rust, C/C++, HTML, and text files, but not Kotlin. Kotlin projects (`.kt` / `.kts`, common in Gradle/KMP/Android codebases) are currently ignored by detection/parsing/extraction, so symbols/relationships/chunks are never produced.

## Decision / red flag (G1 — requires human confirmation before implementation)

- `TreeSitter.DotNet` 1.3.0 (current, latest on NuGet; local bindings clone `E:\github\tree-sitter-dotnet-bindings` @ v1.3.0) **does not bundle a Kotlin grammar**. It supports custom grammar loading via `new Language(library, function)` (e.g. `tree-sitter-kotlin` / `tree_sitter_kotlin`).
- Proposed v1 contract: **wire Kotlin end-to-end; load grammar via built-in name `"Kotlin"` first, then fall back to a custom native library (`tree-sitter-kotlin` / `tree_sitter_kotlin`) probed from the app base directory / standard load locations.** If no grammar is available, parsing returns `null` with a clear warning (existing behavior) and indexing of other files continues.
- This means Kotlin indexing works when a compatible `tree-sitter-kotlin` native grammar is supplied/available; it is not bundled by this change. (Bundling native binaries for all RIDs or adding a grammar-pack dependency is a larger packaging decision.)
- **Kotlin grammar node names vary by grammar version** (fwcd/tree-sitter-kotlin lineage). The query/kind map must be confirmed against the actual grammar we load (probe-driven). Initial implementation will target the common fwcd node shape and be validated by tests/probe.

**Stop/go:** confirm this contract is acceptable before implementation proceeds.

## Grounding / blast radius (to complete at G1)

- Ground via microsoft-learn MCP: TreeSitter.DotNet usage / .NET file/indexing patterns as needed; confirm no conflicting guidance.
- Navigate via code-memory MCP: confirm all language touchpoints.
- Blast radius (expected):
  - `src/CodeMemory/Indexing/Parsing/LanguageDetector.cs` (enum + extension map) — affects `Detect`, `SupportedExtensions`, all callers.
  - `src/CodeMemory/Indexing/Parsing/TreeSitterParser.cs` — parser map/load path; affects all TS-parsed languages only if made unsafe (must remain safe).
  - `src/CodeMemory/Indexing/Extraction/TreeSitterSymbolExtractor.cs` — adds Kotlin config/query/kind map; existing languages unaffected.
  - `src/CodeMemory/Indexing/Extraction/TreeSitterRelationshipExtractor.cs` — adds Kotlin package/import + node handling; existing languages unaffected.
  - `src/CodeMemory/Indexing/Chunking/SemanticChunker.cs` — adds Kotlin import header prefixes.
  - `src/CodeMemory/Services/IndexingEngine.cs` — adds Kotlin to `parsers`/`extractors` maps.
  - Tests: `LanguageDetectorTests`, `TreeSitterParserTests`, `TreeSitterSymbolExtractorTests`, `TreeSitterRelationshipExtractorTests`, `IndexingEngineProcessFileTests`.
  - Docs: README/ARCHITECTURE language list (if enumerated).
- Downstream risk: low/contained if Kotlin load is lazy+tolerant; main regression risk is breaking existing tree-sitter parsing by eager-loading a missing Kotlin grammar.

## Proposed changes

1. **Language detection**
   - Add `Language.Kotlin`; map `.kt` and `.kts` -> `Kotlin`.

2. **Tree-sitter parser (resilient load)**
   - Add Kotlin resolution that does NOT break type/init when grammar is absent.
   - Try `new Language("Kotlin")`; fallback to custom native library candidates (`tree-sitter-kotlin`, platform-specific filename) + function `tree_sitter_kotlin`.
   - Cache result; on failure log warning and return `null` for Kotlin only.

3. **Symbol extractor**
   - Add `kotlinQuery`, `kotlinKindMap`, config case.
   - Handle common Kotlin node types (probe-confirmed): class/interface/object/enum/companion, function/property/secondary constructor/type alias, package qualification.
   - Extend name/modifier/doc handling only where needed; keep existing languages unchanged.

4. **Relationship extractor**
   - Add Kotlin package/import parsing in `buildContext` (package_header/import_list/import_header), conservative.
   - Handle Kotlin inheritance (`delegation_specifier`/type refs), call/navigation/call_expression, and type annotations where node shape matches.
   - Avoid false constructor-call edges (Kotlin has no `new`).

5. **Chunker / engine wiring**
   - `SemanticChunker`: add Kotlin import header prefixes (`import `, `package `).
   - `IndexingEngine`: add Kotlin to parser/extractor maps.

6. **Tests**
   - Detector/parser/extractor/relationship/engine-process-file tests for Kotlin.
   - Parser/extractor tests that require native grammar use `Assume`/skip when grammar not present.

7. **Docs**
   - Note Kotlin support and grammar prerequisite.

## Verification

- Ask before running tests.
- `dotnet build CodeMemory.slnx -c Release` (or solution build).
- Targeted tests: `LanguageDetectorTests`, `TreeSitterParserTests`, `TreeSitterSymbolExtractorTests`, `TreeSitterRelationshipExtractorTests`, `IndexingEngineProcessFileTests`.
- Broader suite as reasonable after confirmation.
- Manual sanity: `code-memory ping` (do not restart/kill server); confirm no MCP process killed.

## Planned commits

1. `docs: plan Kotlin language support in TODO.md`
2. `feat: add Kotlin language detection and parser wiring` (detector + resilient parser + engine/chunker wiring)
3. `feat: extract Kotlin symbols and relationships` (extractor + relationship + tests)
4. `docs: document Kotlin support and grammar prerequisite` (README/ARCHITECTURE as needed)
5. `docs: remove TODO.md — plan executed` (only after G2 reviews clear)

(Commits may be split/merged to keep one logical change per commit; tests included with the change they verify.)

## GitHub issues log

- (none yet) — create issues immediately on discovery via `gh issue create --repo khurram-uworx/CodeMemory` and record here.

## Reminder

As each task executes, if you find deferred work or a concern, create a GitHub issue immediately (`gh issue create --repo khurram-uworx/CodeMemory`) and record its number in the log — don't rely on memory or wait until the end of the plan, as compaction during execution can lose important items.
