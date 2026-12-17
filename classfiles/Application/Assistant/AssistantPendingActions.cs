using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Assistant;

/// <summary>
/// A change (create or cancel a booking) the assistant has described to the user and is waiting for them to confirm.
/// The assistant's tools only ever stage these; nothing is changed until <see cref="AssistantActionGate"/> lets the
/// confirm step run. Stored in the database so it works across instances.
/// </summary>
public sealed record PendingAssistantAction(
    string Id, int UserId, string Kind, string PayloadJson, string Summary, string RequestId, DateTime ExpiresAt);

public static class AssistantActionKinds
{
    public const string CreateBooking = "createBooking";
    public const string CancelBooking = "cancelBooking";
}

public interface IAssistantPendingActions
{
    /// <summary>Stores the action for the user. A user has one waiting action at a time: a new one replaces the old.</summary>
    Task<PendingAssistantAction> StageAsync(int userId, string kind, string payloadJson, string summary, string requestId, CancellationToken ct = default);

    /// <summary>The user's waiting action (or the one with this id), if it has not expired. Does not remove it.</summary>
    Task<PendingAssistantAction?> PeekAsync(int userId, string? id, CancellationToken ct = default);

    /// <summary>Removes the action and returns it, once only (two confirmations can't both run it).</summary>
    Task<PendingAssistantAction?> TakeAsync(int userId, string id, CancellationToken ct = default);
}

public class MongoAssistantPendingActions : IAssistantPendingActions
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly IMongoCollection<BsonDocument> _col;
    private readonly TimeProvider _clock;

    public MongoAssistantPendingActions(IMongoDatabase db, TimeProvider clock)
    {
        _col = db.GetCollection<BsonDocument>(MongoCollections.AssistantPendingActionsCollection);
        _clock = clock;
    }

    public async Task<PendingAssistantAction> StageAsync(int userId, string kind, string payloadJson, string summary, string requestId, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var f = Builders<BsonDocument>.Filter;
        // One waiting action per user; also clears anything that has expired
        await _col.DeleteManyAsync(f.Or(f.Eq("userId", userId), f.Lt("expiresAt", now)), ct);

        var action = new PendingAssistantAction(Guid.NewGuid().ToString("N")[..8], userId, kind, payloadJson, summary, requestId, now + Lifetime);
        await _col.InsertOneAsync(new BsonDocument
        {
            { "_id", action.Id }, { "userId", userId }, { "kind", kind }, { "payload", payloadJson },
            { "summary", summary }, { "requestId", requestId }, { "createdAt", now }, { "expiresAt", action.ExpiresAt }
        }, cancellationToken: ct);
        return action;
    }

    public async Task<PendingAssistantAction?> PeekAsync(int userId, string? id, CancellationToken ct = default)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.And(f.Eq("userId", userId), f.Gt("expiresAt", _clock.GetUtcNow().UtcDateTime));
        if (!string.IsNullOrWhiteSpace(id)) filter = f.And(filter, f.Eq("_id", id.Trim()));
        var doc = await _col.Find(filter).SortByDescending(d => d["createdAt"]).FirstOrDefaultAsync(ct);
        return doc == null ? null : From(doc);
    }

    public async Task<PendingAssistantAction?> TakeAsync(int userId, string id, CancellationToken ct = default)
    {
        var f = Builders<BsonDocument>.Filter;
        var doc = await _col.FindOneAndDeleteAsync(
            f.And(f.Eq("_id", id), f.Eq("userId", userId), f.Gt("expiresAt", _clock.GetUtcNow().UtcDateTime)), cancellationToken: ct);
        return doc == null ? null : From(doc);
    }

    private static PendingAssistantAction From(BsonDocument d) => new(
        d["_id"].AsString, d["userId"].ToInt32(), d["kind"].AsString, d["payload"].AsString, d["summary"].AsString,
        d.GetValue("requestId", "").AsString, d["expiresAt"].ToUniversalTime());
}

/// <summary>
/// The rule that keeps the assistant from changing anything on its own: a staged action can only run in a LATER
/// request than the one that staged it, and only when that request carries the user's explicit confirmation (the
/// Confirm button's action id, or a plain "yes"). The model saying "the user confirmed" does not count.
/// </summary>
public static class AssistantActionGate
{
    private static readonly HashSet<string> Yes = new(StringComparer.OrdinalIgnoreCase)
    {
        "yes", "y", "yep", "yeah", "yes please", "yes confirm", "confirm", "confirmed", "i confirm", "ok", "okay",
        "ok confirm", "sure", "go ahead", "please go ahead", "do it", "please do", "yes go ahead", 
        "ja", "ja bitte", "bestätigt", "bestätigen", "ich bestätige", "mach das", "ja bestätigen"
    };

    public static bool IsExplicitConfirmation(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        // Letters, digits and single spaces only: "Yes, please!" and "yes please" are the same
        var text = string.Join(" ", new string(message.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return Yes.Contains(text);
    }

    public static bool CanRun(PendingAssistantAction action, AssistantTurnContext turn) =>
        action.RequestId != turn.RequestId
        && (string.Equals(turn.ConfirmActionId, action.Id, StringComparison.OrdinalIgnoreCase) || IsExplicitConfirmation(turn.LastUserMessage));
}
