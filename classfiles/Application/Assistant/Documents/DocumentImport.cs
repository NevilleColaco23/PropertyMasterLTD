using System.Text.RegularExpressions;
using MediatR;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;

namespace PropertyMaster.Application.Assistant;

public enum DocumentImportStatus { Imported, Invalid, Forbidden, EmbeddingsNotConfigured, ProviderUnavailable }

public sealed record DocumentImportResult(
    DocumentImportStatus Status, string Message, string? DocumentId = null,
    int Chunks = 0, int Embedded = 0, int Reused = 0, int Removed = 0);

/// <summary>Imports (or re-imports) one Markdown or plain text document into a property.</summary>
public sealed record ImportDocumentCommand(AssistantCaller Caller, int PropertyId, string? DocumentKey, string? Title, string? Language, string? Content)
    : IRequest<DocumentImportResult>;

public enum DocumentListStatus { Ok, Forbidden }

public sealed record DocumentListResult(DocumentListStatus Status, string Message, IReadOnlyList<DocumentSummary> Documents);

/// <summary>Lists the documents of one property (details only). Same access rule as import and delete.</summary>
public sealed record ListDocumentsQuery(AssistantCaller Caller, int PropertyId) : IRequest<DocumentListResult>;

public enum DocumentDownloadStatus { Ok, NotFound, Forbidden }

/// <summary>Rebuilt is true when the uploaded text was not kept and Content was put together from the stored chunks.</summary>
public sealed record DocumentDownloadResult(DocumentDownloadStatus Status, string Message, string FileName = "", string Content = "", bool Rebuilt = false);

/// <summary>The text of one document, to save as a file. Same access rule as import and delete.</summary>
public sealed record DownloadDocumentQuery(AssistantCaller Caller, string? DocumentId) : IRequest<DocumentDownloadResult>;

public enum DocumentDeleteStatus { Deleted, NotFound, Forbidden }

public sealed record DocumentDeleteResult(DocumentDeleteStatus Status, string Message, int RemovedChunks = 0);

public sealed record DeleteDocumentCommand(AssistantCaller Caller, string? DocumentId) : IRequest<DocumentDeleteResult>;

public sealed class DocumentImportHandler :
    IRequestHandler<ImportDocumentCommand, DocumentImportResult>,
    IRequestHandler<DeleteDocumentCommand, DocumentDeleteResult>,
    IRequestHandler<ListDocumentsQuery, DocumentListResult>,
    IRequestHandler<DownloadDocumentQuery, DocumentDownloadResult>
{
    private const int EmbedBatchSize = 16;
    private static readonly Regex KeyPattern = new("^[a-z0-9][a-z0-9_-]{0,79}$", RegexOptions.Compiled);
    private static readonly Regex LanguagePattern = new("^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})?$", RegexOptions.Compiled);

    private readonly IDocumentWriteAccess _access;
    private readonly IDocumentChunkStore _store;
    private readonly IEmbeddingService _embeddings;
    private readonly DocumentOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<DocumentImportHandler> _log;

    public DocumentImportHandler(IDocumentWriteAccess access, IDocumentChunkStore store, IEmbeddingService embeddings,
        DocumentOptions options, TimeProvider clock, ILogger<DocumentImportHandler> log)
    {
        _access = access;
        _store = store;
        _embeddings = embeddings;
        _options = options;
        _clock = clock;
        _log = log;
    }

    public async Task<DocumentImportResult> Handle(ImportDocumentCommand request, CancellationToken ct)
    {
        if (request.Caller.IsDemoGuest) return Refuse(DocumentAccessResult.DemoGuest);

        var key = request.DocumentKey?.Trim().ToLowerInvariant() ?? "";
        var title = request.Title?.Trim() ?? "";
        var language = request.Language?.Trim().ToLowerInvariant() ?? "";
        var content = request.Content ?? "";

        var access = await _access.CheckAsync(request.Caller, request.PropertyId, ct);
        if (access != DocumentAccessResult.Allowed) return Refuse(access);

        if (!KeyPattern.IsMatch(key)) return Invalid("documentKey must be 1 to 80 characters: lower case letters, digits, '-' or '_'.");
        if (title.Length is 0 or > 200) return Invalid("title is required (up to 200 characters).");
        if (!LanguagePattern.IsMatch(language)) return Invalid("language must be a language code such as 'de' or 'en'.");
        if (string.IsNullOrWhiteSpace(content)) return Invalid("content is empty.");
        if (content.Length > _options.MaxContentChars) return Invalid($"content is longer than {_options.MaxContentChars} characters.");

        var drafts = DocumentChunker.Split(title, content, _options.ChunkSize, _options.ChunkOverlap);
        if (drafts.Count == 0) return Invalid("content has no text.");
        if (drafts.Count > _options.MaxChunksPerDocument) return Invalid($"the document makes {drafts.Count} chunks; the most allowed is {_options.MaxChunksPerDocument}.");

        // An embedding is reused only when the hash of the embedded text AND the embedding model are the same
        var existing = await _store.GetByKeyAsync(request.PropertyId, key, ct);
        var documentId = existing.FirstOrDefault()?.DocumentId ?? Guid.NewGuid().ToString("N");
        var model = _embeddings.ModelName;
        var reusable = existing
            .Where(c => c.EmbeddingModel == model && c.Embedding.Length == DocumentOptions.EmbeddingDimensions)
            .GroupBy(c => c.ContentHash).ToDictionary(g => g.Key, g => g.First().Embedding);

        var missing = drafts.Where(d => !reusable.ContainsKey(d.ContentHash)).ToList();
        var fresh = new Dictionary<string, float[]>();
        if (missing.Count > 0)
        {
            if (!_embeddings.IsConfigured)
            {
                _log.LogWarning("Document import refused, embeddings not configured: {Reason}", _embeddings.NotConfiguredReason);
                return new DocumentImportResult(DocumentImportStatus.EmbeddingsNotConfigured, $"Embeddings are not configured: {_embeddings.NotConfiguredReason}. New or changed text cannot be imported.");
            }
            try
            {
                var distinct = missing.GroupBy(d => d.ContentHash).Select(g => g.First()).ToList();
                for (var i = 0; i < distinct.Count; i += EmbedBatchSize)
                {
                    var batch = distinct.Skip(i).Take(EmbedBatchSize).ToList();
                    var vectors = await _embeddings.EmbedAsync(batch.Select(b => b.EmbeddedText).ToList(), ct);
                    if (vectors.Count != batch.Count || vectors.Any(v => v.Length != DocumentOptions.EmbeddingDimensions))
                        return new DocumentImportResult(DocumentImportStatus.ProviderUnavailable, $"The embedding service returned an unexpected result (expected {DocumentOptions.EmbeddingDimensions} numbers per text).");
                    for (var j = 0; j < batch.Count; j++) fresh[batch[j].ContentHash] = vectors[j];
                }
            }
            catch (AssistantProviderException ex)
            {
                _log.LogWarning(ex, "Embedding provider {Failure} during a document import", ex.Failure);
                return new DocumentImportResult(DocumentImportStatus.ProviderUnavailable, ex.Message);
            }
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var chunks = drafts.Select(d => new DocumentChunk
        {
            Id = ObjectId.GenerateNewId(),
            PropertyId = request.PropertyId,
            DocumentId = documentId,
            DocumentKey = key,
            DocumentTitle = title,
            SectionHeading = d.Section,
            Language = language,
            ChunkIndex = d.Index,
            Text = d.Text,
            Embedding = reusable.TryGetValue(d.ContentHash, out var old) ? old : fresh[d.ContentHash],
            EmbeddingModel = model,
            ContentHash = d.ContentHash,
            ImportedAt = now,
            ImportedBy = request.Caller.UserId
        }).ToList();

        await _store.ReplaceAsync(request.PropertyId, key, chunks, ct);
        await _store.SaveSourceAsync(request.PropertyId, documentId, content, ct);

        var newHashes = drafts.Select(d => d.ContentHash).ToHashSet();
        var removed = existing.Count(c => !newHashes.Contains(c.ContentHash));
        var embedded = drafts.Count(d => fresh.ContainsKey(d.ContentHash) && !reusable.ContainsKey(d.ContentHash));
        return new DocumentImportResult(DocumentImportStatus.Imported, "The document was imported.", documentId, chunks.Count, embedded, chunks.Count - embedded, removed);
    }

    public async Task<DocumentDeleteResult> Handle(DeleteDocumentCommand request, CancellationToken ct)
    {
        if (request.Caller.IsDemoGuest) return new DocumentDeleteResult(DocumentDeleteStatus.Forbidden, Message(DocumentAccessResult.DemoGuest));
        if (string.IsNullOrWhiteSpace(request.DocumentId)) return new DocumentDeleteResult(DocumentDeleteStatus.NotFound, "Document not found.");

        // Access is judged on the property the document is STORED under, never on anything the client sends
        var stored = await _store.FindByIdAsync(request.DocumentId.Trim(), ct);
        if (stored == null) return new DocumentDeleteResult(DocumentDeleteStatus.NotFound, "Document not found.");

        var access = await _access.CheckAsync(request.Caller, stored.PropertyId, ct);
        if (access != DocumentAccessResult.Allowed) return new DocumentDeleteResult(DocumentDeleteStatus.Forbidden, Message(access));

        var removed = await _store.DeleteByIdAsync(stored.DocumentId, ct);
        return new DocumentDeleteResult(DocumentDeleteStatus.Deleted, "The document was deleted.", removed);
    }

    public async Task<DocumentListResult> Handle(ListDocumentsQuery request, CancellationToken ct)
    {
        // Listing is for managing, so it takes the same access as import and delete (checked against the database, not the request)
        var access = await _access.CheckAsync(request.Caller, request.PropertyId, ct);
        if (access != DocumentAccessResult.Allowed)
            return new DocumentListResult(DocumentListStatus.Forbidden, Message(access), Array.Empty<DocumentSummary>());
        return new DocumentListResult(DocumentListStatus.Ok, "", await _store.ListByPropertyAsync(request.PropertyId, ct));
    }

    public async Task<DocumentDownloadResult> Handle(DownloadDocumentQuery request, CancellationToken ct)
    {
        if (request.Caller.IsDemoGuest) return new DocumentDownloadResult(DocumentDownloadStatus.Forbidden, "The demo login cannot download documents.");
        var notFound = new DocumentDownloadResult(DocumentDownloadStatus.NotFound, "Document not found.");
        if (string.IsNullOrWhiteSpace(request.DocumentId)) return notFound;

        // As for delete: access is judged on the property the document is STORED under
        var stored = await _store.FindByIdAsync(request.DocumentId.Trim(), ct);
        if (stored == null) return notFound;

        var access = await _access.CheckAsync(request.Caller, stored.PropertyId, ct);
        if (access != DocumentAccessResult.Allowed) return new DocumentDownloadResult(DocumentDownloadStatus.Forbidden, Message(access));

        var source = await _store.GetSourceAsync(stored.DocumentId, ct);
        var content = source ?? DocumentChunker.Join(stored.Title, await _store.GetByKeyAsync(stored.PropertyId, stored.DocumentKey, ct));
        return new DocumentDownloadResult(DocumentDownloadStatus.Ok, "", stored.DocumentKey + ".md", content, source == null);
    }

    private static DocumentImportResult Invalid(string message) => new(DocumentImportStatus.Invalid, message);

    private static DocumentImportResult Refuse(DocumentAccessResult access) => new(DocumentImportStatus.Forbidden, Message(access));

    public static string Message(DocumentAccessResult access) => access switch
    {
        DocumentAccessResult.DemoGuest => "The demo login cannot import or delete documents.",
        DocumentAccessResult.NoWritePermission => "You need write access to Property Master to manage documents.",
        DocumentAccessResult.NoPropertyAccess => "You do not have access to this property.",
        DocumentAccessResult.DemoPropertyNeedsAdmin => "Only a system admin can manage the demo property's documents.",
        _ => ""
    };
}
