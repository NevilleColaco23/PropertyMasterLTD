using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Guests;

namespace PropertyMaster.Application.Posts;

/// <summary>What can be attached to a Team Feed post. The type is decided from the bytes, never from the name or the type the browser claims.</summary>
public static class PostFileRules
{
    /// <summary>Per file. Photos are shrunk in the browser first, so most are far smaller; this mainly limits PDFs.</summary>
    public const int MaxBytes = 3 * 1024 * 1024;
    public const int MaxFilesPerPost = 4;

    /// <summary>Uploads that never became part of a post are removed after this long.</summary>
    public static readonly TimeSpan UnusedUploadLifetime = TimeSpan.FromHours(24);

    public static (string? ContentType, string? Error) Check(byte[] data)
    {
        if (data.Length == 0) return (null, "The file is empty");
        if (data.Length > MaxBytes) return (null, "The file is larger than 3 MB");
        var detected = GuestFileRules.DetectContentType(data);
        return detected == null ? (null, "Only photos (JPEG, PNG, WebP) and PDF files can be attached") : (detected, null);
    }
}

public sealed record PostFileInfo(string Id, string FileName, string ContentType, long Size);

public sealed record PostFileContent(string FileName, string ContentType, byte[] Data);

/// <summary>
/// Files attached to Team Feed posts, kept in the PostFiles collection. A file is uploaded first (by the author, in a
/// property) and then attached to the post that uses it; it is only ever served for that post.
/// </summary>
public interface IPostFileStore
{
    Task<PostFileInfo> AddAsync(int propertyId, int uploadedBy, string fileName, string contentType, byte[] data, CancellationToken ct);

    /// <summary>The user's own uploads in the property that are not attached to a post yet, among the given ids.</summary>
    Task<List<PostFileInfo>> FindUnattachedAsync(IReadOnlyCollection<string> fileIds, int propertyId, int uploadedBy, CancellationToken ct);

    Task AttachAsync(IReadOnlyCollection<string> fileIds, int postId, CancellationToken ct);

    Task<PostFileContent?> GetAsync(string fileId, int postId, CancellationToken ct);

    Task DeleteForPostAsync(int postId, CancellationToken ct);

    /// <summary>Removes the user's uploads that were never posted and are older than the cut-off.</summary>
    Task DeleteUnattachedAsync(int uploadedBy, DateTime olderThanUtc, CancellationToken ct);
}

public class MongoPostFileStore : IPostFileStore
{
    private readonly IMongoCollection<BsonDocument> _files;
    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public MongoPostFileStore(IMongoDatabase db) => _files = db.GetCollection<BsonDocument>(MongoCollections.PostFilesCollection);

    private static List<ObjectId> Ids(IEnumerable<string> ids)
        => ids.Select(id => ObjectId.TryParse(id, out var oid) ? oid : ObjectId.Empty).Where(oid => oid != ObjectId.Empty).ToList();

    private static PostFileInfo Info(BsonDocument d) => new(
        d["_id"].AsObjectId.ToString(), d["fileName"].AsString, d["contentType"].AsString, d["size"].ToInt64());

    private static readonly ProjectionDefinition<BsonDocument> WithoutData = Builders<BsonDocument>.Projection.Exclude("data");

    public async Task<PostFileInfo> AddAsync(int propertyId, int uploadedBy, string fileName, string contentType, byte[] data, CancellationToken ct)
    {
        var doc = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() }, { "propertyId", propertyId }, { "uploadedBy", uploadedBy }, { "postId", BsonNull.Value },
            { "fileName", GuestFileRules.SafeName(fileName) }, { "contentType", contentType }, { "size", data.LongLength },
            { "data", new BsonBinaryData(data) }, { "uploadedAt", DateTime.UtcNow }
        };
        await _files.InsertOneAsync(doc, cancellationToken: ct);
        return Info(doc);
    }

    public async Task<List<PostFileInfo>> FindUnattachedAsync(IReadOnlyCollection<string> fileIds, int propertyId, int uploadedBy, CancellationToken ct)
    {
        var docs = await _files
            .Find(F.And(F.In("_id", Ids(fileIds)), F.Eq("propertyId", propertyId), F.Eq("uploadedBy", uploadedBy), F.Eq("postId", BsonNull.Value)))
            .Project(WithoutData)
            .ToListAsync(ct);
        return docs.Select(Info).ToList();
    }

    public Task AttachAsync(IReadOnlyCollection<string> fileIds, int postId, CancellationToken ct)
        => _files.UpdateManyAsync(F.And(F.In("_id", Ids(fileIds)), F.Eq("postId", BsonNull.Value)),
            Builders<BsonDocument>.Update.Set("postId", postId), cancellationToken: ct);

    public async Task<PostFileContent?> GetAsync(string fileId, int postId, CancellationToken ct)
    {
        if (!ObjectId.TryParse(fileId, out var id)) return null;
        var doc = await _files.Find(F.And(F.Eq("_id", id), F.Eq("postId", postId))).FirstOrDefaultAsync(ct);
        return doc == null ? null : new PostFileContent(doc["fileName"].AsString, doc["contentType"].AsString, doc["data"].AsByteArray);
    }

    public Task DeleteForPostAsync(int postId, CancellationToken ct)
        => _files.DeleteManyAsync(F.Eq("postId", postId), ct);

    public Task DeleteUnattachedAsync(int uploadedBy, DateTime olderThanUtc, CancellationToken ct)
        => _files.DeleteManyAsync(F.And(F.Eq("uploadedBy", uploadedBy), F.Eq("postId", BsonNull.Value), F.Lt("uploadedAt", olderThanUtc)), ct);
}
