using Microsoft.Extensions.Logging;

namespace PropertyMaster.Application.Assistant;

public interface IDocumentSearch
{
    /// <summary>The best matches of the question inside the given properties, above the minimum score. Empty when nothing is relevant.</summary>
    /// <exception cref="AssistantProviderException">The embedding provider is busy or unreachable.</exception>
    Task<IReadOnlyList<DocumentHit>> SearchAsync(IReadOnlyList<int> allowedPropertyIds, string question, CancellationToken ct = default);
}

public sealed class DocumentSearch : IDocumentSearch
{
    private readonly IEmbeddingService _embeddings;
    private readonly IDocumentChunkStore _store;
    private readonly DocumentOptions _options;
    private readonly ILogger<DocumentSearch> _log;

    public DocumentSearch(IEmbeddingService embeddings, IDocumentChunkStore store, DocumentOptions options, ILogger<DocumentSearch> log)
    {
        _embeddings = embeddings;
        _store = store;
        _options = options;
        _log = log;
    }

    public async Task<IReadOnlyList<DocumentHit>> SearchAsync(IReadOnlyList<int> allowedPropertyIds, string question, CancellationToken ct = default)
    {
        if (!_embeddings.IsConfigured || allowedPropertyIds.Count == 0 || string.IsNullOrWhiteSpace(question))
            return Array.Empty<DocumentHit>();

        var vector = (await _embeddings.EmbedAsync(new[] { question.Trim() }, ct)).FirstOrDefault();
        if (vector == null || vector.Length != DocumentOptions.EmbeddingDimensions) return Array.Empty<DocumentHit>();

        var hits = await _store.SearchAsync(vector, allowedPropertyIds, _embeddings.ModelName,
            Math.Clamp(_options.TopK, 1, 20), Math.Max(_options.NumCandidates, _options.TopK), ct);

        var kept = hits.Where(h => h.Score >= _options.MinScore).OrderByDescending(h => h.Score).ToList();

        // For tuning MinScore: the scores only, never the question or the text
        _log.LogInformation("Document search: {Returned} candidates, top scores [{Scores}], minimum {Min}, kept {Kept}",
            hits.Count, string.Join(", ", hits.OrderByDescending(h => h.Score).Take(5).Select(h => h.Score.ToString("0.000"))), _options.MinScore, kept.Count);
        return kept;
    }
}
