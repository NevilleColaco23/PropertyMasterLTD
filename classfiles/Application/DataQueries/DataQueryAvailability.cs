using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.RoomBlocks;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>
    /// The condition "Availability" of the rooms. The rules are those of <see cref="RoomAvailability"/>, which are also the
    /// availability search's: the bookings, blocks and rooms of the permitted hotels are read first and compared here, not
    /// in the database, whose text order takes "01" and "1" as the same. The query then gets the ids of the rooms.
    /// In a comparison's sentence {from} and {to} are days, and {nights} is their number with its word.
    /// </summary>
    public static class DataQueryAvailability
    {
        public const string Field = "availability";
        public const int MaxNights = 366;

        /// <summary>The column that says why a room is not free. The server adds it; it cannot be asked for.</summary>
        public const string ReasonColumn = "notFreeReason";

        private const string FreeRooms = "free rooms", TakenRoomsName = "booked or blocked rooms";
        private const string Booked = "booked", Blocked = "blocked", Both = "both";

        public static IReadOnlyList<DataComparison> Comparisons { get; } = new DataComparison[]
        {
            new("freeTonight", "is free tonight", ComparisonInput.None, "the room is free tonight ({from})") { Finds = FreeRooms },
            new("freeNextNights", "is free for the next N nights", ComparisonInput.Days, "the room is free for the next {nights} ({from} to {to})") { Finds = FreeRooms },
            new("freeBetween", "is free from ... to ...", ComparisonInput.Two, "the room is free from {from} to {to} ({nights})") { Finds = FreeRooms },
            new("notFreeTonight", "is not free tonight", ComparisonInput.None, "the room is not free tonight ({from})") { Finds = TakenRoomsName },
            new("notFreeNextNights", "is not free in the next N nights", ComparisonInput.Days, "the room is not free on at least one of the next {nights} ({from} to {to})") { Finds = TakenRoomsName },
            new("notFreeBetween", "is not free from ... to ...", ComparisonInput.Two, "the room is not free on at least one night from {from} to {to} ({nights})") { Finds = TakenRoomsName }
        };

        private static readonly DataField Reason = new(ReasonColumn, "Reason", DataFieldType.Choice, BsonNull.Value)
        {
            CanFilter = false, CanSort = false,
            Choices = new DataChoice[] { new(Booked, "Booked", Booked), new(Blocked, "Blocked", Blocked), new(Both, "Booked and blocked", Both) }
        };

        private static PlannedCondition? Of(DataQueryPlan plan) => plan.Conditions.FirstOrDefault(c => c.Field.Type == DataFieldType.Availability);

        private static bool AsksForFree(PlannedCondition condition) => condition.Comparison.StartsWith("free", StringComparison.Ordinal);

        /// <summary>A list of rooms that are not free gets the column with the reason.</summary>
        internal static DataQueryPlan WithReason(this DataQueryPlan plan) =>
            plan.Grouping == null && Of(plan) is { } condition && !AsksForFree(condition) ? plan with { Columns = plan.Columns.Append(Reason).ToList() } : plan;

        /// <summary>The day of check-in and of check-out.</summary>
        /// <param name="today">The user's own date: "tonight" begins there.</param>
        public static (DateTime CheckIn, DateTime CheckOut) StayOf(PlannedCondition condition, DateTime today) => condition.Comparison switch
        {
            "freeTonight" or "notFreeTonight" => (today, today.AddDays(1)),
            "freeNextNights" or "notFreeNextNights" => (today, today.AddDays(condition.Values[0].AsInt32)),
            "freeBetween" or "notFreeBetween" => (condition.Values[0].ToUniversalTime(), condition.Values[1].ToUniversalTime()),
            _ => throw new InvalidOperationException($"Comparison '{condition.Comparison}' is in the catalog but has no nights.")
        };

        /// <summary>The plan with the rooms its availability condition is true for. Unchanged when it has none.</summary>
        /// <param name="propertyIds">The permitted hotels: every read is limited to them.</param>
        /// <param name="timeLeft">What the next read may take.</param>
        internal static async Task<DataQueryPlan> WithRooms(IMongoDatabase database, DataQueryPlan plan, IReadOnlyCollection<int> propertyIds, Func<TimeSpan> timeLeft, CancellationToken ct)
        {
            if (Of(plan) is not { } condition) return plan;

            var (checkIn, checkOut) = StayOf(condition, plan.Today);
            var taken = await RoomAvailability.ReadTakenAsync(database, propertyIds, checkIn, checkOut, timeLeft, ct);
            using var cursor = await database.GetCollection<BsonDocument>(plan.DataSet.Collection).FindAsync(RoomAvailability.InUse(propertyIds),
                new FindOptions<BsonDocument> { Projection = new BsonDocument { { "PropertyId", 1 }, { "RoomCode", 1 } }, MaxTime = timeLeft() }, ct);

            var rooms = (await cursor.ToListAsync(ct)).Select(r => (Id: r["_id"], Hotel: r["PropertyId"].ToInt32(), Code: RoomAvailability.CodeOf(r)))
                .Where(r => r.Code.Length > 0)
                .Select(r => (r.Id, Why: (taken.IsBooked(r.Hotel, r.Code), taken.IsBlocked(r.Hotel, r.Code)) switch
                {
                    (true, true) => Both, (true, false) => Booked, (false, true) => Blocked, _ => null
                })).ToList();

            var free = AsksForFree(condition);
            var found = condition with { RoomIds = rooms.Where(r => r.Why == null == free).Select(r => r.Id).ToList() };
            return plan with
            {
                Conditions = plan.Conditions.Select(c => ReferenceEquals(c, condition) ? found : c).ToList(),
                Columns = plan.Columns.Select(c => c.Key == ReasonColumn ? c with { Expression = ReasonOf(rooms) } : c).ToList()
            };
        }

        private static BsonValue ReasonOf(IEnumerable<(BsonValue Id, string? Why)> rooms)
        {
            var branches = rooms.Where(r => r.Why != null).GroupBy(r => r.Why).Select(g => new BsonDocument
            {
                { "case", new BsonDocument("$in", new BsonArray { "$_id", new BsonArray(g.Select(r => r.Id)) }) }, { "then", g.Key }
            }).ToList();
            // $switch needs a branch. $literal: a plain null in $project is refused
            return branches.Count == 0 ? new BsonDocument("$literal", BsonNull.Value)
                : new BsonDocument("$switch", new BsonDocument { { "branches", new BsonArray(branches) }, { "default", BsonNull.Value } });
        }
    }
}
