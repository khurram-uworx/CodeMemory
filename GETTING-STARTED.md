# Getting Started — CodeMemory ASP.NET Host

This repo contains the CodeMemory ASP.NET host/product (dashboard + multi-repo MCP over HTTP). The core library, stdio MCP server, and npm package live in [`uworxltd/CodeMemory`](https://github.com/uworxltd/CodeMemory) (this host consumes core as NuGet `CodeMemory 0.8.2`).

> For stdio MCP / `npx @uworx/code-memory` setup, see the core repo: https://github.com/uworxltd/CodeMemory

## Prerequisites

- .NET 11 SDK or newer
- Git (for cloning/indexing GitHub repos)

## Run the host

```bash
dotnet run --project src/CodeMemory.AspNet
```

Then open the dashboard at `http://localhost:4792/`.

## Add a repository

Use the dashboard UI to add a repo (local path or GitHub URL). You can also seed repos via `appsettings.json`:

```json
{
  "Repositories": {
    "codememory": "https://github.com/khurram-uworx/CodeMemory",
    "localrepo": "C:/path/to/your/project"
  }
}
```

Each indexed repo is exposed as its own MCP endpoint:

```text
http://localhost:4792/api/mcp/{repoName}
```

Example: `http://localhost:4792/api/mcp/codememory`

## Indexing and first query

Indexing is non-blocking. Before calling MCP tools, poll `ping` until `indexingCompleted: true` (otherwise results may be empty/partial).

Once ready, connect your MCP-capable agent to the repo endpoint and use tools like `sql_query`, `semantic_search`, `trace_dependency`, and `get_edit_context`. Tool schemas are available via MCP `tools/list`.

Example `sql_query`:

```sql
SELECT Name, Kind, FilePath
FROM SymbolRecord
WHERE Kind = 'Class'
ORDER BY Name
LIMIT 20
```

## Configuration

Common settings (`appsettings.json` / env vars):

| Setting | Default | Notes |
|---|---|---|
| `Storage:Provider` | `inmemory` | `inmemory`, `sqlite`, `pgvector`, `sqlserver` |
| `Embedding:Provider` | `ngram` | `ngram` (offline), `onnx`, `ollama` |
| `RebuildIndex:Cron` | (none) | Optional scheduled full re-index |
| `Repositories:{name}` | (none) | Seed repo by local path or Git URL |

See `src/CodeMemory.AspNet/README.md` for host details and `CONTAINER-README.md` / `docker-compose.yml` for container deployment.

## Docker quick start

```bash
docker run -p 4792:8080 ghcr.io/khurram-uworx/codememory
```

Open `http://localhost:4792/`.
