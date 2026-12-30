using CodeMemory.AspNet.Registry;
using CodeMemory.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.VectorData;
using System.Linq.Expressions;

namespace CodeMemory.AspNet.Storage;

public sealed class HybridStorageService : IStorageService, IDisposable
{
    static void apply(SymbolRecord record, Models.SymbolEntity entity)
    {
        entity.Name = record.Name;
        entity.SimpleName = record.SimpleName;
        entity.Kind = record.Kind;
        entity.FilePath = record.FilePath;
        entity.LineStart = record.LineStart;
        entity.LineEnd = record.LineEnd;
        entity.FullName = record.FullName;
        entity.Modifiers = record.Modifiers;
        entity.Documentation = record.Documentation;
    }

    static void apply(RelationshipRecord record, Models.RelationshipEntity entity)
    {
        entity.SourceSymbolId = record.SourceSymbolId;
        entity.TargetSymbolId = record.TargetSymbolId;
        entity.RelationshipType = record.RelationshipType;
    }

    static Task executeRawAsync(CodeMemoryDbContext db, string sql, CancellationToken ct)
        => db.Database.ExecuteSqlRawAsync(sql, ct);

    static string quoteSqlServerIdentifier(string identifier)
        => $"[{identifier.Replace("]", "]]")}]";

    static string quoteDoubleQuotedIdentifier(string identifier)
        => $"\"{identifier.Replace("\"", "\"\"")}\"";

    static string EscapeSqlLiteral(string value)
        => value.Replace("'", "''");

    static async Task dropTableIfExistsAsync(CodeMemoryDbContext db, string tableName, CancellationToken ct)
    {
        var providerName = db.Database.ProviderName ?? string.Empty;
        var sql = providerName.Contains("SqlServer", StringComparison.OrdinalIgnoreCase)
            ? $"DROP TABLE IF EXISTS {quoteSqlServerIdentifier(db.Schema)}.{quoteSqlServerIdentifier(tableName)}"
            : providerName.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
                ? $"DROP TABLE IF EXISTS {quoteDoubleQuotedIdentifier(tableName)}"
                : $"DROP TABLE IF EXISTS {quoteDoubleQuotedIdentifier(db.Schema)}.{quoteDoubleQuotedIdentifier(tableName)}";

        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }

    static async Task ensureSqliteTablesAsync(CodeMemoryDbContext db, CancellationToken ct)
    {
        await executeRawAsync(db,
            """
            CREATE TABLE IF NOT EXISTS "symbols" (
                "id" TEXT NOT NULL CONSTRAINT "PK_symbols" PRIMARY KEY,
                "name" TEXT NOT NULL,
                "simple_name" TEXT NOT NULL DEFAULT '',
                "kind" TEXT NOT NULL,
                "file_path" TEXT NOT NULL,
                "line_start" INTEGER NOT NULL,
                "line_end" INTEGER NOT NULL,
                "full_name" TEXT NOT NULL,
                "modifiers" TEXT NULL,
                "documentation" TEXT NULL
            );
            """,
            ct);
        try
        {
            await executeRawAsync(db, """ALTER TABLE "symbols" ADD COLUMN "simple_name" TEXT NOT NULL DEFAULT '';""", ct);
        }
        catch
        {
            // Column already exists.
        }
        await executeRawAsync(db,
            """
            CREATE TABLE IF NOT EXISTS "relationships" (
                "id" TEXT NOT NULL CONSTRAINT "PK_relationships" PRIMARY KEY,
                "source_symbol_id" TEXT NOT NULL,
                "target_symbol_id" TEXT NOT NULL,
                "relationship_type" TEXT NOT NULL
            );
            """,
            ct);
        await executeRawAsync(db, """CREATE INDEX IF NOT EXISTS "IX_Symbols_FilePath" ON "symbols" ("file_path");""", ct);
        await executeRawAsync(db, """CREATE INDEX IF NOT EXISTS "IX_Symbols_Kind" ON "symbols" ("kind");""", ct);
        await executeRawAsync(db, """CREATE INDEX IF NOT EXISTS "IX_Relationships_Source" ON "relationships" ("source_symbol_id");""", ct);
        await executeRawAsync(db, """CREATE INDEX IF NOT EXISTS "IX_Relationships_Target" ON "relationships" ("target_symbol_id");""", ct);
        await executeRawAsync(db, """CREATE INDEX IF NOT EXISTS "IX_Relationships_Type" ON "relationships" ("relationship_type");""", ct);
    }

    static async Task ensurePostgresTablesAsync(CodeMemoryDbContext db, CancellationToken ct)
    {
        var schema = quoteDoubleQuotedIdentifier(db.Schema);
        await executeRawAsync(db, $"CREATE SCHEMA IF NOT EXISTS {schema};", ct);
        await executeRawAsync(db,
            $"""
            CREATE TABLE IF NOT EXISTS {schema}."symbols" (
                "id" text NOT NULL CONSTRAINT "PK_symbols" PRIMARY KEY,
                "name" text NOT NULL,
                "simple_name" text NOT NULL DEFAULT '',
                "kind" text NOT NULL,
                "file_path" text NOT NULL,
                "line_start" integer NOT NULL,
                "line_end" integer NOT NULL,
                "full_name" text NOT NULL,
                "modifiers" text NULL,
                "documentation" text NULL
            );
            """,
            ct);
        await executeRawAsync(db, $"""ALTER TABLE {schema}."symbols" ADD COLUMN IF NOT EXISTS "simple_name" text NOT NULL DEFAULT '';""", ct);
        await executeRawAsync(db,
            $"""
            CREATE TABLE IF NOT EXISTS {schema}."relationships" (
                "id" text NOT NULL CONSTRAINT "PK_relationships" PRIMARY KEY,
                "source_symbol_id" text NOT NULL,
                "target_symbol_id" text NOT NULL,
                "relationship_type" text NOT NULL
            );
            """,
            ct);
        await executeRawAsync(db, $"""CREATE INDEX IF NOT EXISTS "IX_Symbols_FilePath" ON {schema}."symbols" ("file_path");""", ct);
        await executeRawAsync(db, $"""CREATE INDEX IF NOT EXISTS "IX_Symbols_Kind" ON {schema}."symbols" ("kind");""", ct);
        await executeRawAsync(db, $"""CREATE INDEX IF NOT EXISTS "IX_Relationships_Source" ON {schema}."relationships" ("source_symbol_id");""", ct);
        await executeRawAsync(db, $"""CREATE INDEX IF NOT EXISTS "IX_Relationships_Target" ON {schema}."relationships" ("target_symbol_id");""", ct);
        await executeRawAsync(db, $"""CREATE INDEX IF NOT EXISTS "IX_Relationships_Type" ON {schema}."relationships" ("relationship_type");""", ct);
    }

    static async Task ensureSqlServerTablesAsync(CodeMemoryDbContext db, CancellationToken ct)
    {
        var schema = quoteSqlServerIdentifier(db.Schema);
        await executeRawAsync(db,
            $"""
            IF SCHEMA_ID(N'{EscapeSqlLiteral(db.Schema)}') IS NULL
                EXEC(N'CREATE SCHEMA {schema}');
            """,
            ct);
        await executeRawAsync(db,
            $"""
            IF OBJECT_ID(N'{EscapeSqlLiteral(db.Schema)}.symbols', N'U') IS NULL
            BEGIN
                CREATE TABLE {schema}.[symbols] (
                    [id] nvarchar(450) NOT NULL CONSTRAINT [PK_symbols] PRIMARY KEY,
                    [name] nvarchar(max) NOT NULL,
                    [simple_name] nvarchar(max) NOT NULL CONSTRAINT [DF_symbols_simple_name] DEFAULT N'',
                    [kind] nvarchar(450) NOT NULL,
                    [file_path] nvarchar(450) NOT NULL,
                    [line_start] int NOT NULL,
                    [line_end] int NOT NULL,
                    [full_name] nvarchar(max) NOT NULL,
                    [modifiers] nvarchar(max) NULL,
                    [documentation] nvarchar(max) NULL
                );
            END;
            """,
            ct);
        await executeRawAsync(db,
            $"""
            IF COL_LENGTH(N'{EscapeSqlLiteral(db.Schema)}.symbols', N'simple_name') IS NULL
                ALTER TABLE {schema}.[symbols] ADD [simple_name] nvarchar(max) NOT NULL CONSTRAINT [DF_symbols_simple_name_add] DEFAULT N'';
            """,
            ct);
        await executeRawAsync(db,
            $"""
            IF OBJECT_ID(N'{EscapeSqlLiteral(db.Schema)}.relationships', N'U') IS NULL
            BEGIN
                CREATE TABLE {schema}.[relationships] (
                    [id] nvarchar(450) NOT NULL CONSTRAINT [PK_relationships] PRIMARY KEY,
                    [source_symbol_id] nvarchar(450) NOT NULL,
                    [target_symbol_id] nvarchar(450) NOT NULL,
                    [relationship_type] nvarchar(450) NOT NULL
                );
            END;
            """,
            ct);
        await executeRawAsync(db, $"""IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Symbols_FilePath' AND object_id = OBJECT_ID(N'{EscapeSqlLiteral(db.Schema)}.symbols')) CREATE INDEX [IX_Symbols_FilePath] ON {schema}.[symbols] ([file_path]);""", ct);
        await executeRawAsync(db, $"""IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Symbols_Kind' AND object_id = OBJECT_ID(N'{EscapeSqlLiteral(db.Schema)}.symbols')) CREATE INDEX [IX_Symbols_Kind] ON {schema}.[symbols] ([kind]);""", ct);
        await executeRawAsync(db, $"""IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Relationships_Source' AND object_id = OBJECT_ID(N'{EscapeSqlLiteral(db.Schema)}.relationships')) CREATE INDEX [IX_Relationships_Source] ON {schema}.[relationships] ([source_symbol_id]);""", ct);
        await executeRawAsync(db, $"""IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Relationships_Target' AND object_id = OBJECT_ID(N'{EscapeSqlLiteral(db.Schema)}.relationships')) CREATE INDEX [IX_Relationships_Target] ON {schema}.[relationships] ([target_symbol_id]);""", ct);
        await executeRawAsync(db, $"""IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Relationships_Type' AND object_id = OBJECT_ID(N'{EscapeSqlLiteral(db.Schema)}.relationships')) CREATE INDEX [IX_Relationships_Type] ON {schema}.[relationships] ([relationship_type]);""", ct);
    }

    static async Task ensureRelationalTablesAsync(CodeMemoryDbContext db, CancellationToken ct)
    {
        var providerName = db.Database.ProviderName ?? string.Empty;
        if (providerName.Contains("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            await ensureSqlServerTablesAsync(db, ct);
            return;
        }

        if (providerName.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            await ensureSqliteTablesAsync(db, ct);
            return;
        }

        await ensurePostgresTablesAsync(db, ct);
    }

    const int BatchSize = 200;

    readonly ILogger logger;
    readonly string repoRoot;
    readonly int registeredRepoId;
    readonly VectorStore vectorStore;
    readonly Func<CodeMemoryDbContext> createDbContext;
    readonly IDbContextFactory<RepoRegistryDbContext> registryDbFactory;
    readonly IEmbeddingGenerator<string, Embedding<float>>? embeddingGenerator;
    readonly int configuredDimension;
    int actualDimension;
    VectorStoreCollection<string, ChunkRecord>? chunks;
    bool initialized;
    readonly IMemoryCache? cache;
    int generation;

    public HybridStorageService(
        string repoRoot,
        int registeredRepoId,
        ILogger logger,
        VectorStore vectorStore,
        Func<CodeMemoryDbContext> createDbContext,
        IDbContextFactory<RepoRegistryDbContext> registryDbFactory,
        IEmbeddingGenerator<string, Embedding<float>>? embeddingGenerator = null,
        int configuredDimension = 1536,
        IMemoryCache? cache = null)
    {
        this.repoRoot = repoRoot;
        this.registeredRepoId = registeredRepoId;
        this.logger = logger;
        this.vectorStore = vectorStore;
        this.createDbContext = createDbContext;
        this.registryDbFactory = registryDbFactory;
        this.embeddingGenerator = embeddingGenerator;
        this.configuredDimension = configuredDimension;
        this.cache = cache;
    }

    public string RepoRoot => repoRoot;

    public VectorStore? Store => vectorStore;

    void throwIfNotInitialized()
    {
        if (!initialized)
            throw new InvalidOperationException("Storage service not initialized. Call InitializeAsync first.");
    }

    public CodeMemoryDbContext CreateDbContext()
        => createDbContext();

    public RepoRegistryDbContext CreateRegistryDbContext()
        => registryDbFactory.CreateDbContext();

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var dimension = configuredDimension;
        if (embeddingGenerator?.GetService(typeof(EmbeddingGeneratorMetadata)) is EmbeddingGeneratorMetadata meta
            && meta.DefaultModelDimensions.HasValue)
            dimension = meta.DefaultModelDimensions.Value;

        actualDimension = dimension;
        chunks = vectorStore.GetCollection<string, ChunkRecord>("chunks",
            VectorSchema.CreateChunkDefinition(dimension));

        await chunks.EnsureCollectionExistsAsync(ct);

        await using var db = createDbContext();
        await db.Database.EnsureCreatedAsync(ct);
        await ensureRelationalTablesAsync(db, ct);

        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync(ct);

        // SQLite-specific PRAGMA tuning — skip for SQL Server, PostgreSQL, etc.
        if (db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true)
        {
            await using var pragmaCmd = conn.CreateCommand();
            pragmaCmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout = 5000;";
            await pragmaCmd.ExecuteNonQueryAsync(ct);
        }

        initialized = true;
    }

    public async Task StoreSymbolsAsync(IReadOnlyList<SymbolRecord> symbols, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        logger.LogInformation("Storing {Count} symbols into relational storage", symbols.Count);

        for (var i = 0; i < symbols.Count; i += BatchSize)
        {
            ct.ThrowIfCancellationRequested();

            var batch = symbols
                .Skip(i)
                .Take(BatchSize)
                .GroupBy(symbol => symbol.Id, StringComparer.Ordinal)
                .Select(group => group.Last())
                .ToList();

            await using var db = createDbContext();
            var ids = batch.Select(symbol => symbol.Id).ToArray();
            var existing = await db.Symbols
                .Where(symbol => ids.Contains(symbol.Id))
                .ToListAsync(ct);
            var existingById = existing.ToDictionary(symbol => symbol.Id, StringComparer.Ordinal);

            foreach (var symbol in batch)
            {
                if (existingById.TryGetValue(symbol.Id, out var entity))
                    apply(symbol, entity);
                else
                    await db.Symbols.AddAsync(symbol.ToEntity(), ct);
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task StoreChunksAsync(IReadOnlyList<ChunkRecord> chunks, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        foreach (var chunk in chunks)
        {
            if (chunk.Embedding.HasValue && chunk.Embedding.Value.Length != actualDimension)
                throw new InvalidOperationException(
                    $"Chunk '{chunk.Id}' has embedding dimension {chunk.Embedding.Value.Length}, " +
                    $"but the collection was created with dimension {actualDimension}. " +
                    "The embedding generator dimension must match the storage schema dimension.");
        }

        await this.chunks!.UpsertAsync(chunks, ct);
    }

    public async Task StoreRelationshipsAsync(IReadOnlyList<RelationshipRecord> relationships, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        logger.LogInformation("Storing {Count} relationships into relational storage", relationships.Count);

        for (var i = 0; i < relationships.Count; i += BatchSize)
        {
            ct.ThrowIfCancellationRequested();

            var batch = relationships
                .Skip(i)
                .Take(BatchSize)
                .GroupBy(relationship => relationship.Id, StringComparer.Ordinal)
                .Select(group => group.Last())
                .ToList();

            await using var db = createDbContext();
            var ids = batch.Select(relationship => relationship.Id).ToArray();
            var existing = await db.Relationships
                .Where(relationship => ids.Contains(relationship.Id))
                .ToListAsync(ct);
            var existingById = existing.ToDictionary(relationship => relationship.Id, StringComparer.Ordinal);

            foreach (var relationship in batch)
            {
                if (existingById.TryGetValue(relationship.Id, out var entity))
                    apply(relationship, entity);
                else
                    await db.Relationships.AddAsync(relationship.ToEntity(), ct);
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task DeleteSymbolsByFileAsync(string filePath, CancellationToken ct = default)
    {
        throwIfNotInitialized();

        await using var db = createDbContext();
        await db.Symbols
            .Where(s => s.FilePath == filePath)
            .ExecuteDeleteAsync(ct);
    }

    public async Task DeleteChunksByFileAsync(string filePath, CancellationToken ct = default)
    {
        throwIfNotInitialized();

        Expression<Func<ChunkRecord, bool>> filter = c => c.FilePath == filePath;
        var toDelete = await chunks!.GetAsync(filter, top: 10000, options: null, ct).ToListAsync(ct);
        var ids = toDelete.Select(c => c.Id).ToList();

        if (ids.Count > 0)
            await chunks!.DeleteAsync(ids, ct);
    }

    public async Task DeleteRelationshipsBySourceIdsAsync(IReadOnlyList<string> sourceIds, CancellationToken ct = default)
    {
        throwIfNotInitialized();

        if (sourceIds.Count == 0) return;
        await using var db = createDbContext();
        await db.Relationships
            .Where(r => sourceIds.Contains(r.SourceSymbolId))
            .ExecuteDeleteAsync(ct);
    }

    public async Task DeleteRelationshipsByTargetIdsAsync(IReadOnlyList<string> targetIds, CancellationToken ct = default)
    {
        throwIfNotInitialized();

        if (targetIds.Count == 0) return;
        await using var db = createDbContext();
        await db.Relationships
            .Where(r => targetIds.Contains(r.TargetSymbolId))
            .ExecuteDeleteAsync(ct);
    }

    public async Task<SymbolRecord?> GetSymbolAsync(string id, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        await using var db = createDbContext();
        var entity = await db.Symbols
            .AsNoTracking()
            .FirstOrDefaultAsync(symbol => symbol.Id == id, ct);
        return entity?.ToRecord();
    }

    public async Task<SymbolRecord?> GetSymbolByFullNameAsync(string fullName, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        if (string.IsNullOrWhiteSpace(fullName))
            return null;

        await using var db = createDbContext();
        var entity = await db.Symbols
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.FullName == fullName, ct);
        if (entity != null)
            return entity.ToRecord();

        // Signature-insensitive fallback — "Ns.Util.getLikeMethod(string pattern)" <- "Ns.Util.getLikeMethod".
        // Stored first for determinism when overloads exist.
        entity = await db.Symbols
            .AsNoTracking()
            .Where(s => s.FullName != null && s.FullName.StartsWith(SymbolName.SignaturePrefix(fullName)))
            .OrderBy(s => s.FullName)
            .FirstOrDefaultAsync(ct);
        if (entity != null)
            return entity.ToRecord();

        // Last-segment fallback — a dotted path on an index with simple FullNames (built before
        // package/namespace qualification) resolves via the trailing identifier when it is
        // unambiguous; ambiguous names return null so the caller surfaces the not-found +
        // suggestions diagnostics instead of an arbitrary first match.
        var lastSegment = SymbolName.LastSegment(fullName);
        if (lastSegment.Length == 0)
            return null;

        var shortNameMatches = await db.Symbols
            .AsNoTracking()
            .Where(s => s.Name == lastSegment)
            .OrderBy(s => s.FullName)
            .Take(2)
            .ToListAsync(ct);

        return shortNameMatches.Count == 1 ? shortNameMatches[0].ToRecord() : null;
    }

    public async Task<IReadOnlyList<SymbolRecord>> SuggestSymbolsAsync(string query, int top = 5, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        if (string.IsNullOrWhiteSpace(query) || top <= 0)
            return [];

        var lastSegment = SymbolName.LastSegment(query);
        await using var db = createDbContext();

        var fullNameMatches = await db.Symbols
            .AsNoTracking()
            .Where(s => s.FullName != null && s.FullName.StartsWith(query))
            .OrderBy(s => s.FullName)
            .Take(top)
            .ToListAsync(ct);

        var nameMatches = await db.Symbols
            .AsNoTracking()
            .Where(s => lastSegment.Length > 0 && s.Name != null && s.Name.StartsWith(lastSegment))
            .OrderBy(s => s.FullName)
            .Take(top)
            .ToListAsync(ct);

        return fullNameMatches
            .Concat(nameMatches)
            .GroupBy(s => s.Id)
            .Select(g => g.First())
            .Where(s => !string.Equals(s.FullName, query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.FullName, StringComparer.OrdinalIgnoreCase)
            .Take(top)
            .Select(s => s.ToRecord())
            .ToList();
    }

    public async Task<ChunkRecord?> GetChunkAsync(string id, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        return await chunks!.GetAsync(id, new RecordRetrievalOptions { IncludeVectors = true }, ct);
    }

    public async Task<RelationshipRecord?> GetRelationshipAsync(string id, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        await using var db = createDbContext();
        var entity = await db.Relationships
            .AsNoTracking()
            .FirstOrDefaultAsync(relationship => relationship.Id == id, ct);
        return entity?.ToRecord();
    }

    public async Task<IReadOnlyList<SymbolRecord>> GetSymbolsByParentAsync(
        string parentFullName, CancellationToken ct = default)
    {
        throwIfNotInitialized();

        await using var db = createDbContext();
        var prefix = parentFullName + ".";

        return await db.Symbols
            .AsNoTracking()
            .Where(symbol => symbol.FullName.StartsWith(prefix))
            .Select(symbol => symbol.ToRecord())
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SymbolRecord>> GetSymbolsByFileAsync(string filePath,
        int top = 100, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        await using var db = createDbContext();
        return await db.Symbols
            .AsNoTracking()
            .Where(symbol => symbol.FilePath == filePath)
            .Take(top)
            .Select(symbol => symbol.ToRecord())
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SymbolRecord>> GetSymbolsByKindAsync(string kind,
        int top = 100, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        await using var db = createDbContext();
        return await db.Symbols
            .AsNoTracking()
            .Where(symbol => symbol.Kind == kind)
            .Take(top)
            .Select(symbol => symbol.ToRecord())
            .ToListAsync(ct);
    }

    public async Task<SymbolsByKindResult> GetSymbolsByKindWithCountAsync(
        string kind, int top = 100, CancellationToken ct = default)
    {
        throwIfNotInitialized();

        if (cache is null)
            return await querySymbolsByKindAsync(kind, top, ct);

        var key = $"syk:{repoRoot}:{kind}:{top}:v{generation}";
        return await cache.GetOrCreateAsync(key, entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromMinutes(5);
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
            return querySymbolsByKindAsync(kind, top, ct);
        }) ?? new SymbolsByKindResult([], 0);
    }

    async Task<SymbolsByKindResult> querySymbolsByKindAsync(
        string kind, int top, CancellationToken ct)
    {
        await using var db = createDbContext();
        var total = await db.Symbols
            .AsNoTracking()
            .Where(s => s.Kind == kind)
            .CountAsync(ct);

        var symbols = await db.Symbols
            .AsNoTracking()
            .Where(s => s.Kind == kind)
            .Take(top)
            .Select(s => s.ToRecord())
            .ToListAsync(ct);

        return new SymbolsByKindResult(symbols, total);
    }

    public async Task<IReadOnlyList<ChunkRecord>> GetChunksBySymbolAsync(string symbolId, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        return await chunks!.GetAsync(
            chunk => chunk.SymbolId == symbolId,
            top: 1000,
            new FilteredRecordRetrievalOptions<ChunkRecord> { IncludeVectors = true },
            ct)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RelationshipRecord>> GetRelationshipsBySourceAsync(string sourceSymbolId, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        await using var db = createDbContext();
        return await db.Relationships
            .AsNoTracking()
            .Where(relationship => relationship.SourceSymbolId == sourceSymbolId)
            .Take(1000)
            .Select(relationship => relationship.ToRecord())
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RelationshipRecord>> GetRelationshipsByTargetAsync(string targetSymbolId, CancellationToken ct = default)
    {
        throwIfNotInitialized();
        await using var db = createDbContext();
        return await db.Relationships
            .AsNoTracking()
            .Where(relationship => relationship.TargetSymbolId == targetSymbolId)
            .Take(1000)
            .Select(relationship => relationship.ToRecord())
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ScoredChunk>> SearchChunksAsync(
        ReadOnlyMemory<float> embedding,
        int top = 10,
        VectorSearchOptions<ChunkRecord>? options = null,
        CancellationToken ct = default)
    {
        throwIfNotInitialized();
        if (embedding.Length != actualDimension)
            throw new InvalidOperationException(
                $"Query embedding has dimension {embedding.Length}, " +
                $"but the collection was created with dimension {actualDimension}. " +
                "The embedding generator dimension must match the stored vectors.");

        var results = new List<ScoredChunk>();
        await foreach (var result in chunks!.SearchAsync<ReadOnlyMemory<float>>(
            embedding, top, options: options, ct))
        {
            results.Add(new ScoredChunk { Chunk = result.Record, Score = result.Score ?? 0 });
        }

        return results;
    }

    public async Task ClearAllAsync(CancellationToken ct = default)
    {
        throwIfNotInitialized();

        Interlocked.Increment(ref generation);

        if (chunks is not null)
            await chunks.EnsureCollectionDeletedAsync(ct);

        await using var db = createDbContext();
        await dropTableIfExistsAsync(db, "relationships", ct);
        await dropTableIfExistsAsync(db, "symbols", ct);

        // Release pooled SQLite handles so the db file can be deleted if needed
        var connString = db.Database.GetConnectionString();
        if (!string.IsNullOrEmpty(connString) && connString.Contains("sqlvec.db"))
        {
            using var clearConn = new SqliteConnection(connString);
            SqliteConnection.ClearPool(clearConn);
        }

        chunks = null;
        initialized = false;
    }

    public async Task StoreComponentMappingAsync(IReadOnlyList<ComponentInformation> detected, CancellationToken ct = default)
    {
        await using var db = await registryDbFactory.CreateDbContextAsync(ct);
        var repoId = registeredRepoId;

        var existing = await db.Components
            .Where(c => c.RepositoryId == repoId)
            .ToListAsync(ct);

        var existingByPath = existing.ToDictionary(e => e.BuildFilePath, StringComparer.OrdinalIgnoreCase);

        var toInsert = new List<Components>();

        foreach (var c in detected)
        {
            if (existingByPath.TryGetValue(c.BuildFileDirectory, out var existingEntity))
            {
                if (!existingEntity.IsDeleted)
                {
                    // DB is source of truth — keep user's edits, only update FileCount
                    existingEntity.FileCount = c.FileCount;
                }
                // else soft-deleted — skip entirely, don't re-add
            }
            else
            {
                toInsert.Add(new Components
                {
                    RepositoryId = repoId,
                    BuildFilePath = c.BuildFileDirectory,
                    ComponentName = c.ComponentName,
                    ComponentKindString = c.ComponentKind.ToString(),
                    ComponentTypeString = c.ComponentType.ToString(),
                    FileCount = c.FileCount,
                });
            }
        }

        if (toInsert.Count > 0)
            db.Components.AddRange(toInsert);

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ComponentInformation>> LoadComponentMappingAsync(CancellationToken ct = default)
    {
        await using var db = await registryDbFactory.CreateDbContextAsync(ct);

        var entities = await db.Components
            .AsNoTracking()
            .Where(c => c.RepositoryId == registeredRepoId && !c.IsDeleted)
            .ToListAsync(ct);

        return entities.Select(c => new ComponentInformation(
            c.BuildFilePath,
            c.ComponentName,
            Enum.TryParse<ComponentKind>(c.ComponentKindString, out var kind) ? kind : ComponentKind.Unknown,
            Enum.TryParse<ComponentType>(c.ComponentTypeString, out var type) ? type : ComponentType.Component,
            c.FileCount))
            .ToList();
    }

    public void Dispose()
    {
        (vectorStore as IDisposable)?.Dispose();
        (chunks as IDisposable)?.Dispose();
    }
}
