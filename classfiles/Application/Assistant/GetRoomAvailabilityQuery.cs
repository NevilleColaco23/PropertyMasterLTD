using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.RoomBlocks;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace PropertyMaster.Application.Assistant;

public sealed record AvailableRoom(string RoomCode, string RoomName, string? RoomType, int? Capacity, double? PricePerNight);

/// <summary>
/// The rooms of one property that are free for the nights from check-in to check-out: not booked (cancelled bookings
/// don't count) and not blocked for maintenance. The same rules as creating a booking. It does not check who is
/// asking: the caller (a controller or the assistant's tools) must already have limited the property to the user's own.
/// </summary>
public sealed record GetRoomAvailabilityQuery(int PropertyId, DateTime CheckIn, DateTime CheckOut) : IRequest<List<AvailableRoom>>;

public class GetRoomAvailabilityQueryHandler : IRequestHandler<GetRoomAvailabilityQuery, List<AvailableRoom>>
{
    private readonly IMongoDatabase _db;

    public GetRoomAvailabilityQueryHandler(IMongoDatabase db) => _db = db;

    public async Task<List<AvailableRoom>> Handle(GetRoomAvailabilityQuery q, CancellationToken ct)
    {
        if (q.CheckOut <= q.CheckIn) throw new InvalidOperationException("Check-out date must be after check-in date");

        var f = Builders<BsonDocument>.Filter;
        var rooms = await _db.GetCollection<BsonDocument>(MongoCollections.RoomCollection)
            .Find(f.And(f.Eq("PropertyId", q.PropertyId), f.Ne("IsDeleted", true), f.Ne("Active", false)))
            .ToListAsync(ct);

        var b = Builders<BookingEntity>.Filter;
        var booked = (await _db.GetCollection<BookingEntity>(MongoCollections.BookingsCollection)
                .Find(b.And(b.Eq(x => x.PropertyId, q.PropertyId), b.Ne(x => x.Status, "cancelled"),
                    b.Lt(x => x.CheckInDate, q.CheckOut), b.Gt(x => x.CheckOutDate, q.CheckIn)))
                .Project(x => x.RoomNumber).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var blocked = (await _db.GetCollection<BsonDocument>(MongoCollections.RoomBlocksCollection)
                .Find(f.And(f.Eq("propertyId", q.PropertyId), f.Ne("status", RoomBlockAvailability.Removed),
                    f.Lt("startDate", q.CheckOut), f.Gt("endDate", q.CheckIn)))
                .ToListAsync(ct))
            .Select(d => d.GetValue("roomNumber", "").ToString()!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return rooms
            .Select(r => new AvailableRoom(
                Text(r, "RoomCode") ?? "", Text(r, "RoomName") ?? "", Text(r, "roomType"),
                Number(r, "capacity") is double c ? (int)c : null, Number(r, "pricePerNight")))
            .Where(r => r.RoomCode.Length > 0 && !booked.Contains(r.RoomCode) && !blocked.Contains(r.RoomCode))
            .OrderBy(r => r.RoomCode, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? Text(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsString ? v.AsString : null;

    private static double? Number(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToDouble() : null;
}
