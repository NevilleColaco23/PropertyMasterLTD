using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.PropertyAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Posts;
using PropertyMaster.Application.StaffMaster;

namespace PropertyMaster.Application.Notifications;

/// <summary>One notification in the bell's list.</summary>
public sealed record NotificationDto(
    string Id, string Kind, int PropertyId, string PropertyName, int PostId, int? CommentId,
    int ActorUserId, string ActorName, string? ActorFullName, string Snippet, DateTime CreatedAt, bool IsRead);

public sealed record NotificationsDto(long UnreadCount, List<NotificationDto> Items);

/// <summary>
/// The signed-in user's latest notifications from every property they still have active access to (a property they
/// lost access to drops out of the list and the count), with how many are unread.
/// </summary>
public sealed record GetMyNotificationsQuery(int Limit = 20) : IRequest<NotificationsDto>;

public sealed record MarkNotificationReadCommand(string Id) : IRequest<Unit>;

public sealed record MarkAllNotificationsReadCommand : IRequest<Unit>;

public class NotificationHandlers :
    IRequestHandler<GetMyNotificationsQuery, NotificationsDto>,
    IRequestHandler<MarkNotificationReadCommand, Unit>,
    IRequestHandler<MarkAllNotificationsReadCommand, Unit>
{
    private readonly INotificationStore _store;
    private readonly ICurrentUserService _currentUser;
    private readonly IMongoDatabase _db;
    private readonly IStaffDirectory? _staff;

    public NotificationHandlers(INotificationStore store, ICurrentUserService currentUser, IMongoDatabase db, IStaffDirectory? staff = null)
    {
        _store = store;
        _currentUser = currentUser;
        _db = db;
        _staff = staff;
    }

    public async Task<NotificationsDto> Handle(GetMyNotificationsQuery request, CancellationToken ct)
    {
        var userId = TeamFeedAccess.CurrentUserId(_currentUser);
        var propertyIds = await UserPropertyAccess.ForUserAsync(_db, userId, ct);
        var (items, unread) = await _store.ForUserAsync(userId, propertyIds.ToList(), request.Limit, ct);
        if (items.Count == 0) return new NotificationsDto(unread, new List<NotificationDto>());

        var propertyNames = (await _db.GetCollection<BsonDocument>(MongoCollections.PropertyCollection)
                .Find(Builders<BsonDocument>.Filter.In("_id", items.Select(i => i.PropertyId).Distinct()))
                .Project(Builders<BsonDocument>.Projection.Include("Name")).ToListAsync(ct))
            .Where(d => d["_id"].IsNumeric)
            .ToDictionary(d => d["_id"].ToInt32(), d => d.TryGetValue("Name", out var n) && n.IsString ? n.AsString : "");

        var staff = _staff == null
            ? new Dictionary<int, StaffProfile>()
            : await _staff.ForUsersAsync(items.Select(i => i.ActorUserId), ct);

        return new NotificationsDto(unread, items.Select(i => new NotificationDto(
            i.Id, i.Kind, i.PropertyId, propertyNames.GetValueOrDefault(i.PropertyId, ""), i.PostId, i.CommentId,
            i.ActorUserId, i.ActorName,
            staff.TryGetValue(i.ActorUserId, out var s) && !string.IsNullOrWhiteSpace(s.FullName) ? s.FullName : null,
            i.Snippet, i.CreatedAt, i.IsRead)).ToList());
    }

    public async Task<Unit> Handle(MarkNotificationReadCommand request, CancellationToken ct)
    {
        await _store.MarkReadAsync(TeamFeedAccess.CurrentUserId(_currentUser), request.Id, ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(MarkAllNotificationsReadCommand request, CancellationToken ct)
    {
        await _store.MarkAllReadAsync(TeamFeedAccess.CurrentUserId(_currentUser), ct);
        return Unit.Value;
    }
}
