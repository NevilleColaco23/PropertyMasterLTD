using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Application.RoomBlocks;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>Free rooms in the Query Builder, run from the request to the rows, and compared with the availability search.</summary>
    public class DataQueryAvailabilityTests
    {
        private static readonly string[] Pages = { "query-builder", "bookingsReport", "rooms-master", "not-the-demo-guest" };
        private static readonly int[] Mine = { 5, 7 };   // hotel 9 is somebody else's

        private static DateTime Day(string day) => DateTime.SpecifyKind(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

        private static BsonDocument Room(int id, int hotel, string code, string type = "Double") =>
            new() { { "_id", id }, { "PropertyId", hotel }, { "RoomCode", code }, { "roomType", type }, { "Active", true }, { "pricePerNight", 100 + id } };

        private static BsonDocument Booking(int hotel, string room, string from, string to, string? status = "confirmed")
        {
            var booking = new BsonDocument { { "propertyId", hotel }, { "roomNumber", room }, { "guestId", 81L }, { "checkInDate", Day(from) }, { "checkOutDate", Day(to) } };
            return status == null ? booking : booking.Add("status", status);
        }

        private static BsonDocument Block(int hotel, string room, string from, string to, string status = "active") =>
            new() { { "propertyId", hotel }, { "roomNumber", room }, { "startDate", Day(from) }, { "endDate", Day(to) }, { "status", status } };

        private sealed class Clock : TimeProvider
        {
            public DateTimeOffset Now = new(2026, 12, 30, 23, 30, 0, TimeSpan.Zero);
            public override DateTimeOffset GetUtcNow() => Now;
            public override long GetTimestamp() => Now.UtcTicks;
            public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        }

        private BsonDocument[] _rooms = { Room(1, 5, "101") };
        private BsonDocument[] _bookings = Array.Empty<BsonDocument>();
        private BsonDocument[] _blocks = Array.Empty<BsonDocument>();
        private readonly Clock _clock = new();
        private readonly List<(string Collection, BsonDocument Filter, FindOptions<BsonDocument, BsonDocument> Options)> _finds = new();
        private readonly List<List<BsonDocument>> _pipelines = new();
        private double _secondsForEachRead;

        private IMongoDatabase Database() => PipelineRunner.DatabaseOf(new()
        {
            ["Room"] = _rooms, ["Bookings"] = _bookings, ["RoomBlocks"] = _blocks,
            ["Property"] = new BsonDocument[] { new() { { "_id", 5 }, { "Name", "Sea View" } }, new() { { "_id", 7 }, { "Name", "Alpine Lodge" } } }
        }, (_, stages) => { _pipelines.Add(stages); Wait(); }, (name, filter, options) =>
        {
            if (name == "Property") return;
            _finds.Add((name, filter, options));
            Wait();
        });

        private void Wait() => _clock.Now += TimeSpan.FromSeconds(_secondsForEachRead);

        private static DataQueryCondition Is(string comparison, params object[] values) => On(DataQueryAvailability.Field, comparison, values);
        private static DataQueryCondition On(string field, string comparison, params object[] values) =>
            new() { Field = field, Comparison = comparison, Values = values.Select(v => JsonSerializer.SerializeToElement(v)).ToList() };

        private static DataQueryRequest List(params DataQueryCondition[] conditions) => List("all", null, conditions);
        private static DataQueryRequest List(string match, int? limit, params DataQueryCondition[] conditions) => new()
        {
            DataSet = "rooms", Columns = new() { "property", "code" }, SortField = "code", Match = match, Conditions = conditions.ToList<DataQueryCondition?>(), LocalDate = "2026-12-30",
            Limit = limit is { } n ? JsonSerializer.SerializeToElement(n) : null
        };

        private DataQueryHandlers Handlers() => new(Database(), _clock);
        private Task<DataQueryResult> Run(DataQueryRequest request, int[]? scope = null, string[]? pages = null) =>
            Handlers().Handle(new RunDataQuery(request, pages ?? Pages, Mine, scope ?? Mine), default);

        private static string[] Rows(DataQueryResult result) => result.Rows.Select(r => string.Join("|", result.Columns.Select(c => r[c.Key]))).ToArray();
        private async Task<string[]> Rows(params DataQueryCondition[] conditions) => Rows(await Run(List(conditions)));

        // ----- When a room is free -----

        [Theory]
        [InlineData("2027-01-01", "2027-01-03", "confirmed", true)]     // leaves on the day of check-in
        [InlineData("2027-01-06", "2027-01-08", "confirmed", true)]     // arrives on the day of check-out
        [InlineData("2027-01-05", "2027-01-07", "confirmed", false)]    // the last night
        [InlineData("2027-01-04", "2027-01-05", "confirmed", false)]    // a night in the middle
        [InlineData("2026-12-01", "2027-02-01", "checkedin", false)]    // covers the whole period
        [InlineData("2027-01-03", "2027-01-06", "cancelled", true)]
        [InlineData("2027-01-03", "2027-01-06", "canceled", false)]     // old spellings still take the room, as in the availability search
        [InlineData("2027-01-03", "2027-01-06", "Cancelled", false)]
        [InlineData("2027-01-03", "2027-01-06", null, false)]
        public async Task ABooking_TakesItsNights_ButNotTheDayOfCheckOut(string from, string to, string? status, bool free)
        {
            _bookings = new[] { Booking(5, "101", from, to, status) };
            Assert.Equal(free ? new[] { "Sea View|101" } : Array.Empty<string>(), await Rows(Is("freeBetween", "2027-01-03", "2027-01-06")));
            Assert.Equal(free ? Array.Empty<string>() : new[] { "Sea View|101|Booked" }, await Rows(Is("notFreeBetween", "2027-01-03", "2027-01-06")));
        }

        [Theory]
        [InlineData("active", "2027-01-05", "2027-01-09", false)]
        [InlineData("removed", "2027-01-05", "2027-01-09", true)]
        [InlineData("active", "2027-01-01", "2027-01-03", true)]
        public async Task ABlock_TakesItsNights_UnlessItWasRemoved(string status, string from, string to, bool free)
        {
            _blocks = new[] { Block(5, "101", from, to, status) };
            Assert.Equal(free ? new[] { "Sea View|101" } : Array.Empty<string>(), await Rows(Is("freeBetween", "2027-01-03", "2027-01-06")));
            Assert.Equal(free ? Array.Empty<string>() : new[] { "Sea View|101|Blocked" }, await Rows(Is("notFreeBetween", "2027-01-03", "2027-01-06")));
        }

        [Fact]
        public async Task NotFree_SaysWhy_ForEachRoom_AndNothingAboutAGuest()
        {
            _rooms = new[] { Room(1, 5, "101"), Room(2, 5, "102"), Room(3, 5, "103"), Room(4, 5, "104") };
            _bookings = new[] { Booking(5, "101", "2026-12-30", "2026-12-31"), Booking(5, "103", "2026-12-29", "2027-01-02") };
            _blocks = new[] { Block(5, "102", "2026-12-30", "2026-12-31"), Block(5, "103", "2026-12-30", "2026-12-31") };

            var result = await Run(List(Is("notFreeTonight")));
            Assert.Equal(new[] { "Sea View|101|Booked", "Sea View|102|Blocked", "Sea View|103|Booked and blocked" }, Rows(result));
            Assert.Equal(new[] { "property", "code", DataQueryAvailability.ReasonColumn }, result.Columns.Select(c => c.Key));
            Assert.Equal(new[] { "Sea View|104" }, await Rows(Is("freeTonight")));
            // Only what is needed leaves the database
            Assert.All(_finds.Where(f => f.Collection != "Room"), f =>
                Assert.Equal("{ \"_id\" : 0, \"propertyId\" : 1, \"roomNumber\" : 1 }", Rendered(f.Options.Projection)));
        }

        private static string Rendered(ProjectionDefinition<BsonDocument, BsonDocument> projection)
        {
            var registry = MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry;
            return projection.Render(registry.GetSerializer<BsonDocument>(), registry).Document.ToString();
        }

        [Fact]
        public async Task RoomsThatCannotBeBooked_AreNeitherFreeNorTaken()
        {
            _rooms = new[] { Room(1, 5, "1").Set("Active", false), Room(2, 5, "2").Add("IsDeleted", true), Room(3, 5, ""), Room(4, 5, "4") };
            _rooms[3].Remove("Active");   // older rooms have no such value: they are in use
            _bookings = new[] { Booking(5, "1", "2026-12-30", "2026-12-31"), Booking(5, "2", "2026-12-30", "2026-12-31") };
            Assert.Equal(new[] { "Sea View|4" }, await Rows(Is("freeTonight")));
            Assert.Empty(await Rows(Is("notFreeTonight")));
        }

        // ----- Hotels -----

        [Fact]
        public async Task TheSameRoomCode_InTwoHotels_IsTwoRooms_AndAnotherHotelsBookingsNeverMatter()
        {
            _rooms = new[] { Room(1, 5, "101"), Room(2, 7, "101"), Room(3, 9, "101"), Room(4, 7, "102") };
            _bookings = new[] { Booking(5, "101", "2026-12-30", "2026-12-31"), Booking(9, "102", "2026-12-30", "2026-12-31") };
            _blocks = new[] { Block(9, "101", "2026-12-30", "2026-12-31") };
            Assert.Equal(new[] { "Alpine Lodge|101", "Alpine Lodge|102" }, await Rows(Is("freeTonight")));
            Assert.Equal(new[] { "Sea View|101|Booked" }, await Rows(Is("notFreeTonight")));
        }

        [Fact]
        public async Task EveryRead_IsLimitedToThePermittedHotels_AlsoWithMatchAny()
        {
            _rooms = new[] { Room(1, 5, "101"), Room(2, 7, "101", "Single"), Room(3, 9, "101") };
            _bookings = new[] { Booking(5, "101", "2026-12-30", "2026-12-31") };

            var any = await Run(List("any", null, Is("notFreeTonight"), On("type", "is", "Single"), On("code", "isNotEmpty")), scope: new[] { 5, 9 });
            Assert.Equal(new[] { "Sea View|101|Booked" }, Rows(any));

            Assert.Equal(new[] { "Bookings", "RoomBlocks", "Room" }, _finds.Select(f => f.Collection));
            Assert.All(_finds, f => Assert.Equal(new BsonDocument("$in", new BsonArray { 5 }), f.Filter[f.Collection == "Room" ? "PropertyId" : "propertyId"]));
            Assert.Equal(new BsonDocument("$match", new BsonDocument("PropertyId", new BsonDocument("$in", new BsonArray { 5 }))), Assert.Single(_pipelines)[0]);
        }

        [Fact]
        public async Task MatchAny_ShowsAFreeRoomWithoutAReason()
        {
            _rooms = new[] { Room(1, 5, "101"), Room(2, 5, "102", "Single"), Room(3, 5, "103") };
            _bookings = new[] { Booking(5, "101", "2026-12-30", "2026-12-31") };
            Assert.Equal(new[] { "Sea View|101|Booked", "Sea View|102|" }, Rows(await Run(List("any", null, Is("notFreeTonight"), On("type", "is", "Single")))));
        }

        [Fact]
        public async Task WithoutAHotel_NothingIsRead()
        {
            var result = await Run(List(Is("notFreeTonight")), scope: new[] { 9 });
            Assert.Empty(result.Rows);
            Assert.Equal(DataQueryAvailability.ReasonColumn, result.Columns[^1].Key);
            Assert.Empty(_finds);
            Assert.Empty(_pipelines);
        }

        // ----- The same as the availability search -----

        [Theory]
        [InlineData("2027-01-03", "2027-01-06")]
        [InlineData("2026-12-30", "2026-12-31")]
        [InlineData("2026-01-01", "2027-01-01")]
        public async Task TheResult_IsThatOfTheAvailabilitySearch_AlsoForCodesWithSpacesAndOtherCapitals(string from, string to)
        {
            _rooms = new[] { "101", "a1", "B2", " c3", "c3", "D4 ", "01", "1", "e5", "É6", "ß7" }.SelectMany((code, i) => new[] { Room(i + 1, 5, code), Room(i + 101, 7, code) }).ToArray();
            _bookings = new[]
            {
                Booking(5, "A1", "2027-01-01", "2027-01-04"), Booking(5, "c3", "2027-01-05", "2027-01-07"), Booking(5, "01", "2027-01-03", "2027-01-04"),
                Booking(7, "101 ", "2027-01-03", "2027-01-04"), Booking(7, "D4", "2027-01-03", "2027-01-04", "Canceled"), Booking(7, "1", "2026-12-30", "2027-01-03", null),
                Booking(7, "é6", "2027-01-03", "2027-01-04"), Booking(7, "SS7", "2027-01-03", "2027-01-04"), Booking(5, "e5", "2027-01-03", "2027-01-06", "cancelled")
            };
            _blocks = new[] { Block(5, "b2", "2026-12-30", "2027-01-04"), Block(7, " C3", "2027-01-04", "2027-01-05"), Block(7, "e5", "2027-01-04", "2027-01-05", "removed") };

            foreach (var (hotel, name) in new[] { (5, "Sea View"), (7, "Alpine Lodge") })
            {
                var search = await new GetRoomAvailabilityQueryHandler(Database()).Handle(new(hotel, Day(from), Day(to)), default);
                var free = (await Run(List(Is("freeBetween", from, to)), scope: new[] { hotel })).Rows.Select(r => (string)r["code"]!).ToList();
                var taken = (await Run(List(Is("notFreeBetween", from, to)), scope: new[] { hotel })).Rows.Select(r => (string)r["code"]!).ToList();

                Assert.Equal(search.Select(r => r.RoomCode).Order(StringComparer.Ordinal), free.Order(StringComparer.Ordinal));
                Assert.Equal(_rooms.Length / 2, free.Count + taken.Count);
                Assert.NotEmpty(free);
                Assert.NotEmpty(taken);
            }
        }

        /// <summary>The rule that creating a booking uses is still the one it had before it was shared.</summary>
        [Fact]
        public void TheSharedRule_IsWhatCreatingABookingAndTheSearchHadBefore()
        {
            var registry = MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry;
            // As the page sends them: without a time zone
            foreach (var kind in new[] { DateTimeKind.Utc, DateTimeKind.Unspecified })
            {
                var (from, to) = (DateTime.SpecifyKind(Day("2027-01-03"), kind), DateTime.SpecifyKind(Day("2027-01-06"), kind));
                var f = Builders<BookingEntity>.Filter;
                var before = f.And(f.Ne(b => b.Status, "cancelled"), f.Lt(b => b.CheckInDate, to), f.Gt(b => b.CheckOutDate, from)).Render(registry.GetSerializer<BookingEntity>(), registry);
                Assert.Equal(before, RoomAvailability.Booked<BookingEntity>(from, to).Render(registry.GetSerializer<BookingEntity>(), registry));
                Assert.Equal(before, RoomAvailability.Booked<BsonDocument>(from, to).Render(registry.GetSerializer<BsonDocument>(), registry));
            }
        }

        // ----- The nights -----

        [Theory]
        [InlineData("2026-12-30", "2026-12-30", "2026-12-31")]
        [InlineData("2026-12-31", "2026-12-31", "2027-01-01")]   // already the next day at the user, still the 30th in UTC
        [InlineData(null, "2026-12-30", "2026-12-31")]
        public async Task Tonight_BeginsOnTheUsersOwnDate(string? localDate, string from, string to)
        {
            await Run(new DataQueryRequest { DataSet = "rooms", Columns = new() { "code" }, Conditions = new() { Is("freeTonight") }, LocalDate = localDate });
            AssertStay(from, to);
        }

        [Fact]
        public async Task TheNextNights_BeginTonight()
        {
            await Run(List(Is("notFreeNextNights", 3)));
            AssertStay("2026-12-30", "2027-01-02");
        }

        [Fact]
        public async Task APeriodInThePast_IsAllowed()
        {
            _bookings = new[] { Booking(5, "101", "2025-03-01", "2025-03-05", "checkedout") };
            Assert.Empty(await Rows(Is("freeBetween", "2025-03-04", "2025-03-06")));
            Assert.Equal(new[] { "Sea View|101" }, await Rows(Is("freeBetween", "2025-03-05", "2025-03-06")));
        }

        private void AssertStay(string from, string to)
        {
            var bookings = _finds.First(f => f.Collection == "Bookings").Filter;
            Assert.Equal(new BsonDocument("$lt", Day(to)), bookings["checkInDate"]);
            Assert.Equal(new BsonDocument("$gt", Day(from)), bookings["checkOutDate"]);
        }

        [Theory]
        [InlineData("freeNextNights", 366)]
        [InlineData("freeBetween", "2026-01-01", "2027-01-02")]
        [InlineData("freeTonight")]
        public async Task UpTo366Nights(string comparison, params object[] values) => Assert.Single(await Rows(Is(comparison, values)));

        [Theory]
        [InlineData("nights from 1 to 366", "freeNextNights", 367)]
        [InlineData("nights from 1 to 366", "notFreeNextNights", 0)]
        [InlineData("nights from 1 to 366", "freeNextNights", 1.5)]
        [InlineData("at most 366 nights", "freeBetween", "2026-01-01", "2027-01-03")]
        [InlineData("must be after the first", "freeBetween", "2027-01-03", "2027-01-03")]
        [InlineData("must not be after", "notFreeBetween", "2027-01-06", "2027-01-03")]
        [InlineData("enter two values", "freeBetween", "2027-01-06")]
        [InlineData("enter a date", "freeBetween", "2027-01-06", "soon")]
        [InlineData("does not fit", "isYes")]
        public async Task OtherNights_AreRefused_AndNothingIsRead(string says, string comparison, params object[] values)
        {
            var e = await Assert.ThrowsAsync<InputValidationException>(() => Run(List(Is(comparison, values))));
            Assert.Contains(says, e.Errors["conditions[1]"][0]);
            Assert.Empty(_finds);
        }

        [Fact]
        public async Task TwoOfThem_OrItAsAColumnOrderOrGroup_AreRefused()
        {
            var twice = await Assert.ThrowsAsync<InputValidationException>(() => Run(List(Is("freeTonight"), On("type", "is", "Double"), Is("freeNextNights", 2))));
            Assert.Contains("only once", twice.Errors["conditions[3]"][0]);
            foreach (var key in new[] { DataQueryAvailability.Field, DataQueryAvailability.ReasonColumn })
            {
                await Assert.ThrowsAsync<InputValidationException>(() => Run(new() { DataSet = "rooms", Columns = new() { key } }));
                await Assert.ThrowsAsync<InputValidationException>(() => Run(new() { DataSet = "rooms", Columns = new() { "code" }, SortField = key }));
                await Assert.ThrowsAsync<InputValidationException>(() => Run(new() { DataSet = "rooms", GroupBy = new() { new() { Field = key } }, Totals = new() { new() { Kind = "count" } } }));
            }
        }

        // ----- Time -----

        [Fact]
        public async Task AllReadsTogether_HaveTheTimeOfOneQuery()
        {
            _secondsForEachRead = 2;
            await Run(List(Is("freeTonight")));
            Assert.Equal(new double[] { 10, 8, 6 }, _finds.Select(f => f.Options.MaxTime!.Value.TotalSeconds));
        }

        [Theory]
        [InlineData(4)]    // used up before the rooms are listed
        [InlineData(10)]   // already after the bookings
        public async Task WhenTheTimeIsUsedUp_ThereIsTheUsualMessage_NeverAPartOfTheRooms(double seconds)
        {
            _secondsForEachRead = seconds;
            var query = new RunDataQuery(List(Is("freeTonight")), Pages, Mine, Mine);
            foreach (var run in new Func<Task>[] { () => Handlers().Handle(query, default), () => Handlers().Handle(new ExportDataQuery(query), default) })
            {
                var e = await Assert.ThrowsAsync<InputValidationException>(run);
                Assert.Equal(DataQueryHandlers.TimeoutMessage, e.Errors["query"][0]);
            }
            Assert.Empty(_pipelines);
        }

        // ----- With the rest of the Query Builder -----

        [Fact]
        public async Task GroupsLimitAndExport_WorkWithIt()
        {
            _rooms = new[] { Room(1, 5, "101"), Room(2, 5, "102"), Room(3, 5, "103", "Single"), Room(4, 7, "101") };
            _bookings = new[] { Booking(5, "102", "2026-12-30", "2026-12-31") };

            var groups = await Run(new()
            {
                DataSet = "rooms", GroupBy = new() { new() { Field = "type" } }, Totals = new() { new() { Kind = "count" } }, Conditions = new() { Is("freeTonight") }, LocalDate = "2026-12-30"
            });
            Assert.Equal(new[] { "Double|2", "Single|1" }, Rows(groups));

            var first = await Run(List("all", 2, Is("freeTonight")));
            Assert.Equal((2, 3L), (first.Rows.Count, first.Matching));

            var file = await Handlers().Handle(new ExportDataQuery(new(List(Is("notFreeTonight")), Pages, Mine, Mine)), default);
            Assert.Equal(new[] { "Property,Room code,Reason", "Sea View,102,Booked" }, file.Csv.TrimEnd().Split("\r\n"));
        }

        [Fact]
        public void ASavedTonight_StaysTonight_WithoutTheReasonColumn()
        {
            var hotels = Mine.ToDictionary(id => id, id => $"Hotel {id}");
            var stored = SavedDataQueryRules.Query(new SavedQueryChoices { DataSet = "rooms", Columns = new() { "code" }, Conditions = new() { Is("notFreeTonight") } }, Pages, hotels);
            Assert.Equal(new[] { "code" }, stored.Columns);

            var saved = new SavedDataQuery { Id = ObjectId.GenerateNewId(), Name = "n", Query = stored };
            var opened = SavedDataQueryRules.Describe(saved, Pages, hotels);
            Assert.Empty(opened.Removed);
            var condition = Assert.Single(opened.Query!.Conditions);
            Assert.Equal(("notFreeTonight", 0), (condition.Comparison, condition.Values.Count));

            // Without the Bookings Report it opens without the condition, and says so
            var less = SavedDataQueryRules.Describe(saved, Pages.Where(p => p != "bookingsReport").ToArray(), hotels);
            Assert.Empty(less.Query!.Conditions);
            Assert.Contains("Availability", Assert.Single(less.Removed));
        }

        // ----- Access -----

        [Fact]
        public async Task WithoutTheBookingsReport_TheConditionDoesNotExist()
        {
            var less = Pages.Where(p => p != "bookingsReport").ToArray();
            var e = await Assert.ThrowsAsync<InputValidationException>(() => Run(List(Is("freeTonight")), pages: less));
            Assert.Contains("the field is not available", e.Errors["conditions[1]"][0]);
            Assert.Empty(_finds);

            var catalog = JsonSerializer.Serialize(DataQueryCatalog.Describe(less, new Dictionary<int, string>()));
            Assert.DoesNotContain("vailability", catalog);
            Assert.DoesNotContain("freeTonight", catalog);
            Assert.Contains("freeTonight", JsonSerializer.Serialize(DataQueryCatalog.Describe(Pages, new Dictionary<int, string>())));
            // And with only the Bookings Report there are no rooms to ask for
            Assert.DoesNotContain("freeTonight", JsonSerializer.Serialize(DataQueryCatalog.Describe(new[] { "query-builder", "bookingsReport" }, new Dictionary<int, string>())));
        }

        [Fact]
        public async Task TheDemoGuest_SeesTheDemoPropertyOnly()
        {
            _rooms = new[] { Room(1, 5, "101"), Room(2, 7, "101") };
            var query = new RunDataQuery(List(Is("freeTonight")), Pages.Where(p => p != "not-the-demo-guest").ToArray(), new[] { 5 }, new[] { 5, 7 });
            Assert.Equal(new[] { "Sea View|101" }, Rows(await Handlers().Handle(query, default)));
            Assert.All(_finds, f => Assert.Equal(new BsonArray { 5 }, f.Filter.First(e => e.Name.EndsWith("ropertyId")).Value["$in"]));
        }

        // ----- The answer of the AI -----

        [Fact]
        public void TheAnswerOfTheAi_KeepsOneAvailability_AndNamesAnotherOne()
        {
            var rooms = DataQueryCatalog.ForUser(DataQueryCatalog.Find("rooms")!, Pages, new Dictionary<int, string>());
            var answer = JsonSerializer.Serialize(new
            {
                language = "de", mentionsCancelledOrStatus = false, dataSet = "rooms", columns = Array.Empty<string>(), match = "all",
                conditions = new[] { new { field = "availability", comparison = "freeTonight", values = Array.Empty<string>() }, new { field = "availability", comparison = "freeNextNights", values = new[] { "3" } } },
                groupBy = Array.Empty<object>(), totals = Array.Empty<object>(), sortField = (string?)null, sortDirection = "asc", limit = (int?)null, notUnderstood = Array.Empty<string>()
            });
            var reading = QuerySuggestionReader.Read(new(answer), new[] { rooms });
            Assert.Equal("freeTonight", Assert.Single(reading.Query!.Conditions).Comparison);
            Assert.Contains("Availability", Assert.Single(reading.NotUnderstood));
        }
    }
}
