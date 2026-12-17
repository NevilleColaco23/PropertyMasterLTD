using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Assistant;

/// <summary>
/// A change (create or cancel a booking) the assistant has described to the user and is waiting for them to confirm.
/// The assistant's tools only ever stage these; nothing is changed until <see cref="AssistantActionGate"/> lets the
/// confirm step run. Stored in the database so it works across instances.
///
/// A waiting action belongs to one user AND one conversation. The demo guest is one shared account, so the user id
/// alone would let one visitor confirm or cancel another visitor's action.
/// </summary>
public sealed record PendingAssistantAction(
    string Id, int UserId, string ConversationId, string Kind, string PayloadJson, string Summary, string RequestId, DateTime ExpiresAt);

public static class AssistantActionKinds
{
    public const string CreateBooking = "createBooking";
    public const string CancelBooking = "cancelBooking";
}

/// <summary>
/// The conversation id the chat panel makes when it starts (a random GUID, in memory only). It is not a secret and not
/// a login: it only keeps one visitor's waiting action apart from another's on the shared demo account.
/// </summary>
public static class AssistantConversation
{
    /// <summary>The id in one canonical form (lower-case GUID with dashes), or null when it is missing, not a GUID, or all zeros.</summary>
    public static string? Normalize(string? id) =>
        Guid.TryParse(id?.Trim(), out var guid) && guid != Guid.Empty ? guid.ToString("D") : null;
}

/// <summary>Waiting-action ids are random GUIDs (32 hex characters), so they cannot be guessed.</summary>
public static class AssistantActionId
{
    public static string New() => Guid.NewGuid().ToString("N");
}

public interface IAssistantPendingActions
{
    /// <summary>Stores the action for the user's conversation. A conversation has one waiting action at a time: a new one replaces the old.</summary>
    Task<PendingAssistantAction> StageAsync(int userId, string conversationId, string kind, string payloadJson, string summary, string requestId, CancellationToken ct = default);

    /// <summary>The conversation's waiting action (or the one with this id), if it has not expired. Does not remove it. Another conversation's action is never returned.</summary>
    Task<PendingAssistantAction?> PeekAsync(int userId, string conversationId, string? id, CancellationToken ct = default);

    /// <summary>Removes the action and returns it, once only (two confirmations can't both run it). Only for the same user AND conversation.</summary>
    Task<PendingAssistantAction?> TakeAsync(int userId, string conversationId, string id, CancellationToken ct = default);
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

    private static FilterDefinition<BsonDocument> Mine(int userId, string conversationId)
    {
        var f = Builders<BsonDocument>.Filter;
        return f.And(f.Eq("userId", userId), f.Eq("conversationId", conversationId));
    }

    public async Task<PendingAssistantAction> StageAsync(int userId, string conversationId, string kind, string payloadJson, string summary, string requestId, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var f = Builders<BsonDocument>.Filter;
        // One waiting action per conversation (other conversations' are left alone); also clears anything that has expired
        await _col.DeleteManyAsync(f.Or(Mine(userId, conversationId), f.Lt("expiresAt", now)), ct);

        var action = new PendingAssistantAction(AssistantActionId.New(), userId, conversationId, kind, payloadJson, summary, requestId, now + Lifetime);
        await _col.InsertOneAsync(new BsonDocument
        {
            { "_id", action.Id }, { "userId", userId }, { "conversationId", conversationId }, { "kind", kind }, { "payload", payloadJson },
            { "summary", summary }, { "requestId", requestId }, { "createdAt", now }, { "expiresAt", action.ExpiresAt }
        }, cancellationToken: ct);
        return action;
    }

    public async Task<PendingAssistantAction?> PeekAsync(int userId, string conversationId, string? id, CancellationToken ct = default)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.And(Mine(userId, conversationId), f.Gt("expiresAt", _clock.GetUtcNow().UtcDateTime));
        if (!string.IsNullOrWhiteSpace(id)) filter = f.And(filter, f.Eq("_id", id.Trim()));
        var doc = await _col.Find(filter).SortByDescending(d => d["createdAt"]).FirstOrDefaultAsync(ct);
        return doc == null ? null : From(doc);
    }

    public async Task<PendingAssistantAction?> TakeAsync(int userId, string conversationId, string id, CancellationToken ct = default)
    {
        var f = Builders<BsonDocument>.Filter;
        var doc = await _col.FindOneAndDeleteAsync(
            f.And(f.Eq("_id", id), Mine(userId, conversationId), f.Gt("expiresAt", _clock.GetUtcNow().UtcDateTime)), cancellationToken: ct);
        return doc == null ? null : From(doc);
    }

    private static PendingAssistantAction From(BsonDocument d) => new(
        d["_id"].AsString, d["userId"].ToInt32(), d.GetValue("conversationId", "").AsString, d["kind"].AsString, d["payload"].AsString,
        d["summary"].AsString, d.GetValue("requestId", "").AsString, d["expiresAt"].ToUniversalTime());
}

/// <summary>
/// The rule that keeps the assistant from changing anything on its own: a staged action can only run in a LATER
/// request than the one that staged it, and only when that request carries the user's explicit confirmation (the
/// Confirm button's action id, or a plain "yes"). The model saying "the user confirmed" does not count. (A "yes" only
/// ever reaches an action waiting in the same conversation: the store looks actions up by user and conversation.)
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

/// <summary>Throws away a waiting action (the chat panel's Cancel button). Only for the action's own user AND conversation; false when there is no such action.</summary>
public sealed record DiscardPendingActionCommand(int UserId, string? ConversationId, string ActionId) : IRequest<bool>;

public class DiscardPendingActionHandler : IRequestHandler<DiscardPendingActionCommand, bool>
{
    private readonly IAssistantPendingActions _pending;

    public DiscardPendingActionHandler(IAssistantPendingActions pending) => _pending = pending;

    public async Task<bool> Handle(DiscardPendingActionCommand request, CancellationToken ct)
    {
        var conversation = AssistantConversation.Normalize(request.ConversationId);
        return conversation != null && !string.IsNullOrWhiteSpace(request.ActionId) && request.UserId > 0
               && await _pending.TakeAsync(request.UserId, conversation, request.ActionId.Trim(), ct) != null;
    }
}
