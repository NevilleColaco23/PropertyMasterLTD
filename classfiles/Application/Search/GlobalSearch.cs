using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Guests;

namespace PropertyMaster.Application.Search
{
    public sealed record GuestSearchHit(long GuestId, string Name, string Detail);

    public sealed record BookingSearchHit(string BookingId, string GuestName, string RoomNumber, DateTime? CheckIn, DateTime? CheckOut, string Status);

    public sealed record GlobalSearchResult(List<GuestSearchHit> Guests, List<BookingSearchHit> Bookings)
    {
        public static readonly GlobalSearchResult Empty = new(new(), new());
    }

    /// <summary>
    /// The top bar's record search. The caller decides the properties: guests only from GuestPropertyIds (the user's
    /// Guest Master access), bookings only from BookingPropertyIds (the user's property access). An empty list
    /// searches nothing, never everything.
    /// </summary>
    public sealed record GlobalSearchQuery(string? Text, IReadOnlyList<int> GuestPropertyIds, IReadOnlyList<int> BookingPropertyIds)
        : IRequest<GlobalSearchResult>;

    /// <summary>The search filters, kept apart from the database so they can be tested.</summary>
    public static class GlobalSearchFilter
    {
        public const int MinLength = 2;
        public const int MaxPerKind = 5;

        /// <summary>The typed text, or null when it is too short to search.</summary>
        public static string? Normalise(string? text)
        {
            var t = (text ?? "").Trim();
            return t.Length < MinLength ? null : t.Length > 100 ? t[..100] : t;
        }

        /// <summary>
        /// Bookings of the given properties whose booking id or room number contains the text, or that belong to one of
        /// the given guests (those whose name matched). Typed text is never a pattern.
        /// </summary>
        public static FilterDefinition<BsonDocument> Bookings(string text, IReadOnlyList<int> propertyIds, IEnumerable<long> guestIds)
        {
            var f = Builders<BsonDocument>.Filter;
            var contains = new BsonRegularExpression(Regex.Escape(text), "i");
            var anyOf = new List<FilterDefinition<BsonDocument>> { f.Regex("bookingId", contains), f.Regex("roomNumber", contains) };
            var ids = guestIds.ToList();
            if (ids.Count > 0) anyOf.Add(f.In("guestId", ids));
            return f.And(f.In("propertyId", propertyIds), f.Or(anyOf));
        }
    }

    public class GlobalSearchQueryHandler : IRequestHandler<GlobalSearchQuery, GlobalSearchResult>
    {
        // How many name-matching guests a booking search follows to their bookings
        private const int GuestsForBookings = 50;

        private readonly IMongoDatabase _db;

        public GlobalSearchQueryHandler(IMongoDatabase db) => _db = db;

        public async Task<GlobalSearchResult> Handle(GlobalSearchQuery r, CancellationToken ct)
        {
            var text = GlobalSearchFilter.Normalise(r.Text);
            if (text == null || (r.GuestPropertyIds.Count == 0 && r.BookingPropertyIds.Count == 0)) return GlobalSearchResult.Empty;

            var f = Builders<BsonDocument>.Filter;
            var guests = _db.GetCollection<BsonDocument>(MongoCollections.GuestsCollection);
            var byName = Builders<BsonDocument>.Sort.Ascending("firstName").Ascending("lastName").Ascending("guestId");

            var guestHits = new List<GuestSearchHit>();
            if (r.GuestPropertyIds.Count > 0)
            {
                var docs = await guests.Find(f.And(GuestScope.Filter(r.GuestPropertyIds), GuestListFilter.Search(text)))
                    .Sort(byName).Limit(GlobalSearchFilter.MaxPerKind).ToListAsync(ct);
                guestHits = docs.Select(d => new GuestSearchHit(GuestDoc.Long(d, "guestId"), FullName(d),
                    GuestDoc.Text(d, "email") is { Length: > 0 } e ? e : GuestDoc.Text(d, "phoneNumber"))).ToList();
            }

            var bookingHits = new List<BookingSearchHit>();
            if (r.BookingPropertyIds.Count > 0)
            {
                // Bookings only carry the guest id: find the guests whose name matches first
                var namedGuests = await guests.Find(f.And(GuestScope.Filter(r.BookingPropertyIds), GuestListFilter.Search(text)))
                    .Project(Builders<BsonDocument>.Projection.Include("guestId")).Limit(GuestsForBookings).ToListAsync(ct);

                var bookings = await _db.GetCollection<BsonDocument>(MongoCollections.BookingsCollection)
                    .Find(GlobalSearchFilter.Bookings(text, r.BookingPropertyIds, namedGuests.Select(g => GuestDoc.Long(g, "guestId"))))
                    .Sort(Builders<BsonDocument>.Sort.Descending("checkInDate")).Limit(GlobalSearchFilter.MaxPerKind).ToListAsync(ct);

                var bookedGuestIds = bookings.Select(b => GuestDoc.Long(b, "guestId")).Where(id => id > 0).Distinct().ToList();
                var names = bookedGuestIds.Count == 0 ? new Dictionary<long, string>()
                    : (await guests.Find(f.And(f.In("guestId", bookedGuestIds), f.In("propertyId", r.BookingPropertyIds))).ToListAsync(ct))
                        .GroupBy(g => GuestDoc.Long(g, "guestId")).ToDictionary(g => g.Key, g => FullName(g.First()));

                bookingHits = bookings.Select(b => new BookingSearchHit(GuestDoc.Text(b, "bookingId"),
                    names.TryGetValue(GuestDoc.Long(b, "guestId"), out var n) ? n : "",
                    GuestDoc.Text(b, "roomNumber"), GuestDoc.Date(b, "checkInDate"), GuestDoc.Date(b, "checkOutDate"),
                    GuestDoc.Text(b, "status") is { Length: > 0 } s ? s : "confirmed"))
                    .Where(b => b.BookingId.Length > 0).ToList();
            }

            return new GlobalSearchResult(guestHits, bookingHits);
        }

        private static string FullName(BsonDocument d) =>
            $"{GuestDoc.Text(d, "firstName")} {GuestDoc.Text(d, "lastName")}".Trim();
    }
}
