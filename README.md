# CodeMemory

> **This repo is the CodeMemory ASP.NET host/product** (dashboard, multi-repo, EF/pgvector/sqlserver, Aspire). The core library, stdio MCP server, and npm package now live in [uworxltd/CodeMemory](https://github.com/uworxltd/CodeMemory) (consumed here as NuGet CodeMemory).


> Local-first repository intelligence engine exposed via the Model Context Protocol (MCP).
> Build a persistent semantic memory layer over any codebase.

CodeMemory transforms repositories into queryable intelligence - extracting symbols, relationships, and semantic understanding - and exposing it through MCP tools designed for AI coding agents.

What's new in 0.8.0:
- **Simple symbol-name lookups** - symbols now expose `SimpleName` (bare identifier) in the symbol model, extractors, `sql_query`, and AspNet `DESCRIBE` schema, so agents can filter by short name (e.g. `SimpleName = 'ValidateOrder'`) without matching signature-qualified `Name` (#152, #154)
- **Self-healing npm MCP bootstrap** - the npm launcher hands off to the real MCP binary in the same session after a cold-start download (no client restart) and README examples default to `@uworx/code-memory@latest` (#145, #153)

What's new in 0.7.1:
- **Kotlin language indexing support** - symbol extraction and indexing for Kotlin source files (#147)
- **More accurate call graphs** - skip unresolved-receiver call edges to avoid false call links (#146)
- **Faster MCP cold start** - avoid postinstall binary download blocking MCP startup, with version pinning and cold-start guidance (#145, #150)
- **Dependency & container refresh** - NuGet/runtime dependency upgrades and Dockerfile/docker-compose updates (#148)

What's new in 0.7:
- **SQL JOINs at index scale** - INNER/LEFT/RIGHT/FULL OUTER equi-joins run on a hash fast path; oversized non-equi joins fail fast with a diagnostic instead of hanging
- **Schema-first SQL diagnostics** - `sql_query` validates columns before executing, so unknown identifiers fail fast with the available columns and correction hints
- **Sharper symbol & relationship resolution** - qualified package/namespace names (Java/TS), receiver-type resolution, signature-insensitive lookups with suggestions
- **MCP tool diagnostics** - typed `find_related_code` results, explicit not-found messages for trace/impact, and a `codeOnly` filter for semantic search
- **Git-compliant ignore handling** - nested `.gitignore` files honored at any depth with git-ordered semantics; `rescan_repository` accepts one-shot `excludePatterns`

What's new in 0.6:
- **OpenTelemetry metrics & monitoring** — Prometheus scraping, Grafana dashboards, Aspire Dashboard, Docker Compose monitoring stack
- **Repository Dashboard** — `RepoMetrics.cshtml` page with runtime metrics, code-analysis metrics (symbol counts, complexity, coupling)
- **Zero-infrastructure local metrics** — runtime metrics on the dashboard without Prometheus (via `LocalMetricsCollector` + `InMemoryMetricsStore`)
- **MCP init tool** — `--init` flag creates `.codememory.json` with defaults and adds to `.gitignore`
- **MCP Prompts & Resources** — guided workflows and structured data endpoints for agents
- **Container deployment** — Docker Compose with pgvector, Prometheus, Grafana; GitHub Container Registry publishing
- **SQL engine enhancements** — UNION/INTERSECT/EXCEPT, better JOIN support, composite key handling
- **Error handling & pagination** — proper MCP tool error patterns, truncation support across tools

What's coming next: [Roadmap](https://github.com/khurram-uworx/CodeMemory/issues/21)

## When to Use

For AI coding agents that need deep, persistent understanding of a codebase. Not a fit for human-focused search tools, CLI utilities, or standalone chat interfaces.

## Core Idea

```
User asks: "How does authentication work here?"
CodeMemory returns: structured, multi-file reasoning across symbols, dependencies, and semantics.
```

Instead of searching code, CodeMemory enables **understanding codebases**.

## Capabilities

- **Semantic code understanding** — query code in natural language, get symbol-aware results across files
- **Dependency & impact analysis** — trace what depends on what, upstream and downstream; analyze change impact before editing
- **SQL query engine over code** — SELECT, WHERE, GROUP BY, aggregates, CTEs, derived tables, even vector search via `ORDER BY Similarity DESC`
- **Git & architecture intelligence** — hotspots, symbol history, component clusters, architecture overviews
- **Edit context** — grab source code, dependencies, and tests for any symbol in one shot

All tools return structured JSON. No freeform prompts, no chat.

## Core packages (from `uworxltd/CodeMemory`)

- [![Npm](https://badgen.net/npm/v/@uworx/code-memory)](https://npmjs.com/package/@uworx/code-memory)
- [![NuGet](https://img.shields.io/nuget/v/CodeMemory)](https://www.nuget.org/packages/CodeMemory)

## Quick Start

### STDIO MCP

Define the MCP tool in your agent's configuration (core server from [`uworxltd/CodeMemory`](https://github.com/uworxltd/CodeMemory)):

```json
  "CodeMemory": {
    "type": "stdio",
    "command": "npx",
    "args": ["-y", "@uworx/code-memory"]
  }
```

> Or run from the core repo source: `dotnet run --project E:/uworxltd/CodeMemory/src/CodeMemory.Mcp/CodeMemory.Mcp.csproj`
>
> See the [core package docs](https://github.com/uworxltd/CodeMemory/tree/main/packages/code-memory) for multi-repo configuration and all available options.

### ASP.NET host

Streamable HTTP MCP host with a Repository Dashboard, dynamic repo management, and multi-provider storage.

```bash
dotnet run --project src/CodeMemory.AspNet
```

Features:

- **Repository Dashboard** — Razor Pages UI at `http://localhost:4792/` for managing repos (add by local path or GitHub URL), live SSE status updates, per-repo component browser with classification, and code metrics (symbol distributions, method complexity, coupling analysis)
- **Multi-provider storage** — `"inmemory"`, `"sqlite"`, `"pgvector"`, `"sqlserver"` in `appsettings.json:Storage:Provider`
- **Embedding backends** — `"ngram"` (default, offline), `"onnx"` (bge-micro-v2 via ONNX Runtime), `"ollama"` (Ollama server) in `appsettings.json:Embedding:Provider`
- **Scheduled re-indexing** — cron-based periodic rebuild via `RebuildIndex:Cron`
- **Metrics & Observability** — OpenTelemetry metrics, Prometheus scraping, Grafana dashboards, Aspire Dashboard
- **Docker deployment** — `docker-compose.yml` with PostgreSQL (pgvector), Prometheus, Grafana, Aspire Dashboard

> The [`CodeMemory.AspNet.Extensions`](src/CodeMemory.AspNet.Extensions/) project contains BERT/ONNX and Ollama embedding generators — available for review although not yet wired into the host pipeline.

Each repo gets its own MCP endpoint at `http://localhost:4792/api/mcp/{repoName}`.

> **For agents:** Indexing is non-blocking. Poll the `ping` tool until `indexingCompleted` is `true` before calling other tools, or results will be empty/partial.

## Requirements

- .NET 11 SDK or newer

## Learn More

- [GETTING-STARTED](GETTING-STARTED.md) — install, configure, and query your first repo
- [ARCHITECTURE](ARCHITECTURE.md) — system architecture, data flow, dependency layering, storage providers
- [AspNet Host README](src/CodeMemory.AspNet/README.md) — Repository Portal UI, multi-repo architecture, Metrics & Components pages

Blog Posts

- [Transform Repositories into Queryable Intelligence](https://khurram-uworx.github.io/2026/05/20/CodeMemory.html)
- [From Files to Structured Intelligence](https://khurram-uworx.github.io/2026/05/23/CodeMemory2.html)
- [SQL, Extensibility, and the Democratization of Infrastructure](https://khurram-uworx.github.io/2026/05/29/CodeMemory3.html)

## License

MIT
