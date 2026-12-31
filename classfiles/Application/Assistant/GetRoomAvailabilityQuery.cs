using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.RoomBlocks;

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

        var hotel = new[] { q.PropertyId };
        var rooms = await _db.GetCollection<BsonDocument>(MongoCollections.RoomCollection).Find(RoomAvailability.InUse(hotel)).ToListAsync(ct);
        var taken = await RoomAvailability.ReadTakenAsync(_db, hotel, q.CheckIn, q.CheckOut, ct: ct);

        return rooms
            .Select(r => new AvailableRoom(
                RoomAvailability.CodeOf(r), Text(r, "RoomName") ?? "", Text(r, "roomType"),
                Number(r, "capacity") is double c ? (int)c : null, Number(r, "pricePerNight")))
            .Where(r => r.RoomCode.Length > 0 && taken.IsFree(q.PropertyId, r.RoomCode))
            .OrderBy(r => r.RoomCode, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? Text(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsString ? v.AsString : null;

    private static double? Number(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToDouble() : null;
}
