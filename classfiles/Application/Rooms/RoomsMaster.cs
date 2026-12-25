using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Rooms;

/// <summary>
/// Who may use Rooms Master: a "read" or "write" permission on its menu (Menu Access Mapping), for the properties in
/// the user's PropertyAccessList. The same rule as Guest Master and Staff Master.
/// </summary>
public interface IRoomsMasterAccess
{
    Task<GuestAccess> ForUser(int userId, CancellationToken ct = default);
}

public class RoomsMasterAccess : IRoomsMasterAccess
{
    public const string MenuPath = "/propertyLanding/rooms-master";

    private readonly IMongoDatabase _db;

    private readonly ISystemAdminStore? _admins;
    private readonly TimeProvider? _clock;

    public RoomsMasterAccess(IMongoDatabase db, ISystemAdminStore? admins = null, TimeProvider? clock = null)
    {
        _db = db;
        _admins = admins;
        _clock = clock;
    }

    public async Task<GuestAccess> ForUser(int userId, CancellationToken ct = default)
    {
        if (userId <= 0) return GuestAccess.None;
        var f = Builders<BsonDocument>.Filter;
        var menus = await _db.GetCollection<BsonDocument>(MongoCollections.MenuCollection)
            .Find(f.Or(f.Eq("path", MenuPath), f.Eq("subItems.subPath", MenuPath))).ToListAsync(ct);
        var permissions = await _db.GetCollection<BsonDocument>(MongoCollections.MenuPermissionsCollection)
            .Find(f.Eq("UserId", userId)).ToListAsync(ct);
        var user = await _db.GetCollection<BsonDocument>(MongoCollections.UsersCollection)
            .Find(f.Eq("_id", userId)).FirstOrDefaultAsync(ct);
        return GuestMasterAccess.Decide(menus, permissions, user, await MenuPermissionRule.AsOfAsync(_admins, _clock, userId, ct));
    }
}

/// <param name="BookingCount">Bookings (not cancelled) made for this room's code. A room with bookings cannot be
/// deleted or have its code changed, because bookings point at rooms by code.</param>
public sealed record RoomMasterDto(
    int Id, int PropertyId, string RoomCode, string RoomName, string? RoomType, int? Capacity, double? PricePerNight,
    bool Active, long BookingCount);

/// <param name="RoomTypes">Room types already used at the property, offered as suggestions.</param>
public sealed record RoomsMasterListDto(int PropertyId, List<RoomMasterDto> Rooms, List<string> RoomTypes);

public enum RoomOutcome { Ok, NotFound, Invalid }

public sealed record RoomResult(RoomOutcome Outcome, string Message, RoomMasterDto? Room = null);

public sealed record GetRoomsMasterQuery(int PropertyId) : IRequest<RoomsMasterListDto>;

/// <summary>Creates a room (Id null) or changes one.</summary>
public sealed record SaveRoomCommand(
    int ActingUserId, int PropertyId, int? Id, string RoomCode, string RoomName, string? RoomType, int? Capacity,
    double? PricePerNight, bool Active) : IRequest<RoomResult>;

public sealed record DeleteRoomCommand(int ActingUserId, int PropertyId, int Id) : IRequest<RoomResult>;

/// <summary>
/// Rooms Master. Which property the user may work in is checked by the controller (the property must be in their
/// access); these handlers check the room belongs to that property. Rooms are written field by field, so fields this
/// screen does not know are kept.
/// </summary>
public class RoomsMasterHandlers :
    IRequestHandler<GetRoomsMasterQuery, RoomsMasterListDto>,
    IRequestHandler<SaveRoomCommand, RoomResult>,
    IRequestHandler<DeleteRoomCommand, RoomResult>
{
    public const int CodeMaxLength = 10;   // the booking form's room number allows 10 characters
    public const int NameMaxLength = 100;
    public const int TypeMaxLength = 50;
    public const int MaxCapacity = 50;

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
    private readonly IMongoDatabase _db;
    private readonly IUnitOfWork _unitOfWork;

    public RoomsMasterHandlers(IMongoDatabase db, IUnitOfWork unitOfWork)
    {
        _db = db;
        _unitOfWork = unitOfWork;
    }

    private IMongoCollection<BsonDocument> RoomsCol => _db.GetCollection<BsonDocument>(MongoCollections.RoomCollection);

    private static FilterDefinition<BsonDocument> LiveRoomsOf(int propertyId) =>
        F.And(F.Eq("PropertyId", propertyId), F.Ne("IsDeleted", true));

    public async Task<RoomsMasterListDto> Handle(GetRoomsMasterQuery request, CancellationToken ct)
    {
        var docs = await RoomsCol.Find(LiveRoomsOf(request.PropertyId)).ToListAsync(ct);
        var counts = await BookingCounts(request.PropertyId, docs.Select(d => Text(d, "RoomCode")).Where(c => c != ""), ct);

        var rooms = docs.Where(d => d["_id"].IsNumeric)
            .Select(d => ToDto(d, counts.TryGetValue(Text(d, "RoomCode").ToUpperInvariant(), out var n) ? n : 0))
            .OrderBy(r => r.RoomCode, NaturalComparer.Instance)
            .ToList();

        var types = rooms.Select(r => r.RoomType).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t).ToList();

        return new RoomsMasterListDto(request.PropertyId, rooms, types);
    }

    public async Task<RoomResult> Handle(SaveRoomCommand request, CancellationToken ct)
    {
        var code = (request.RoomCode ?? "").Trim();
        var name = (request.RoomName ?? "").Trim();
        var type = string.IsNullOrWhiteSpace(request.RoomType) ? null : request.RoomType.Trim();

        var error = Validate(code, name, type, request.Capacity, request.PricePerNight);
        if (error != null) return new RoomResult(RoomOutcome.Invalid, error);

        var live = await RoomsCol.Find(LiveRoomsOf(request.PropertyId)).ToListAsync(ct);
        if (live.Any(d => d["_id"].IsNumeric && d["_id"].ToInt32() != request.Id
                          && string.Equals(Text(d, "RoomCode"), code, StringComparison.OrdinalIgnoreCase)))
            return new RoomResult(RoomOutcome.Invalid, $"Room code \"{code}\" is already used at this property.");

        var now = DateTime.UtcNow;
        if (request.Id is not int id)
        {
            var room = await _unitOfWork.Rooms!.Add(new Domain.Property.Room(request.PropertyId, code, name, request.Active, "")
            {
                RoomType = type, Capacity = request.Capacity, PricePerNight = request.PricePerNight,
                CreatedAt = now, CreatedBy = request.ActingUserId
            }, ct);
            var created = await RoomsCol.Find(F.Eq("_id", room.Id)).FirstOrDefaultAsync(ct);
            return new RoomResult(RoomOutcome.Ok, $"Room {code} added.", created == null ? null : ToDto(created, 0));
        }

        var existing = live.FirstOrDefault(d => d["_id"].IsNumeric && d["_id"].ToInt32() == id);
        if (existing == null) return new RoomResult(RoomOutcome.NotFound, "That room was not found at this property.");

        var oldCode = Text(existing, "RoomCode");
        if (!string.Equals(oldCode, code, StringComparison.OrdinalIgnoreCase))
        {
            var used = (await BookingCounts(request.PropertyId, new[] { oldCode }, ct)).Values.Sum();
            if (used > 0)
                return new RoomResult(RoomOutcome.Invalid,
                    $"Room {oldCode} has {used} booking(s), which point at it by its code, so the code cannot be changed. You can still change its name and other details.");
        }

        var u = Builders<BsonDocument>.Update;
        var update = u.Combine(
            u.Set("RoomCode", code), u.Set("RoomName", name), u.Set("Active", request.Active),
            type == null ? u.Unset("roomType") : u.Set("roomType", type),
            request.Capacity is int cap ? u.Set("capacity", cap) : u.Unset("capacity"),
            request.PricePerNight is double price ? u.Set("pricePerNight", price) : u.Unset("pricePerNight"),
            u.Set("UpdatedAt", now), u.Set("UpdatedBy", request.ActingUserId));
        await RoomsCol.UpdateOneAsync(F.Eq("_id", id), update, cancellationToken: ct);

        var saved = await RoomsCol.Find(F.Eq("_id", id)).FirstOrDefaultAsync(ct);
        var count = (await BookingCounts(request.PropertyId, new[] { code }, ct)).Values.Sum();
        return new RoomResult(RoomOutcome.Ok, $"Room {code} saved.", ToDto(saved, count));
    }

    public async Task<RoomResult> Handle(DeleteRoomCommand request, CancellationToken ct)
    {
        var room = await RoomsCol.Find(F.And(F.Eq("_id", request.Id), LiveRoomsOf(request.PropertyId))).FirstOrDefaultAsync(ct);
        if (room == null) return new RoomResult(RoomOutcome.NotFound, "That room was not found at this property.");

        var code = Text(room, "RoomCode");
        var used = (await BookingCounts(request.PropertyId, new[] { code }, ct)).Values.Sum();
        if (used > 0)
            return new RoomResult(RoomOutcome.Invalid,
                $"Room {code} has {used} booking(s), so it cannot be deleted. Deactivate it instead: it then cannot be booked, and its bookings stay as they are.");

        var liveCount = await RoomsCol.CountDocumentsAsync(LiveRoomsOf(request.PropertyId), cancellationToken: ct);
        if (liveCount <= 1)
            return new RoomResult(RoomOutcome.Invalid, "A property needs at least one room, so its last room cannot be deleted.");

        // Soft delete, like the other masters: hidden everywhere (every room query skips IsDeleted), but kept for audit
        await RoomsCol.UpdateOneAsync(F.Eq("_id", request.Id), Builders<BsonDocument>.Update
            .Set("IsDeleted", true).Set("Active", false)
            .Set("DeletedAt", DateTime.UtcNow).Set("DeletedBy", request.ActingUserId), cancellationToken: ct);

        return new RoomResult(RoomOutcome.Ok, $"Room {code} deleted.");
    }

    /// <summary>The reason the values cannot be saved, or null when they are fine.</summary>
    public static string? Validate(string code, string name, string? type, int? capacity, double? price)
    {
        if (code.Length == 0) return "Enter a room code (the room number guests and bookings use, e.g. 101).";
        if (code.Length > CodeMaxLength) return $"The room code can be at most {CodeMaxLength} characters.";
        if (name.Length == 0) return "Enter a room name.";
        if (name.Length > NameMaxLength) return $"The room name can be at most {NameMaxLength} characters.";
        if (type != null && type.Length > TypeMaxLength) return $"The room type can be at most {TypeMaxLength} characters.";
        if (capacity is int c && (c < 1 || c > MaxCapacity)) return $"Sleeps must be between 1 and {MaxCapacity}.";
        if (price is double p && (double.IsNaN(p) || p < 0 || p > 1_000_000)) return "The nightly rate must be 0 or more.";
        return null;
    }

    /// <summary>Bookings that are not cancelled, per room code (upper-cased), at the property.</summary>
    private async Task<Dictionary<string, long>> BookingCounts(int propertyId, IEnumerable<string> codes, CancellationToken ct)
    {
        var wanted = codes.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (wanted.Count == 0) return new Dictionary<string, long>();

        var bookings = _db.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
        var filter = F.And(
            F.Eq("propertyId", propertyId),
            F.In("roomNumber", wanted.SelectMany(c => new[] { c, c.ToUpperInvariant(), c.ToLowerInvariant() }).Distinct()),
            F.Ne("status", BookingStatuses.Cancelled),
            F.Ne("IsDeleted", true));

        var groups = await bookings.Aggregate()
            .Match(filter)
            .Group(new BsonDocument { { "_id", new BsonDocument("$toUpper", "$roomNumber") }, { "n", new BsonDocument("$sum", 1) } })
            .ToListAsync(ct);

        return groups.Where(g => g["_id"].IsString).ToDictionary(g => g["_id"].AsString, g => g["n"].ToInt64());
    }

    private static RoomMasterDto ToDto(BsonDocument d, long bookings) => new(
        d["_id"].ToInt32(),
        d.TryGetValue("PropertyId", out var p) && p.IsNumeric ? p.ToInt32() : 0,
        Text(d, "RoomCode"),
        Text(d, "RoomName"),
        Field(d, "roomType") is { IsString: true } t && !string.IsNullOrWhiteSpace(t.AsString) ? t.AsString : null,
        Field(d, "capacity") is { IsNumeric: true } c ? (int)c.ToDouble() : null,
        Field(d, "pricePerNight") is { IsNumeric: true } r ? r.ToDouble() : null,
        d.TryGetValue("Active", out var a) && a.IsBoolean && a.AsBoolean,
        bookings);

    /// <summary>Optional fields may be stored camelCase or PascalCase (see RoomsController).</summary>
    private static BsonValue? Field(BsonDocument d, string name)
    {
        var pascal = char.ToUpperInvariant(name[0]) + name[1..];
        if (d.TryGetValue(name, out var v) && !v.IsBsonNull) return v;
        if (d.TryGetValue(pascal, out v) && !v.IsBsonNull) return v;
        return null;
    }

    private static string Text(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsString ? v.AsString : "";
}

/// <summary>Sorts "2" before "10" and "A2" before "A10".</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        x ??= ""; y ??= "";
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;
                var a = x[si..i].TrimStart('0'); var b = y[sj..j].TrimStart('0');
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                var c = string.CompareOrdinal(a, b);
                if (c != 0) return c;
            }
            else
            {
                var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
