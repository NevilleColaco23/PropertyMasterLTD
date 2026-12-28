using System.Globalization;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.DataQueries;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>"Only the first N" of the Query Builder.</summary>
    public class DataQueryLimitTests
    {
        private static readonly string[] AllPages = { "query-builder", "bookingsReport", "guest-master", "rooms-master" };
        private static readonly Dictionary<int, string> Hotels = new() { [5] = "Sea View", [7] = "Alpine Lodge" };
        private const long Phone = 50000000000000003, Ota = 50000000000000004, WalkIn = 50000000000000002;

        private static JsonElement? Json(object? value) => value == null ? null : JsonSerializer.SerializeToElement(value);

        private static DataQueryRequest List(object? limit, string? sort = null, string direction = "asc", int page = 1, int pageSize = 25, string dataSet = "bookings", params string[] columns) => new()
        {
            DataSet = dataSet, Columns = (columns.Length == 0 ? new[] { "room", "totalPrice" } : columns).ToList()!, SortField = sort, SortDirection = direction,
            Limit = Json(limit), Page = page, PageSize = pageSize
        };

        private static DataQueryRequest Groups(object? limit, string by, string total, string? sort = null, string direction = "asc", string? period = null, string dataSet = "bookings") => new()
        {
            DataSet = dataSet, GroupBy = by.Split(',').Select(f => (DataQueryGroup?)new DataQueryGroup { Field = f, By = period }).ToList(),
            Totals = total.Split(',').Select(t => t.Split(':')).Select(t => (DataQueryTotal?)new DataQueryTotal { Kind = t[0], Field = t.ElementAtOrDefault(1) }).ToList(),
            SortField = sort, SortDirection = direction, Limit = Json(limit)
        };

        private static RunDataQuery Query(DataQueryRequest request) => new(request, AllPages, new[] { 5, 7 }, new[] { 5, 7 });
        private static Task<DataQueryResult> Run(DataQueryRequest request, params BsonDocument[] documents) =>
            new DataQueryHandlers(PipelineRunner.Database(documents)).Handle(Query(request), default);
        private static Task<DataQueryExport> File(DataQueryRequest request, params BsonDocument[] documents) =>
            new DataQueryHandlers(PipelineRunner.Database(documents)).Handle(new ExportDataQuery(Query(request)), default);
        private static string[] Lines(DataQueryExport file) => file.Csv.TrimEnd('\r', '\n').Split("\r\n").Skip(1).ToArray();

        private static BsonDocument Booking(int id, double total, string? currency = "EUR", long source = WalkIn, int month = 1) => new()
        {
            { "_id", id }, { "propertyId", 5 }, { "roomCode", $"R{id}" }, { "roomId", id }, { "totalPrice", total }, { "currency", currency is null ? BsonNull.Value : currency },
            { "bookingSourceId", source }, { "bookingId", (long)id }, { "checkInDate", new DateTime(2026, month, 1, 0, 0, 0, DateTimeKind.Utc) }
        };

        private static BsonDocument Room(int id, int hotel, double? rate) => new()
        {
            { "_id", id }, { "PropertyId", hotel }, { "RoomCode", $"R{id}" }, { "roomType", id % 2 == 0 ? "Double" : "Single" }, { "pricePerNight", rate is null ? BsonNull.Value : rate }
        };

        private static string[] Rows(DataQueryResult result, params string[] keys) =>
            result.Rows.Select(r => string.Join(" ", keys.Select(k => Convert.ToString(r[k], CultureInfo.InvariantCulture) is { Length: > 0 } text ? text : "-"))).ToArray();

        // ----- What is accepted -----

        [Theory]
        [InlineData(1)]
        [InlineData(1000)]
        [InlineData(null)]
        public void From1To1000_OrNothing(int? limit) =>
            Assert.Equal(limit, DataQueryValidator.Validate(List(limit), Set("bookings"), DateTime.UtcNow).Limit);

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("1001")]
        [InlineData("2.5")]
        [InlineData("99999999999999")]
        [InlineData("\"2\"")]
        [InlineData("\"\"")]
        [InlineData("true")]
        [InlineData("[2]")]
        [InlineData("{}")]
        public void AnythingElse_IsRefused_WithAClearMessage(string limit)
        {
            // As the API reads it: a wrong type must not become an error of the JSON reader
            var request = JsonSerializer.Deserialize<DataQueryRequest>($$"""{"dataSet":"bookings","columns":["room"],"limit":{{limit}}}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var refused = Assert.Throws<InputValidationException>(() => DataQueryValidator.Validate(request, Set("bookings"), DateTime.UtcNow));
            Assert.Equal("Show only the first: enter a whole number from 1 to 1000.", refused.Errors["limit"][0]);
        }

        [Fact]
        public void NullInTheJson_MeansNoLimit() => Assert.Null(DataQueryValidator.Validate(
            JsonSerializer.Deserialize<DataQueryRequest>("""{"dataSet":"bookings","columns":["room"],"limit":null}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!, Set("bookings"), DateTime.UtcNow).Limit);

        private static DataSetDefinition Set(string key) => DataQueryCatalog.ForUser(DataQueryCatalog.Find(key)!, AllPages, Hotels);

        // ----- In the database, after the scope, the conditions and the order -----

        [Fact]
        public void TheLimit_ComesAfterTheOrder_AndBeforeThePage()
        {
            var plan = DataQueryValidator.Validate(List(30, "checkIn", "desc", page: 2), Set("bookings"), DateTime.UtcNow);
            var stages = DataQueryPipeline.BuildFirst(plan, new[] { 5, 7 }, 25, 25);

            Assert.Equal(new BsonDocument("propertyId", new BsonDocument("$in", new BsonArray { 5, 7 })), stages[0]["$match"]);
            var rows = stages[^1]["$facet"]["rows"].AsBsonArray;
            Assert.Equal(new[] { "$sort", "$limit", "$skip", "$limit" }, rows.Select(s => s.AsBsonDocument.GetElement(0).Name));
            Assert.Equal((30, 25), (rows[1]["$limit"].ToInt32(), rows[2]["$skip"].ToInt32()));
        }

        [Fact]
        public async Task WithoutALimit_TheQueryIsAsBefore()
        {
            var asked = new List<List<BsonDocument>>();
            var result = await new DataQueryHandlers(PipelineRunner.Database((p, _) => asked.Add(p), Booking(1, 5), Booking(2, 7))).Handle(Query(List(null, "totalPrice")), default);

            Assert.Equal((2L, (long?)null, (string?)null), (result.Total, result.Matching, result.LimitedPer));
            var plan = DataQueryValidator.Validate(List(null, "totalPrice"), Set("bookings"), DateTime.UtcNow);
            Assert.Equal(DataQueryPipeline.Build(plan, new[] { 5, 7 }), Assert.Single(asked));
            Assert.DoesNotContain("_blank", asked[0].ToJson());
        }

        [Fact]
        public async Task Total_Pages_AndTheFile_RespectIt()
        {
            var bookings = Enumerable.Range(1, 57).Select(i => Booking(i, i)).ToArray();

            var two = await Run(List(2, "checkIn"), bookings);
            Assert.Equal((2L, 57L, 2), (two.Total, two.Matching, two.Rows.Count));
            Assert.Empty((await Run(List(2, "checkIn", page: 2), bookings)).Rows);
            var file = await File(List(2, "checkIn"), bookings);
            Assert.Equal((2, 2, false), (file.Rows, Lines(file).Length, file.HasMore));

            var second = await Run(List(30, "checkIn", page: 2), bookings);
            Assert.Equal((30L, 5), (second.Total, second.Rows.Count));

            var fewer = await Run(List(100), bookings);
            Assert.Equal((57L, 57L, 25), (fewer.Total, fewer.Matching, fewer.Rows.Count));
        }

        [Fact]
        public async Task WithoutAnOrder_TheNewestRecordsComeFirst()
        {
            var bookings = Enumerable.Range(1, 5).Select(i => Booking(i, i)).ToArray();
            Assert.Equal(new[] { "5", "4" }, Rows(await Run(List(2), bookings), "totalPrice"));
        }

        [Fact]
        public async Task TheLowest_AreNotThoseWithoutAValue()
        {
            var rooms = new[] { Room(1, 5, null), Room(2, 5, 90), Room(3, 5, 70), Room(4, 5, 80) };
            Assert.Equal(new[] { "70", "80" }, Rows(await Run(List(2, "nightlyRate", dataSet: "rooms", columns: "nightlyRate"), rooms), "nightlyRate"));
            Assert.Equal(new[] { "70", "80", "90", "-" }, Rows(await Run(List(9, "nightlyRate", dataSet: "rooms", columns: "nightlyRate"), rooms), "nightlyRate"));
            Assert.Equal(new[] { "Single 70", "Double 85" }, Rows(await Run(Groups(2, "type", "average:nightlyRate", "average_nightlyRate", dataSet: "rooms"), rooms), "type", "average_nightlyRate"));
        }

        [Fact]
        public async Task WithoutAHotel_NothingMatches()
        {
            var result = await new DataQueryHandlers(PipelineRunner.Database(Booking(1, 1))).Handle(new RunDataQuery(List(2), AllPages, new[] { 5 }, new[] { 9 }), default);
            Assert.Equal((0L, 0L), (result.Total, result.Matching));
        }

        // ----- Amounts of different currencies -----

        private static readonly BsonDocument[] Mixed =
        {
            Booking(1, 900, null), Booking(2, 100), Booking(3, 5000, "INR"), Booking(4, 300), Booking(5, 7000, "INR"),
            Booking(6, 300), Booking(7, 200, " EUR "), Booking(8, 6000, "INR"), Booking(9, 800, " "), Booking(10, 300), Booking(11, 700, null)
        };

        [Fact]
        public async Task AList_ByAnAmount_HasTheFirstOfEachCurrency_TogetherAndTheBlankOneLast()
        {
            var result = await Run(List(2, "totalPrice", "desc"), Mixed);

            Assert.Equal(new[] { "EUR 300", "EUR 300", "INR 7000", "INR 6000", "- 900", "- 800" }, Rows(result, "currency", "totalPrice").Select(r => r.Replace("  ", "- ")).ToArray());
            Assert.Equal((6L, 11L, "currency"), (result.Total, result.Matching, result.LimitedPer));

            // Not an amount: nothing to keep apart
            var nights = await Run(List(2, "checkIn"), Mixed);
            Assert.Equal((2L, (string?)null), (nights.Total, nights.LimitedPer));
        }

        [Theory]
        [InlineData("desc")]
        [InlineData("asc")]
        public async Task TheOrder_IsTheSameOnEveryPage_AndInTheFile_AlsoWithEqualAmounts(string direction)
        {
            foreach (var limit in new[] { 1, 2, 3, 4, 50 })
            {
                var all = Rows(await Run(List(limit, "totalPrice", direction, columns: "bookingId"), Mixed), "bookingId");
                var paged = new List<string>();
                for (var page = 1; page <= 6; page++)
                {
                    var one = await Run(List(limit, "totalPrice", direction, page, 2, columns: "bookingId"), Mixed);
                    Assert.Equal(all.Length, one.Total);
                    paged.AddRange(Rows(one, "bookingId"));
                }
                Assert.Equal(all, paged);
                Assert.Equal(all, Lines(await File(List(limit, "totalPrice", direction, columns: "bookingId"), Mixed.Reverse().ToArray())));
                Assert.Equal(all.Length, all.Distinct().Count());
            }
        }

        [Fact]
        public async Task EqualAmounts_AreInTheOrderOfTheirIds() => Assert.Equal(new[] { "4", "6" },
            Rows(await Run(List(2, "totalPrice", "desc", columns: "bookingId"), Mixed.Where(b => b["currency"] == "EUR").Reverse().ToArray()), "bookingId"));

        [Fact]
        public async Task OneCurrency_IsNotSaidToBeSeveral()
        {
            var result = await Run(List(2, "totalPrice", "desc"), Booking(1, 5), Booking(2, 9), Booking(3, 7));
            Assert.Equal((2L, 3L, (string?)null), (result.Total, result.Matching, result.LimitedPer));
            Assert.Equal(new[] { "9", "7" }, Rows(result, "totalPrice"));
        }

        [Fact]
        public async Task Rooms_AreLimitedForEachHotel_ByName()
        {
            var rooms = new[] { Room(1, 5, 50), Room(2, 7, 900), Room(3, 5, 40), Room(4, 7, 800), Room(5, 5, 60), Room(6, 7, 700) };
            var result = await Run(List(1, "nightlyRate", dataSet: "rooms", columns: new[] { "property", "nightlyRate" }), rooms);
            Assert.Equal(new[] { "Alpine Lodge 700", "Sea View 40" }, Rows(result, "property", "nightlyRate"));
            Assert.Equal("property", result.LimitedPer);
            Assert.Null((await Run(List(1, "nightlyRate", dataSet: "rooms", columns: new[] { "nightlyRate" }), rooms.Where(r => r["PropertyId"] == 5).ToArray())).LimitedPer);
        }

        // ----- Groups -----

        private static readonly BsonDocument[] Sources =
        {
            Booking(1, 100), Booking(2, 300, source: Phone), Booking(3, 200, source: Ota), Booking(4, 9000, "INR"), Booking(5, 8000, "INR", Phone), Booking(6, 7000, "INR", Ota), Booking(7, 50, null)
        };

        [Fact]
        public async Task TopSourcesByRevenue_AreTheTopOfEachCurrency()
        {
            foreach (var request in new[] { Groups(2, "source", "sum:totalPrice", "sum_totalPrice", "desc"), Groups(2, "source", "sum:totalPrice") })
            {
                var result = await Run(request, Sources);
                Assert.Equal(new[] { "Phone EUR 300", "OTA EUR 200", "Walk-in INR 9000", "Phone INR 8000", "Walk-in - 50" }, Rows(result, "source", "currency", "sum_totalPrice"));
                Assert.Equal((5L, 7L, false, "currency"), (result.Total, result.Matching, result.HasMore, result.LimitedPer));
                Assert.Equal(new[] { "Phone,EUR,300.00", "OTA,EUR,200.00", "Walk-in,INR,9000.00", "Phone,INR,8000.00", "Walk-in,(blank),50.00" }, Lines(await File(request, Sources)));
            }
            Assert.Null((await Run(Groups(2, "source", "sum:totalPrice"), Sources.Take(3).ToArray())).LimitedPer);
        }

        [Fact]
        public async Task CountsAndDates_AreLimitedAllTogether_UnlessMoneyIsShownToo()
        {
            var counts = await Run(Groups(2, "source", "count"), Sources);
            Assert.Equal((2L, 3L, (string?)null), (counts.Total, counts.Matching, counts.LimitedPer));

            var months = new[] { Booking(1, 10), Booking(2, 20, month: 2), Booking(3, 30, month: 3), Booking(4, 1000, "INR"), Booking(5, 2000, "INR", month: 2) };
            var first = await Run(Groups(1, "checkIn", "sum:totalPrice", period: "month"), months);
            Assert.Equal(new[] { "2026-01-01 EUR", "2026-01-01 INR" }, Rows(first, "checkIn", "currency"));   // not half of a month

            // Already a group of its own: a count can rank currencies, an amount cannot
            Assert.Equal(new[] { "EUR 3" }, Rows(await Run(Groups(1, "currency", "count,sum:totalPrice", "count", "desc"), months), "currency", "count"));
            Assert.Equal(new[] { "EUR 60", "INR 3000" }, Rows(await Run(Groups(1, "currency", "sum:totalPrice"), months), "currency", "sum_totalPrice"));
        }

        [Fact]
        public async Task AtMost1000Groups_AlsoWhenEachCurrencyHas1000()
        {
            BsonDocument Day(int i, string currency) { var b = Booking(i, i, currency); b["checkInDate"] = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(i % 600); return b; }
            var bookings = Enumerable.Range(0, 1200).Select(i => Day(i, i < 600 ? "EUR" : "INR")).ToArray();
            var request = Groups(1000, "checkIn", "sum:totalPrice", period: "day");
            var result = await Run(request, bookings);
            Assert.Equal((1000, 1000L, 1200L, true), (result.Rows.Count, result.Total, result.Matching, result.HasMore));
            var file = await File(request, bookings);
            Assert.Equal((1000, true), (file.Rows, file.HasMore));
        }

        // ----- The time of one query -----

        private sealed class StepClock : TimeProvider
        {
            public TimeSpan Now { get; set; }
            public override long TimestampFrequency => TimeSpan.TicksPerSecond;
            public override long GetTimestamp() => Now.Ticks;
        }

        [Fact]
        public async Task CountingAndReading_ShareTheTimeOfOneQuery()
        {
            var clock = new StepClock();
            var times = new List<TimeSpan>();
            IMongoDatabase Slow(double seconds) => PipelineRunner.Database((_, o) => { times.Add(o.MaxTime!.Value); clock.Now += TimeSpan.FromSeconds(seconds); }, Mixed);

            await new DataQueryHandlers(Slow(3), clock).Handle(Query(List(2, "totalPrice", "desc")), default);
            Assert.Equal(new[] { 10.0, 7, 4, 1 }, times.Select(t => t.TotalSeconds));

            times.Clear();
            var refused = await Assert.ThrowsAsync<InputValidationException>(() => new DataQueryHandlers(Slow(5), clock).Handle(new ExportDataQuery(Query(List(2, "totalPrice", "desc"))), default));
            Assert.Equal(DataQueryHandlers.TimeoutMessage, refused.Errors["query"][0]);
            Assert.Equal(new[] { 10.0, 5 }, times.Select(t => t.TotalSeconds));   // never 0, which would be no limit at all
        }
    }
}
