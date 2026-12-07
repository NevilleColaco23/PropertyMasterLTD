using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Notifications;

/// <summary>What a notification is about.</summary>
public static class NotificationKinds
{
    /// <summary>Someone @mentioned the user in a Team Feed post.</summary>
    public const string MentionInPost = "mention-post";

    /// <summary>Someone @mentioned the user in a comment on a Team Feed post.</summary>
    public const string MentionInComment = "mention-comment";
}

/// <summary>A notification as stored for its recipient.</summary>
public sealed record NotificationItem(
    string Id, string Kind, int PropertyId, int PostId, int? CommentId,
    int ActorUserId, string ActorName, string Snippet, DateTime CreatedAt, bool IsRead);

/// <summary>
/// In-app notifications (the bell in the top bar), kept in the Notifications collection. Each belongs to one user and is
/// only ever read or changed by that user.
/// </summary>
public interface INotificationStore
{
    /// <summary>
    /// Tells each recipient they were mentioned. Never throws: the post or comment is already saved, and a failed
    /// notification must not make it look as if it wasn't (the failure is logged).
    /// </summary>
    Task AddMentionsAsync(IReadOnlyCollection<int> recipientUserIds, int propertyId, int postId, int? commentId,
        int actorUserId, string actorName, string text, CancellationToken ct);

    /// <summary>The user's latest notifications in the given properties, newest first, and how many of them are unread.</summary>
    Task<(List<NotificationItem> Items, long UnreadCount)> ForUserAsync(int userId, IReadOnlyCollection<int> propertyIds, int limit, CancellationToken ct);

    /// <summary>Marks one of the user's own notifications as read; someone else's, or an unknown id, is ignored.</summary>
    Task MarkReadAsync(int userId, string notificationId, CancellationToken ct);

    Task MarkAllReadAsync(int userId, CancellationToken ct);

    /// <summary>Removes the notifications about a post (when the post is deleted).</summary>
    Task DeleteForPostAsync(int postId, CancellationToken ct);
}

public class MongoNotificationStore : INotificationStore
{
    /// <summary>How much of the post or comment text a notification shows.</summary>
    public const int SnippetLength = 140;

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
    private static int _indexesEnsured;

    private readonly IMongoCollection<BsonDocument> _notifications;
    private readonly ILogger<MongoNotificationStore>? _logger;

    public MongoNotificationStore(IMongoDatabase db, ILogger<MongoNotificationStore>? logger = null)
    {
        _notifications = db.GetCollection<BsonDocument>(MongoCollections.NotificationsCollection);
        _logger = logger;
    }

    /// <summary>The text shown in the notification: whitespace collapsed, cut at SnippetLength characters.</summary>
    public static string Snippet(string? text)
    {
        var flat = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= SnippetLength ? flat : flat[..(SnippetLength - 1)].TrimEnd() + "…";
    }

    public async Task AddMentionsAsync(IReadOnlyCollection<int> recipientUserIds, int propertyId, int postId, int? commentId,
        int actorUserId, string actorName, string text, CancellationToken ct)
    {
        var recipients = recipientUserIds.Where(id => id > 0 && id != actorUserId).Distinct().ToList();
        if (recipients.Count == 0) return;

        try
        {
            await EnsureIndexesAsync(ct);
            var now = DateTime.UtcNow;
            var snippet = Snippet(text);
            var docs = recipients.Select(userId => new BsonDocument
            {
                { "_id", ObjectId.GenerateNewId() },
                { "userId", userId },
                { "kind", commentId == null ? NotificationKinds.MentionInPost : NotificationKinds.MentionInComment },
                { "propertyId", propertyId },
                { "postId", postId },
                { "commentId", commentId is int c ? (BsonValue)c : BsonNull.Value },
                { "actorUserId", actorUserId },
                { "actorName", actorName ?? string.Empty },
                { "snippet", snippet },
                { "createdAt", now },
                { "readAt", BsonNull.Value }
            });
            await _notifications.InsertManyAsync(docs, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Could not save mention notifications for post {PostId} (comment {CommentId})", postId, commentId);
        }
    }

    public async Task<(List<NotificationItem> Items, long UnreadCount)> ForUserAsync(int userId, IReadOnlyCollection<int> propertyIds, int limit, CancellationToken ct)
    {
        if (userId <= 0 || propertyIds.Count == 0) return (new List<NotificationItem>(), 0);

        var mine = F.And(F.Eq("userId", userId), F.In("propertyId", propertyIds));
        var docs = await _notifications.Find(mine).Sort(Builders<BsonDocument>.Sort.Descending("createdAt"))
            .Limit(Math.Clamp(limit, 1, 100)).ToListAsync(ct);
        var unread = await _notifications.CountDocumentsAsync(F.And(mine, F.Eq("readAt", BsonNull.Value)), cancellationToken: ct);

        return (docs.Select(Item).ToList(), unread);
    }

    public async Task MarkReadAsync(int userId, string notificationId, CancellationToken ct)
    {
        if (!ObjectId.TryParse(notificationId, out var id)) return;
        await _notifications.UpdateOneAsync(
            F.And(F.Eq("_id", id), F.Eq("userId", userId), F.Eq("readAt", BsonNull.Value)),
            Builders<BsonDocument>.Update.Set("readAt", DateTime.UtcNow), cancellationToken: ct);
    }

    public async Task MarkAllReadAsync(int userId, CancellationToken ct)
        => await _notifications.UpdateManyAsync(
            F.And(F.Eq("userId", userId), F.Eq("readAt", BsonNull.Value)),
            Builders<BsonDocument>.Update.Set("readAt", DateTime.UtcNow), cancellationToken: ct);

    public async Task DeleteForPostAsync(int postId, CancellationToken ct)
        => await _notifications.DeleteManyAsync(F.Eq("postId", postId), ct);

    private static NotificationItem Item(BsonDocument d) => new(
        d["_id"].ToString()!,
        d.GetValue("kind", NotificationKinds.MentionInPost).ToString()!,
        d.GetValue("propertyId", 0).ToInt32(),
        d.GetValue("postId", 0).ToInt32(),
        d.TryGetValue("commentId", out var c) && c.IsNumeric ? c.ToInt32() : null,
        d.GetValue("actorUserId", 0).ToInt32(),
        d.GetValue("actorName", "").ToString()!,
        d.GetValue("snippet", "").ToString()!,
        d.TryGetValue("createdAt", out var at) && at.IsValidDateTime ? at.ToUniversalTime() : DateTime.MinValue,
        d.TryGetValue("readAt", out var read) && !read.IsBsonNull);

    /// <summary>The bell asks for one user's newest notifications every half minute: index that query (once per process).</summary>
    private async Task EnsureIndexesAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _indexesEnsured, 1) == 1) return;
        try
        {
            await _notifications.Indexes.CreateManyAsync(new[]
            {
                new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("userId").Descending("createdAt")),
                new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("postId"))
            }, ct);
        }
        catch (Exception ex)
        {
            _indexesEnsured = 0; // try again next time
            _logger?.LogWarning(ex, "Could not create the Notifications indexes");
        }
    }
}
