using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MyWarehouse.Application.Dashboard.Queries
{
    /// <summary>
    /// Bookings saved without being confirmed (e.g. quick bookings from the Room Planner) that staff still need to complete.
    /// </summary>
    public class GetUnconfirmedBookingsQuery : IRequest<UnconfirmedBookingsResponse>
    {
        public int Limit { get; set; } = 10;
        public List<int> PropertyIds { get; set; } = new List<int>();
    }

    public class UnconfirmedBookingItem
    {
        public string BookingId { get; set; } = string.Empty;
        public string RoomNumber { get; set; } = string.Empty;
        public int PropertyId { get; set; }
        public string GuestName { get; set; } = string.Empty;
        public DateTime CheckInDate { get; set; }
        public DateTime CheckOutDate { get; set; }
        public int Nights { get; set; }
        /// <summary>Whole days from today to check-in; negative when the guest should already have arrived.</summary>
        public int DaysUntilCheckIn { get; set; }
    }

    public class UnconfirmedBookingsResponse
    {
        /// <summary>All unconfirmed bookings, not just the ones returned (the list is capped by Limit).</summary>
        public int Total { get; set; }
        public List<UnconfirmedBookingItem> Items { get; set; } = new List<UnconfirmedBookingItem>();
    }

    public class GetUnconfirmedBookingsQueryHandler : IRequestHandler<GetUnconfirmedBookingsQuery, UnconfirmedBookingsResponse>
    {
        private const string GuestsCollection = "Guests";

        private readonly IMongoDatabase _database;

        public GetUnconfirmedBookingsQueryHandler(IMongoDatabase database)
        {
            _database = database;
        }

        public async Task<UnconfirmedBookingsResponse> Handle(GetUnconfirmedBookingsQuery request, CancellationToken cancellationToken)
        {
            var response = new UnconfirmedBookingsResponse();
            var today = DateTime.UtcNow.Date;
            var limit = Math.Clamp(request.Limit, 1, 100);

            var f = Builders<BsonDocument>.Filter;
            var filters = new List<FilterDefinition<BsonDocument>>
            {
                f.Eq("isConfirmed", false),
                f.Gte("checkOutDate", today),          // stays that already ended are history, not a to-do
                BookingWidgetFilters.NotCancelled()
            };
            if (request.PropertyIds != null && request.PropertyIds.Any())
            {
                filters.Add(f.In("propertyId", request.PropertyIds));
            }
            var filter = f.And(filters);

            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            response.Total = (int)await bookings.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

            // Soonest check-in first: the most urgent (including overdue) come out on top
            var docs = await bookings.Find(filter)
                .SortBy(b => b["checkInDate"])
                .Limit(limit)
                .ToListAsync(cancellationToken);

            // One query for all the guests instead of one per booking
            var guestIds = docs
                .Where(d => d.TryGetValue("guestId", out var g) && g.IsNumeric)
                .Select(d => d["guestId"].ToInt64())
                .Distinct()
                .Select(id => (BsonValue)id)
                .ToList();

            var guestNames = new Dictionary<long, string>();
            if (guestIds.Count > 0)
            {
                var guests = await _database.GetCollection<BsonDocument>(GuestsCollection)
                    .Find(f.In("guestId", guestIds))
                    .ToListAsync(cancellationToken);
                foreach (var g in guests)
                {
                    if (!g.TryGetValue("guestId", out var id) || !id.IsNumeric) continue;
                    var name = $"{Str(g, "firstName")} {Str(g, "lastName")}".Trim();
                    guestNames[id.ToInt64()] = name;
                }
            }

            foreach (var d in docs)
            {
                var checkIn = Date(d, "checkInDate");
                var checkOut = Date(d, "checkOutDate");
                var guestId = d.TryGetValue("guestId", out var gid) && gid.IsNumeric ? gid.ToInt64() : 0;

                response.Items.Add(new UnconfirmedBookingItem
                {
                    BookingId = Str(d, "bookingId"),
                    RoomNumber = Str(d, "roomNumber"),
                    PropertyId = d.TryGetValue("propertyId", out var pid) && pid.IsNumeric ? pid.ToInt32() : 0,
                    GuestName = guestNames.TryGetValue(guestId, out var n) && n.Length > 0 ? n : "Guest",
                    CheckInDate = checkIn,
                    CheckOutDate = checkOut,
                    Nights = Math.Max(0, (int)(checkOut.Date - checkIn.Date).TotalDays),
                    DaysUntilCheckIn = (int)(checkIn.Date - today).TotalDays
                });
            }

            return response;
        }

        private static string Str(BsonDocument d, string key)
            => d.TryGetValue(key, out var v) && v.IsString ? v.AsString : string.Empty;

        private static DateTime Date(BsonDocument d, string key)
            => d.TryGetValue(key, out var v) && v.IsValidDateTime ? v.ToUniversalTime() : DateTime.MinValue;
    }
}
