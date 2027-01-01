# CodeMemory Host Architecture — ASP.NET host/product

This repository contains the **CodeMemory ASP.NET host/product**. The core library, stdio MCP server, and npm package live in [`uworxltd/CodeMemory`](https://github.com/uworxltd/CodeMemory) and are consumed here as NuGet package `CodeMemory` (currently pinned to `0.8.2`).

---

## Project Structure

```text
CodeMemory/
├── src/
│   ├── CodeMemory.AspNet/            # ASP.NET Core host (dashboard + MCP HTTP + indexing)
│   │   ├── Configuration/            # ServiceRegistry, StorageServiceRouter, RepoContextAccessor
│   │   ├── Registry/                 # Repo registry EF model/service/options
│   │   ├── Services/                 # IndexingHostedService, RebuildIndexHostedService, metrics, clone/index
│   │   ├── Storage/                  # HybridStorageService, EF Core DbContext/models/mappings, PgVector
│   │   ├── Tools/                    # AspNetSqlQueryTool (relational SQL via EF Core)
│   │   ├── Pages/                    # Razor Pages UI (dashboard/components/metrics)
│   │   ├── Program.cs                # Host entry point, DI, MCP + HTTP setup
│   │   └── appsettings.json
│   ├── CodeMemory.AspNet.Extensions/ # Optional embedding generators (ONNX, Ollama)
│   ├── CodeMemory.AppHost/           # .NET Aspire orchestration host
│   └── CodeMemory.ServiceDefaults/   # Shared OpenTelemetry, health checks, service discovery
├── tests/
│   ├── CodeMemory.Tests/             # Host/tests (references AspNet + CodeMemory NuGet)
│   └── CodeMemory.Probes/            # Standalone probes/harnesses
├── monitoring/                       # Prometheus/Grafana assets
├── docker-compose.yml
├── CONTAINER-README.md
└── README.md
```

Core/MCP code is intentionally not in this repo (see `uworxltd/CodeMemory`).

---

## Dependency Layering

```text
CodeMemory (NuGet, core library)
  └── indexing/parsing/extraction/storage abstractions/MCP models/services (owned by uworxltd/CodeMemory)

CodeMemory.AspNet.Extensions
  └── CodeMemory (NuGet)
  └── ONNX/Ollama embedding generator dependencies

CodeMemory.ServiceDefaults
  └── OpenTelemetry/health/service discovery

CodeMemory.AspNet (host)
  └── CodeMemory (NuGet)
  └── CodeMemory.AspNet.Extensions
  └── CodeMemory.ServiceDefaults
  └── ModelContextProtocol.AspNetCore
  └── EF Core providers (Sqlite/Npgsql/SqlServer/InMemory)
  └── CommunityToolkit/SK vector store connectors
```

Rules:
- This repo owns hosting concerns: DI, HTTP MCP transport, dashboard, background indexing, multi-repo routing, host storage providers.
- Core indexing/query/storage abstractions come from `CodeMemory` NuGet; do not fork core behavior here unless host-specific.
- `IStorageService` remains the per-repo concern (routed by `StorageServiceRouter` + `IRepoContextAccessor`).

---

## Data Flow

### Indexing (non-blocking)

```text
Startup
  └─ IndexingHostedService.ExecuteAsync (BackgroundService)
       ├─ initialize per-repo storage services up front (MCP endpoints can respond immediately)
       └─ for each repo (sequential)
            ├─ set repo context
            ├─ IndexingEngine.RunIndexingAsync(...) (from CodeMemory core)
            │    ├─ crawl files (honors nested .gitignore)
            │    ├─ parse/extract symbols+relationships+chunks
            │    ├─ store symbols/relationships
            │    └─ generate embeddings + store chunks (when embedding generator configured)
            └─ mark repo indexing completed
```

Agents should poll `ping` until `indexingCompleted: true` before calling other tools.

### Scheduled Re-indexing

`RebuildIndexHostedService` runs cron-based rebuilds (`RebuildIndex:Cron`): optional `git pull --ff-only`, clear storage, run indexing with retry/backoff, mark completion. Skips when cron is not configured.

### MCP Request Routing (multi-repo)

```text
HTTP POST /api/mcp/{repoName}
  └─ MCP endpoint + ConfigureSessionOptions
       └─ extract repoName -> IRepoContextAccessor.CurrentRepoName (AsyncLocal)
            └─ tool resolves IStorageService -> StorageServiceRouter -> per-repo storage
```

### Search / SQL

- Semantic search uses core `ISemanticSearchService` over per-repo storage/embeddings.
- `AspNetSqlQueryTool` provides SQL over host relational storage (symbols/relationships) for relational providers; chunk/vector search remains via `semantic_search`.
- Core stdio MCP SQL engine lives in `uworxltd/CodeMemory` (not in this repo).

---

## Storage Providers

Configurable via `Storage:Provider`:

| Provider | Vector/chunk store | Symbol/relationship store | Notes |
|---|---|---|---|
| `inmemory` | In-memory vector store | in-memory | Fast local/demo/test; no persistence |
| `sqlite` | SQLite vector store | EF Core SQLite | Local persistence |
| `pgvector` | PostgreSQL/pgvector | EF Core PostgreSQL | Multi-repo schema isolation |
| `sqlserver` | SQL Server vector store | EF Core SQL Server | Multi-repo schema isolation |

Relational providers use `HybridStorageService` (symbols/relationships in EF Core, chunks in vector store).

---

## Embedding Providers

Configurable via `Embedding:Provider` (all implement `IEmbeddingGenerator<string, Embedding<float>>`):

| Provider | Notes |
|---|---|
| `ngram` (default) | Offline deterministic n-gram embeddings (Memori) |
| `onnx` | BERT/ONNX embeddings (`CodeMemory.AspNet.Extensions`) |
| `ollama` | Ollama-backed embeddings (`CodeMemory.AspNet.Extensions`) |

---

## Metrics & Observability

- OpenTelemetry wiring via `CodeMemory.ServiceDefaults` (ASP.NET/HTTP/runtime instrumentation, Prometheus exporter, optional OTLP).
- Custom `CodeMemory` meter instruments (indexing, search, SQL, git clone, tool invocations) emitted by core/host code paths.
- Health endpoints: `/health`, `/alive`.

---

## Current Constraints

- Host depends on core package version compatibility (currently pinned to `CodeMemory 0.8.2`; 0.8.3 upgrade tracked by issue #157 due SqliteVec `CosineSimilarity` support).
- Indexing is startup full-index + optional scheduled rebuild (incremental watcher is core-stdio-host oriented).
- Storage provider behavior depends on configured connector/provider versions.
