using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace PropertyMaster.Application.Assistant;

/// <summary>
/// Settings of the document search, section "AI:Documents". None are secret. MinScore was measured with
/// AssistantEvaluation on the demo documents (see AssistantEvaluation/README.md); the top scores are also logged on every search.
/// </summary>
public sealed class DocumentOptions
{
    public const string SectionName = "AI:Documents";

    /// <summary>text-embedding-3-large returns 3072 numbers per text. The Atlas vector index must say the same.</summary>
    public const int EmbeddingDimensions = 3072;

    /// <summary>The Atlas vector index the store searches. Create it yourself in Atlas (docs/assistant.md has the JSON).</summary>
    public string VectorIndexName { get; set; } = "document_chunks_vector";

    /// <summary>
    /// A match below this score is dropped. Atlas cosine scores are (1 + cosine) / 2, so they run from 0.5 (unrelated)
    /// to 1 (identical) in practice: a value like 0.5 filters almost nothing. 0.69 kept a correct section for every answerable
    /// test question of AssistantEvaluation (text-embedding-3-large).
    /// </summary>
    public double MinScore { get; set; } = 0.69;

    public int TopK { get; set; } = 5;

    /// <summary>How many nearest chunks Atlas looks at before keeping TopK (more = better recall, slower).</summary>
    public int NumCandidates { get; set; } = 100;

    /// <summary>The longest document an import accepts, in characters.</summary>
    public int MaxContentChars { get; set; } = 100_000;

    public int MaxChunksPerDocument { get; set; } = 150;

    public int ChunkSize { get; set; } = 1200;

    public int ChunkOverlap { get; set; } = 150;

    /// <summary>Filled from GuestSettings:DemoPropertyId (default -1). Importing there takes a system admin.</summary>
    public int DemoPropertyId { get; set; } = -1;
}

/// <summary>One stored piece of a document, with the embedding that stands for its meaning.</summary>
public sealed class DocumentChunk
{
    [BsonId] public ObjectId Id { get; set; }

    [BsonElement("propertyId")] public int PropertyId { get; set; }

    /// <summary>The same for every chunk of one document (a GUID made on first import). Delete works by it.</summary>
    [BsonElement("documentId")] public string DocumentId { get; set; } = "";

    /// <summary>The name the importer gave the document, unique inside its property. Importing it again replaces it.</summary>
    [BsonElement("documentKey")] public string DocumentKey { get; set; } = "";

    [BsonElement("documentTitle")] public string DocumentTitle { get; set; } = "";

    [BsonElement("sectionHeading")] public string SectionHeading { get; set; } = "";

    [BsonElement("language")] public string Language { get; set; } = "";

    [BsonElement("chunkIndex")] public int ChunkIndex { get; set; }

    /// <summary>The text the model gets back.</summary>
    [BsonElement("text")] public string Text { get; set; } = "";

    [BsonElement("embedding")] public float[] Embedding { get; set; } = Array.Empty<float>();

    /// <summary>The embedding deployment that made <see cref="Embedding"/>. Searches only compare chunks of the same model.</summary>
    [BsonElement("embeddingModel")] public string EmbeddingModel { get; set; } = "";

    /// <summary>SHA-256 of exactly the text that was embedded (<see cref="DocumentChunker.EmbeddedTextOf"/>), not of Text alone.</summary>
    [BsonElement("contentHash")] public string ContentHash { get; set; } = "";

    [BsonElement("importedAt")] public DateTime ImportedAt { get; set; }

    [BsonElement("importedBy")] public int ImportedBy { get; set; }
}

/// <summary>A chunk before it is embedded.</summary>
public sealed record ChunkDraft(int Index, string Section, string Text, string EmbeddedText, string ContentHash);

/// <summary>A search match, as the store returns it.</summary>
public sealed record DocumentHit(string DocumentId, int PropertyId, string Title, string Section, string Language, string Text, double Score);

/// <summary>Where an answer came from. Filled by the server from the tool results, never from what the model wrote.</summary>
public sealed record AssistantSource(string DocumentId, int PropertyId, string Title, string Section, double Score);

/// <summary>What is known about a stored document without loading its chunks.</summary>
public sealed record StoredDocument(string DocumentId, int PropertyId, string DocumentKey, string Title);

/// <summary>One document as the admin screen lists it: details only, never the text or the embeddings.</summary>
public sealed record DocumentSummary(string DocumentId, string DocumentKey, string Title, string Language, int Sections, DateTime UpdatedAt);

public interface IEmbeddingService
{
    /// <summary>False when AI:EmbeddingDeploymentName (or the Azure OpenAI settings) is missing: then the document tool is not offered.</summary>
    bool IsConfigured { get; }

    /// <summary>What is missing when <see cref="IsConfigured"/> is false: setting names only, never values.</summary>
    string NotConfiguredReason => "AI:EmbeddingDeploymentName is not set.";

    /// <summary>Stored with every chunk. Chunks made by another model are never reused or compared.</summary>
    string ModelName { get; }

    /// <exception cref="AssistantProviderException">The provider is busy or unreachable.</exception>
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default);
}

public interface IDocumentChunkStore
{
    Task<IReadOnlyList<DocumentChunk>> GetByKeyAsync(int propertyId, string documentKey, CancellationToken ct = default);

    /// <summary>The property and key of a stored document, or null. Delete uses this, so access is judged on the STORED property.</summary>
    Task<StoredDocument?> FindByIdAsync(string documentId, CancellationToken ct = default);

    /// <summary>Stores the new chunks, then removes every other chunk of the same (property, key) document.</summary>
    Task ReplaceAsync(int propertyId, string documentKey, IReadOnlyList<DocumentChunk> chunks, CancellationToken ct = default);

    /// <summary>The documents of one property, one entry each, without text or embeddings, ordered by title.</summary>
    Task<IReadOnlyList<DocumentSummary>> ListByPropertyAsync(int propertyId, CancellationToken ct = default);

    /// <summary>Keeps the uploaded text of a document, so that it can be downloaded again. Replaces what was kept before.</summary>
    Task SaveSourceAsync(int propertyId, string documentId, string content, CancellationToken ct = default);

    /// <summary>The uploaded text, or null for a document that was imported before the text was kept.</summary>
    Task<string?> GetSourceAsync(string documentId, CancellationToken ct = default);

    /// <summary>Removes the chunks and the kept text. Returns the number of chunks removed.</summary>
    Task<int> DeleteByIdAsync(string documentId, CancellationToken ct = default);

    /// <summary>The nearest chunks of the allowed properties and the given embedding model. The property filter is applied INSIDE the vector search.</summary>
    Task<IReadOnlyList<DocumentHit>> SearchAsync(float[] query, IReadOnlyList<int> allowedPropertyIds, string embeddingModel,
        int limit, int numCandidates, CancellationToken ct = default);
}
