using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Assistant;

/// <summary>
/// The document chunks in MongoDB. Searching needs an Atlas Vector Search index (a plain MongoDB cannot run $vectorSearch).
/// The stage is a raw BsonDocument because MongoDB.Driver 2.19.1 has no builder for it.
/// </summary>
public sealed class MongoDocumentChunkStore : IDocumentChunkStore
{
    private readonly IMongoCollection<DocumentChunk> _chunks;
    private readonly IMongoCollection<BsonDocument> _raw;
    private readonly IMongoCollection<BsonDocument> _sources;
    private readonly DocumentOptions _options;

    public MongoDocumentChunkStore(IMongoDatabase db, DocumentOptions options)
    {
        _chunks = db.GetCollection<DocumentChunk>(MongoCollections.AssistantDocumentChunksCollection);
        _raw = db.GetCollection<BsonDocument>(MongoCollections.AssistantDocumentChunksCollection);
        _sources = db.GetCollection<BsonDocument>(MongoCollections.AssistantDocumentSourcesCollection);
        _options = options;
    }

    public async Task<IReadOnlyList<DocumentChunk>> GetByKeyAsync(int propertyId, string documentKey, CancellationToken ct = default) =>
        await _chunks.Find(c => c.PropertyId == propertyId && c.DocumentKey == documentKey).ToListAsync(ct);

    public async Task<StoredDocument?> FindByIdAsync(string documentId, CancellationToken ct = default)
    {
        var doc = await _raw.Find(Builders<BsonDocument>.Filter.Eq("documentId", documentId))
            .Project(Builders<BsonDocument>.Projection.Include("documentId").Include("propertyId").Include("documentKey").Include("documentTitle"))
            .FirstOrDefaultAsync(ct);
        return doc == null ? null : new StoredDocument(doc["documentId"].AsString, doc["propertyId"].ToInt32(), doc["documentKey"].AsString, doc["documentTitle"].AsString);
    }

    public async Task ReplaceAsync(int propertyId, string documentKey, IReadOnlyList<DocumentChunk> chunks, CancellationToken ct = default)
    {
        // New chunks first, then the old ones: a failure in between leaves duplicates (fixed by the next import), never a missing document
        if (chunks.Count > 0) await _chunks.InsertManyAsync(chunks, cancellationToken: ct);
        var keep = chunks.Select(c => c.Id).ToList();
        await _chunks.DeleteManyAsync(c => c.PropertyId == propertyId && c.DocumentKey == documentKey && !keep.Contains(c.Id), ct);
    }

    public async Task<IReadOnlyList<DocumentSummary>> ListByPropertyAsync(int propertyId, CancellationToken ct = default)
    {
        var docs = await _raw.Aggregate(PipelineDefinition<BsonDocument, BsonDocument>.Create(BuildListPipeline(propertyId))).ToListAsync(ct);
        return docs.Select(d => new DocumentSummary(
            d["_id"].AsString, d.GetValue("documentKey", "").AsString, d.GetValue("documentTitle", "").AsString,
            d.GetValue("language", "").AsString, d["sections"].ToInt32(), d["updatedAt"].ToUniversalTime())).ToList();
    }

    /// <summary>One entry per document. Only small fields are read: "text" and "embedding" are never part of the result.</summary>
    public static IReadOnlyList<BsonDocument> BuildListPipeline(int propertyId) => new[]
    {
        new BsonDocument("$match", new BsonDocument("propertyId", propertyId)),
        new BsonDocument("$group", new BsonDocument
        {
            { "_id", "$documentId" },
            { "documentKey", new BsonDocument("$first", "$documentKey") },
            { "documentTitle", new BsonDocument("$first", "$documentTitle") },
            { "language", new BsonDocument("$first", "$language") },
            { "sectionSet", new BsonDocument("$addToSet", "$sectionHeading") },
            { "updatedAt", new BsonDocument("$max", "$importedAt") }
        }),
        new BsonDocument("$project", new BsonDocument
        {
            { "documentKey", 1 }, { "documentTitle", 1 }, { "language", 1 }, { "updatedAt", 1 },
            { "sections", new BsonDocument("$size", "$sectionSet") }
        }),
        new BsonDocument("$sort", new BsonDocument { { "documentTitle", 1 }, { "_id", 1 } })
    };

    public async Task SaveSourceAsync(int propertyId, string documentId, string content, CancellationToken ct = default) =>
        await _sources.ReplaceOneAsync(Builders<BsonDocument>.Filter.Eq("_id", documentId),
            new BsonDocument { { "_id", documentId }, { "propertyId", propertyId }, { "content", content } },
            new ReplaceOptions { IsUpsert = true }, ct);

    public async Task<string?> GetSourceAsync(string documentId, CancellationToken ct = default)
    {
        var doc = await _sources.Find(Builders<BsonDocument>.Filter.Eq("_id", documentId)).FirstOrDefaultAsync(ct);
        return doc?["content"].AsString;
    }

    public async Task<int> DeleteByIdAsync(string documentId, CancellationToken ct = default)
    {
        await _sources.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("_id", documentId), ct);
        return (int)(await _chunks.DeleteManyAsync(c => c.DocumentId == documentId, ct)).DeletedCount;
    }

    public async Task<IReadOnlyList<DocumentHit>> SearchAsync(float[] query, IReadOnlyList<int> allowedPropertyIds, string embeddingModel,
        int limit, int numCandidates, CancellationToken ct = default)
    {
        if (allowedPropertyIds.Count == 0) return Array.Empty<DocumentHit>();
        var pipeline = BuildSearchPipeline(_options.VectorIndexName, query, allowedPropertyIds, embeddingModel, limit, numCandidates);
        var docs = await _raw.Aggregate(PipelineDefinition<BsonDocument, BsonDocument>.Create(pipeline)).ToListAsync(ct);
        return docs.Select(d => new DocumentHit(
            d.GetValue("documentId", "").AsString, d["propertyId"].ToInt32(), d.GetValue("documentTitle", "").AsString,
            d.GetValue("sectionHeading", "").AsString, d.GetValue("language", "").AsString, d.GetValue("text", "").AsString,
            d["score"].ToDouble())).ToList();
    }

    /// <summary>
    /// The pipeline. The property filter is INSIDE $vectorSearch (so Atlas only ever considers the allowed properties);
    /// there is deliberately no $match after it. "propertyId" and "embeddingModel" must be filter fields of the index.
    /// </summary>
    public static IReadOnlyList<BsonDocument> BuildSearchPipeline(string indexName, float[] query, IReadOnlyList<int> allowedPropertyIds,
        string embeddingModel, int limit, int numCandidates) => new[]
    {
        new BsonDocument("$vectorSearch", new BsonDocument
        {
            { "index", indexName },
            { "path", "embedding" },
            { "queryVector", new BsonArray(query.Select(v => (double)v)) },
            { "numCandidates", Math.Max(numCandidates, limit) },
            { "limit", limit },
            { "filter", new BsonDocument("$and", new BsonArray
                {
                    new BsonDocument("propertyId", new BsonDocument("$in", new BsonArray(allowedPropertyIds))),
                    new BsonDocument("embeddingModel", embeddingModel)
                })
            }
        }),
        new BsonDocument("$project", new BsonDocument
        {
            { "_id", 0 }, { "documentId", 1 }, { "propertyId", 1 }, { "documentTitle", 1 }, { "sectionHeading", 1 },
            { "language", 1 }, { "text", 1 },
            { "score", new BsonDocument("$meta", "vectorSearchScore") }
        })
    };
}
