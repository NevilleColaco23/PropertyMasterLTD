using PropertyMaster.Application.Assistant;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>
/// A stand-in for the Atlas store that only supports <see cref="SearchAsync"/>. It applies the same filters as the
/// Atlas pipeline (property and embedding model) and scores like Atlas cosine: (1 + cosine) / 2. It searches exactly,
/// so numCandidates is ignored; with a few dozen chunks Atlas's approximate search returns the same neighbours.
/// </summary>
public sealed class InMemoryDocumentChunkStore : IDocumentChunkStore
{
    private readonly List<DocumentChunk> _chunks = new();

    public int Count => _chunks.Count;

    public void Add(DocumentChunk chunk) => _chunks.Add(chunk);

    public Task<IReadOnlyList<DocumentHit>> SearchAsync(float[] query, IReadOnlyList<int> allowedPropertyIds, string embeddingModel,
        int limit, int numCandidates, CancellationToken ct = default)
    {
        IReadOnlyList<DocumentHit> hits = _chunks
            .Where(c => allowedPropertyIds.Contains(c.PropertyId) && c.EmbeddingModel == embeddingModel && c.Embedding.Length == query.Length)
            .Select(c => new DocumentHit(c.DocumentId, c.PropertyId, c.DocumentTitle, c.SectionHeading, c.Language, c.Text,
                AtlasCosineScore(query, c.Embedding)))
            .OrderByDescending(h => h.Score)
            .Take(Math.Max(0, limit))
            .ToList();
        return Task.FromResult(hits);
    }

    /// <summary>Atlas's score for cosine similarity: (1 + cosine) / 2, so 0.5 is unrelated and 1 is identical. A zero vector scores 0.5.</summary>
    public static double AtlasCosineScore(float[] a, float[] b)
    {
        if (a.Length != b.Length) throw new ArgumentException("The vectors differ in length.");
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            na += (double)a[i] * a[i];
            nb += (double)b[i] * b[i];
        }
        var cosine = na == 0 || nb == 0 ? 0 : dot / (Math.Sqrt(na) * Math.Sqrt(nb));
        return (1 + cosine) / 2;
    }

    public Task<IReadOnlyList<DocumentChunk>> GetByKeyAsync(int propertyId, string documentKey, CancellationToken ct = default) => throw Unsupported();
    public Task<StoredDocument?> FindByIdAsync(string documentId, CancellationToken ct = default) => throw Unsupported();
    public Task ReplaceAsync(int propertyId, string documentKey, IReadOnlyList<DocumentChunk> chunks, CancellationToken ct = default) => throw Unsupported();
    public Task<IReadOnlyList<DocumentSummary>> ListByPropertyAsync(int propertyId, CancellationToken ct = default) => throw Unsupported();
    public Task SaveSourceAsync(int propertyId, string documentId, string content, CancellationToken ct = default) => throw Unsupported();
    public Task<string?> GetSourceAsync(string documentId, CancellationToken ct = default) => throw Unsupported();
    public Task<int> DeleteByIdAsync(string documentId, CancellationToken ct = default) => throw Unsupported();

    private static NotSupportedException Unsupported() => new("The evaluation store only supports SearchAsync.");
}
