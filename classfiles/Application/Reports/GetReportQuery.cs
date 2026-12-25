using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Reports
{
    /// <summary>Runs one of the reports in <see cref="ReportCalculators.Catalog"/> over a date range for the chosen properties.</summary>
    public class GetReportQuery : IRequest<ReportResult>
    {
        public string ReportKey { get; init; } = "";
        public DateTime From { get; init; }
        public DateTime To { get; init; }

        /// <summary>Empty means no data, never every property.</summary>
        public List<int> PropertyIds { get; init; } = new();

        /// <summary>Revenue only: day, week or month.</summary>
        public string? GroupBy { get; init; }
    }

    public class GetReportQueryHandler : IRequestHandler<GetReportQuery, ReportResult>
    {
        private readonly IMongoDatabase _database;

        public GetReportQueryHandler(IMongoDatabase database) => _database = database;

        public async Task<ReportResult> Handle(GetReportQuery request, CancellationToken cancellationToken)
        {
            if (!ReportCalculators.Catalog.ContainsKey(request.ReportKey))
                throw new ArgumentException($"Unknown report '{request.ReportKey}'.");

            var from = request.From.Date;
            var to = request.To.Date;
            if (to < from) (from, to) = (to, from);

            // No property: the same report shape with nothing in it, without asking the database
            if (request.PropertyIds.Count == 0)
                return BuildReport(request, from, to, new List<ReportBooking>(), 0, new Dictionary<long, string>());

            var f = Builders<BsonDocument>.Filter;

            // Load from the start of the previous period of the same length, so the figures can be compared with it.
            // Anything that overlaps that span, or was cancelled in it, covers every report
            var loadFrom = ReportCalculators.PreviousPeriod(from, to).From;
            var filter = f.And(
                f.In("propertyId", request.PropertyIds),
                f.Or(
                    f.And(f.Lt("checkInDate", to.AddDays(1)), f.Gte("checkOutDate", loadFrom)),
                    f.And(f.Gte("cancelledAt", loadFrom), f.Lt("cancelledAt", to.AddDays(1))),
                    f.And(f.Gte("lastModified", loadFrom), f.Lt("lastModified", to.AddDays(1)), f.Eq("status", "cancelled"))));

            var docs = await _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection)
                .Find(filter).ToListAsync(cancellationToken);
            var bookings = docs.Select(ReportBooking.FromDocument).ToList();

            var guestNames = await LoadGuestNames(bookings.Select(b => b.GuestId).Distinct().ToList(), cancellationToken);
            var roomCount = request.ReportKey == "occupancy" ? await CountRooms(request.PropertyIds, cancellationToken) : 0;

            return BuildReport(request, from, to, bookings, roomCount, guestNames);
        }

        /// <summary>The report for the period, with the figures of the previous period next to it.</summary>
        private static ReportResult BuildReport(GetReportQuery request, DateTime from, DateTime to,
            List<ReportBooking> bookings, int roomCount, Dictionary<long, string> guestNames)
        {
            var previous = ReportCalculators.PreviousPeriod(from, to);
            var result = ReportCalculators.Build(request.ReportKey, from, to, request.GroupBy, bookings, roomCount, guestNames);
            var before = ReportCalculators.Build(request.ReportKey, previous.From, previous.To, request.GroupBy, bookings, roomCount, guestNames);
            ReportCalculators.AttachPrevious(result, before);
            return result;
        }

        private async Task<Dictionary<long, string>> LoadGuestNames(List<long> guestIds, CancellationToken ct)
        {
            var names = new Dictionary<long, string>();
            if (guestIds.Count == 0) return names;

            var guests = await _database.GetCollection<BsonDocument>("Guests")
                .Find(Builders<BsonDocument>.Filter.In("guestId", guestIds)).ToListAsync(ct);
            foreach (var g in guests)
            {
                var id = g.TryGetValue("guestId", out var v) && v.IsNumeric ? v.ToInt64() : 0;
                var first = Text(g, "firstName", "FirstName");
                var last = Text(g, "lastName", "LastName");
                names[id] = $"{first} {last}".Trim();
            }
            return names;
        }

        /// <summary>Active, not-deleted rooms of the chosen properties (same rules as the room list).</summary>
        private async Task<int> CountRooms(List<int> propertyIds, CancellationToken ct)
        {
            var f = Builders<BsonDocument>.Filter;
            var filter = f.And(
                f.Or(f.Eq("Active", true), f.Eq("isActive", true)),
                f.Ne("IsDeleted", true),
                f.Or(f.In("PropertyId", propertyIds), f.In("propertyId", propertyIds)));

            return (int)await _database.GetCollection<BsonDocument>(MongoCollections.RoomCollection)
                .CountDocumentsAsync(filter, cancellationToken: ct);
        }

        private static string Text(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && !v.IsBsonNull) return v.ToString() ?? "";
            return "";
        }
    }
}
