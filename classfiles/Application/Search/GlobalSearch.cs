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

        /// <summary>
        /// Guests whose name matches (each word in the first or last name), for following them to their bookings. Only
        /// the name: a user without Guest Master access must not be able to look up a guest by email or phone here.
        /// </summary>
        public static FilterDefinition<BsonDocument> GuestNames(string text)
        {
            var f = Builders<BsonDocument>.Filter;
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5)
                .Select(w => new BsonRegularExpression(Regex.Escape(w), "i"))
                .Select(p => f.Or(f.Regex("firstName", p), f.Regex("lastName", p)))
                .ToList();
            return words.Count == 0 ? f.Empty : f.And(words);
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

            // The two searches don't depend on each other: run them side by side, so the slower one sets the time
            var guestSearch = r.GuestPropertyIds.Count > 0 ? FindGuests(text, r.GuestPropertyIds, ct) : Task.FromResult(new List<GuestSearchHit>());
            var bookingSearch = r.BookingPropertyIds.Count > 0 ? FindBookings(text, r.BookingPropertyIds, ct) : Task.FromResult(new List<BookingSearchHit>());
            await Task.WhenAll(guestSearch, bookingSearch);

            return new GlobalSearchResult(await guestSearch, await bookingSearch);
        }

        private IMongoCollection<BsonDocument> Guests => _db.GetCollection<BsonDocument>(MongoCollections.GuestsCollection);

        private async Task<List<GuestSearchHit>> FindGuests(string text, IReadOnlyList<int> propertyIds, CancellationToken ct)
        {
            var byName = Builders<BsonDocument>.Sort.Ascending("firstName").Ascending("lastName").Ascending("guestId");
            var docs = await Guests.Find(Builders<BsonDocument>.Filter.And(GuestScope.Filter(propertyIds), GuestListFilter.Search(text)))
                .Sort(byName).Limit(GlobalSearchFilter.MaxPerKind).ToListAsync(ct);
            return docs.Select(d => new GuestSearchHit(GuestDoc.Long(d, "guestId"), FullName(d),
                GuestDoc.Text(d, "email") is { Length: > 0 } e ? e : GuestDoc.Text(d, "phoneNumber"))).ToList();
        }

        private async Task<List<BookingSearchHit>> FindBookings(string text, IReadOnlyList<int> propertyIds, CancellationToken ct)
        {
            var f = Builders<BsonDocument>.Filter;

            // Bookings only carry the guest id: find the guests whose name matches first (with their names, for the rows)
            var namedGuests = await Guests.Find(f.And(GuestScope.Filter(propertyIds), GlobalSearchFilter.GuestNames(text)))
                .Project(Builders<BsonDocument>.Projection.Include("guestId").Include("firstName").Include("lastName"))
                .Limit(GuestsForBookings).ToListAsync(ct);
            var names = NamesById(namedGuests);

            var bookings = await _db.GetCollection<BsonDocument>(MongoCollections.BookingsCollection)
                .Find(GlobalSearchFilter.Bookings(text, propertyIds, names.Keys))
                .Sort(Builders<BsonDocument>.Sort.Descending("checkInDate")).Limit(GlobalSearchFilter.MaxPerKind).ToListAsync(ct);

            // Only bookings found by id or room number can have a guest whose name we don't have yet
            var missing = bookings.Select(b => GuestDoc.Long(b, "guestId")).Where(id => id > 0 && !names.ContainsKey(id)).Distinct().ToList();
            if (missing.Count > 0)
            {
                var more = await Guests.Find(f.And(f.In("guestId", missing), f.In("propertyId", propertyIds)))
                    .Project(Builders<BsonDocument>.Projection.Include("guestId").Include("firstName").Include("lastName")).ToListAsync(ct);
                foreach (var (id, name) in NamesById(more)) names[id] = name;
            }

            return bookings.Select(b => new BookingSearchHit(GuestDoc.Text(b, "bookingId"),
                    names.TryGetValue(GuestDoc.Long(b, "guestId"), out var n) ? n : "",
                    GuestDoc.Text(b, "roomNumber"), GuestDoc.Date(b, "checkInDate"), GuestDoc.Date(b, "checkOutDate"),
                    GuestDoc.Text(b, "status") is { Length: > 0 } s ? s : "confirmed"))
                .Where(b => b.BookingId.Length > 0).ToList();
        }

        private static Dictionary<long, string> NamesById(IEnumerable<BsonDocument> guests) =>
            guests.GroupBy(g => GuestDoc.Long(g, "guestId")).Where(g => g.Key > 0).ToDictionary(g => g.Key, g => FullName(g.First()));

        private static string FullName(BsonDocument d) =>
            $"{GuestDoc.Text(d, "firstName")} {GuestDoc.Text(d, "lastName")}".Trim();
    }
}
