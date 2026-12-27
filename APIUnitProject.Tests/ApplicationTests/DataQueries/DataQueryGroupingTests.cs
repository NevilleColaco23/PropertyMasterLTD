using System.Text.Json;
using MongoDB.Bson;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Application.Reports;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>The "Group and total" mode of the Query Builder.</summary>
    public class DataQueryGroupingTests
    {
        private static readonly string[] AllPages = { "query-builder", "bookingsReport", "guest-master", "rooms-master" };
        private static readonly Dictionary<int, string> Hotels = new() { [5] = "Sea View", [7] = "Alpine Lodge" };
        private static readonly DateTime Now = new(2026, 3, 15, 13, 45, 0, DateTimeKind.Utc);

        private static DataSetDefinition Set(string key) => DataQueryCatalog.ForUser(DataQueryCatalog.Find(key)!, AllPages, Hotels);

        private static DataQueryCondition Cond(string field, string comparison, params object[] values) =>
            new() { Field = field, Comparison = comparison, Values = values.Select(v => JsonSerializer.SerializeToElement(v)).ToList() };

        /// <summary>"source", or a date with its period: "checkIn:month".</summary>
        private static List<DataQueryGroup?> By(params string[] groups) =>
            groups.Select(g => g.Split(':')).Select(g => (DataQueryGroup?)new DataQueryGroup { Field = g[0], By = g.ElementAtOrDefault(1) }).ToList();

        /// <summary>"count", or a kind with its field: "sum:totalPrice".</summary>
        private static List<DataQueryTotal?> Of(params string[] totals) =>
            totals.Select(t => t.Split(':')).Select(t => (DataQueryTotal?)new DataQueryTotal { Kind = t[0], Field = t.ElementAtOrDefault(1) }).ToList();

        private static DataQueryRequest Ask(string dataSet, List<DataQueryGroup?> by, List<DataQueryTotal?> totals, string? sort = null, string direction = "asc", params DataQueryCondition[] conditions) =>
            new() { DataSet = dataSet, GroupBy = by, Totals = totals, SortField = sort, SortDirection = direction, Conditions = conditions.ToList()! };

        private static List<BsonDocument> Pipeline(DataQueryRequest request) =>
            DataQueryPipeline.BuildRows(DataQueryValidator.Validate(request, Set(request.DataSet!), Now), new[] { 5, 7 }, 1001);

        private static string Refused(DataQueryRequest request) =>
            Assert.Single(Assert.Throws<InputValidationException>(() => DataQueryValidator.Validate(request, Set(request.DataSet!), Now)).Errors).Value[0];

        private static Task<DataQueryResult> Run(DataQueryRequest request, params BsonDocument[] documents) =>
            new DataQueryHandlers(PipelineRunner.Database(documents)).Handle(new RunDataQuery(request, AllPages, new[] { 5, 7 }, new[] { 5, 7 }), default);

        private static async Task<string[]> File(DataQueryRequest request, params BsonDocument[] documents) =>
            (await new DataQueryHandlers(PipelineRunner.Database(documents)).Handle(new ExportDataQuery(new RunDataQuery(request, AllPages, new[] { 5, 7 }, new[] { 5, 7 })), default))
                .Csv.TrimEnd('\r', '\n').Split("\r\n");

        private static BsonDocument Booking(string checkIn, double total, string? currency = "EUR", string status = "confirmed", int hotel = 5, long source = 50000000000000002) => new()
        {
            { "_id", ObjectId.GenerateNewId() }, { "propertyId", hotel }, { "checkInDate", Day(checkIn) }, { "checkOutDate", Day(checkIn).AddDays(2) }, { "totalPrice", total },
            { "currency", currency is null ? BsonNull.Value : currency }, { "status", status }, { "bookingSourceId", source }
        };

        private static DateTime Day(string day) => DateTime.SpecifyKind(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

        private static string[] Rows(DataQueryResult result, params string[] keys) => result.Rows
            .Select(r => string.Join(" ", keys.Select(k => Convert.ToString(r[k], System.Globalization.CultureInfo.InvariantCulture) is { Length: > 0 } text ? text : "-"))).ToArray();

        // ----- The pipeline -----

        [Fact]
        public void TheHotelScope_IsStillFirst_AndTheGroupComesAfterTheConditions()
        {
            var stages = Pipeline(Ask("bookings", By("source", "checkIn:month"), Of("count", "sum:totalPrice"), null, "asc", Cond("nights", "gt", 2)));

            Assert.Equal(new BsonDocument("propertyId", new BsonDocument("$in", new BsonArray { 5, 7 })), stages[0]["$match"]);
            Assert.Equal(new[] { "$match", "$match", "$project", "$match", "$group", "$project", "$sort", "$limit" }, stages.Select(s => s.GetElement(0).Name));
            Assert.Contains("nights", stages[3].ToString());
            Assert.Equal(new[] { "source", "checkIn", "currency" }, stages[4]["$group"]["_id"].AsBsonDocument.Names);
        }

        [Fact]
        public async Task OtherHotels_AndDeletedBookings_AreInNoTotal()
        {
            var deleted = Booking("2026-01-01", 1000).Add("IsDeleted", true);
            var result = await Run(Ask("bookings", By("property"), Of("count", "sum:totalPrice")), Booking("2026-01-01", 10), deleted, Booking("2026-01-01", 500, hotel: 9));
            Assert.Equal(new[] { "Sea View EUR 1 10" }, Rows(result, "property", "currency", "count", "sum_totalPrice"));
        }

        // ----- Money is never added up across currencies -----

        [Theory]
        [InlineData("sum:totalPrice")]
        [InlineData("average:tax")]
        [InlineData("minimum:paid")]
        [InlineData("maximum:balance")]
        public void EveryMoneyTotal_IsSplitByCurrency(string total)
        {
            var request = Ask("bookings", By("source", "status"), Of("count", total));
            Assert.True(Pipeline(request).Single(s => s.Contains("$group"))["$group"]["_id"].AsBsonDocument.Contains("currency"));

            var plan = DataQueryValidator.Validate(request, Set("bookings"), Now);
            Assert.Equal(new[] { "source", "status", "currency", "count" }, plan.Columns.Take(4).Select(c => c.Key));
        }

        [Fact]
        public async Task AmountsOfTwoCurrencies_StayApart_AlsoWithoutACurrency()
        {
            var bookings = new[] { Booking("2026-01-01", 10), Booking("2026-01-02", 5, " EUR "), Booking("2026-01-02", 900, "INR"), Booking("2026-01-02", 7, null), Booking("2026-01-02", 1, " ") };

            var result = await Run(Ask("bookings", By("source"), Of("sum:totalPrice", "count")), bookings);
            Assert.Equal(new[] { "Walk-in - 8 2", "Walk-in EUR 15 2", "Walk-in INR 900 1" }, Rows(result, "source", "currency", "sum_totalPrice", "count"));

            // Already grouped by it: no second column
            var byCurrency = await Run(Ask("bookings", By("currency"), Of("sum:totalPrice")), bookings);
            Assert.Equal(new[] { "currency", "sum_totalPrice" }, byCurrency.Columns.Select(c => c.Key));
            // Without money there is nothing to keep apart
            Assert.Equal(new[] { "Walk-in 5" }, Rows(await Run(Ask("bookings", By("source"), Of("count")), bookings), "source", "count"));
        }

        [Fact]
        public async Task RoomRates_HaveNoCurrency_SoTheyAreSplitByHotel()
        {
            BsonDocument Room(int hotel, double? rate) => new() { { "_id", ObjectId.GenerateNewId() }, { "PropertyId", hotel }, { "roomType", "Double" }, { "pricePerNight", rate is null ? BsonNull.Value : rate } };
            var result = await Run(Ask("rooms", By("type"), Of("average:nightlyRate", "count")), Room(5, 100), Room(5, 50.555), Room(5, null), Room(7, 9000));

            // Alpine Lodge comes first by name, not because of its higher rate; a room without a rate is not a 0
            Assert.Equal(new[] { "Double Alpine Lodge 9000 1", "Double Sea View 75.28 3" }, Rows(result, "type", "property", "average_nightlyRate", "count"));
            Assert.NotNull(DataQueryCatalog.Describe(AllPages, Hotels).DataSets.Single(s => s.Key == "rooms").SplitNote);
        }

        [Fact]
        public void WithoutTheFieldThatKeepsMoneyApart_MoneyCannotBeTotalled()
        {
            var full = Set("bookings");
            var without = full with { Fields = full.Fields.Where(f => f.Key != "currency").ToList() };
            Assert.Throws<InputValidationException>(() => DataQueryValidator.Validate(Ask("bookings", By("source"), Of("sum:tax")), without, Now));
        }

        // ----- What can be asked for -----

        [Fact]
        public void TheCatalog_TotalsOnlyNumbersAndMoney_AndKnowsHowToKeepMoneyApart()
        {
            foreach (var set in DataQueryCatalog.DataSets)
            {
                Assert.All(set.Fields.Where(f => f.CanTotal), f => Assert.Contains(f.Type, new[] { DataFieldType.Number, DataFieldType.Currency }));
                Assert.All(set.Fields.Where(f => f.CanGroup), f => Assert.False(f.IsGuestName || f.RequiredPage != null));
                if (set.Fields.Any(f => f.CanTotal && f.Type == DataFieldType.Currency)) Assert.True(set.Fields.Single(f => f.Key == set.SplitField).CanGroup);
            }
        }

        [Theory]
        [InlineData("bookingId")]
        [InlineData("guestName")]
        [InlineData("totalPrice")]
        [InlineData("propertyId")]
        [InlineData("$status")]
        [InlineData("checkIn")]             // a date needs a period
        [InlineData("checkIn:year")]
        [InlineData("source:month")]        // and nothing else has one
        [InlineData("source,source")]
        [InlineData("checkIn:week,checkIn:month")]
        [InlineData("source,status,room")]
        [InlineData("")]
        public void Groups_ThatAreNotOffered_AreRefused(string groups) =>
            Assert.NotEmpty(Refused(Ask("bookings", By(groups.Split(',', StringSplitOptions.RemoveEmptyEntries)), Of("count"))));

        [Theory]
        [InlineData("sum:room")]
        [InlineData("sum:checkIn")]
        [InlineData("sum:propertyId")]
        [InlineData("sum")]
        [InlineData("count:nights")]
        [InlineData("median:nights")]
        [InlineData("$sum:nights")]
        [InlineData("Sum:nights")]
        [InlineData("count,count")]
        [InlineData("count,sum:nights,sum:guests,sum:tax,sum:paid,sum:balance")]
        [InlineData("")]
        public void Totals_ThatAreNotOffered_AreRefused(string totals) =>
            Assert.NotEmpty(Refused(Ask("bookings", By("source"), Of(totals.Split(',', StringSplitOptions.RemoveEmptyEntries)))));

        [Fact]
        public void Columns_AndAnUnknownSort_AreRefused_ButEmptyListsAreAList()
        {
            Assert.Contains("Columns", Refused(new() { DataSet = "bookings", Columns = new() { "room" }, GroupBy = By("source"), Totals = Of("count") }));
            Assert.Contains("sort", Refused(Ask("bookings", By("source"), Of("count"), sort: "nights")));
            Assert.Null(DataQueryValidator.Validate(new() { DataSet = "bookings", Columns = new() { "room" }, GroupBy = new(), Totals = new() }, Set("bookings"), Now).Grouping);
        }

        // ----- Days, weeks and months -----

        [Fact]
        public async Task TheYearEnd_IsOneWeek_ButTwoMonths()
        {
            var bookings = new[] { "2025-12-28", "2025-12-29T15:30:00", "2025-12-31T23:59:59", "2026-01-01", "2026-01-04T23:00:00", "2026-01-05" }.Select(d => Booking(d, 1)).ToArray();

            var weeks = await Run(Ask("bookings", By("checkIn:week"), Of("count")), bookings);
            Assert.Equal(new[] { "2025-12-22 1", "2025-12-29 4", "2026-01-05 1" }, Rows(weeks, "checkIn", "count"));
            Assert.Equal(("Check-in (week from)", "date"), (weeks.Columns[0].Label, weeks.Columns[0].Format));

            var months = await Run(Ask("bookings", By("checkIn:month"), Of("count")), bookings);
            Assert.Equal(new[] { "2025-12-01 3", "2026-01-01 3" }, Rows(months, "checkIn", "count"));
            Assert.Equal("month", months.Columns[0].Format);

            Assert.Equal("2025-12-29 1", Rows(await Run(Ask("bookings", By("checkIn:day"), Of("count")), bookings), "checkIn", "count")[1]);
        }

        [Fact]
        public async Task LeapYears_OldDates_AndRowsWithoutADate()
        {
            var none = Booking("2024-01-01", 1);
            none.Remove("checkInDate");
            var result = await Run(Ask("bookings", By("checkIn:week"), Of("count")), Booking("2024-02-29", 1), Booking("2024-03-03", 1), Booking("2024-03-04", 1), Booking("1969-12-28", 1), none);
            Assert.Equal(new[] { "- 1", "1969-12-22 1", "2024-02-26 2", "2024-03-04 1" }, Rows(result, "checkIn", "count"));
        }

        /// <summary>Cancelled ones left out, both must give the same amounts for the same bookings.</summary>
        [Theory]
        [InlineData("month")]
        [InlineData("week")]
        [InlineData("day")]
        public async Task Revenue_IsTheSameAsInTheRevenueReport(string period)
        {
            var bookings = Enumerable.Range(0, 200).Select(i => Booking(
                new DateTime(2025, 11, 20).AddDays(i % 97).AddHours(i % 24).ToString("s"), 19.99 * i + 0.005, i % 3 == 0 ? "INR" : "EUR",
                i % 7 == 0 ? "Cancelled" : i % 11 == 0 ? "canceled" : i % 5 == 0 ? "checkedin" : "confirmed", i % 2 == 0 ? 5 : 7)).ToArray();

            var report = ReportCalculators.Revenue(bookings.Select(ReportBooking.FromDocument).ToList(), Day("2025-01-01"), Day("2026-12-31"), period);
            var expected = report.Rows.Select(r => $"{r["period"]} {r["currency"]} {r["bookings"]} {((double)r["revenue"]!).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}").ToArray();

            var request = Ask("bookings", By($"checkIn:{period}"), Of("count", "sum:totalPrice"), null, "asc", Cond("status", "isNoneOf", "cancelled"));
            Assert.Equal(expected, (await File(request, bookings)).Skip(1).Select(line => line.Replace(',', ' ')));
            Assert.True(expected.Length > 5);
        }

        // ----- Order, amounts and the limit -----

        [Fact]
        public async Task Amounts_AreSortedWithinTheirCurrency()
        {
            var bookings = new[] { Booking("2026-01-01", 500), Booking("2026-01-01", 10000, "INR"), Booking("2026-01-01", 700, source: 50000000000000003), Booking("2026-01-01", 20000, "INR", source: 50000000000000003) };
            var highest = new[] { "Phone EUR 700", "Walk-in EUR 500", "Phone INR 20000", "Walk-in INR 10000" };

            Assert.Equal(highest, Rows(await Run(Ask("bookings", By("source"), Of("sum:totalPrice"), "sum_totalPrice", "desc"), bookings), "source", "currency", "sum_totalPrice"));
            Assert.Equal(highest, Rows(await Run(Ask("bookings", By("source"), Of("sum:totalPrice")), bookings), "source", "currency", "sum_totalPrice"));   // the usual order
            Assert.Equal("Walk-in EUR 500", Rows(await Run(Ask("bookings", By("source"), Of("sum:totalPrice"), "sum_totalPrice"), bookings), "source", "currency", "sum_totalPrice")[0]);
            // By label, as a list is
            Assert.Equal("Phone EUR 700", Rows(await Run(Ask("bookings", By("source"), Of("sum:totalPrice"), "source"), bookings), "source", "currency", "sum_totalPrice")[0]);
        }

        [Fact]
        public async Task Amounts_AreRoundedOnce_ForThePageAndTheFile_AndBlankGroupsHaveAName()
        {
            var bookings = new[] { Booking("2025-12-31", 0.1, null), Booking("2025-12-31", 0.2, null), Booking("2025-12-31", 10, null) };
            var request = Ask("bookings", By("checkIn:month"), Of("sum:totalPrice", "average:totalPrice", "average:nights"));

            Assert.Equal(new[] { "2025-12-01 - 10.3 3.43 2" }, Rows(await Run(request, bookings), "checkIn", "currency", "sum_totalPrice", "average_totalPrice", "average_nights"));
            Assert.Equal(new[] { "Check-in (month),Currency,Sum of total price,Average of total price,Average of nights", "2025-12,(blank),10.30,3.43,2" }, await File(request, bookings));
            Assert.Contains("$round", Pipeline(request).Last(s => s.Contains("$project")).ToString());
        }

        [Theory]
        [InlineData(1000, false)]
        [InlineData(1001, true)]
        public async Task AtMost1000Groups_AndItSaysWhenThereAreMore(int groups, bool more)
        {
            var bookings = Enumerable.Range(0, groups).Select(i => Booking(Day("2020-01-01").AddDays(i).ToString("s"), 1)).ToArray();
            var request = Ask("bookings", By("checkIn:day"), Of("count"));

            var result = await Run(request, bookings);
            Assert.Equal((1000, 1000L, more), (result.Rows.Count, result.Total, result.HasMore));

            var file = await new DataQueryHandlers(PipelineRunner.Database(bookings)).Handle(new ExportDataQuery(new RunDataQuery(request, AllPages, new[] { 5 }, new[] { 5 })), default);
            Assert.Equal((1000, more, 1000), (file.Rows, file.HasMore, file.Limit));
        }

        [Fact]
        public async Task WithoutAHotel_ThereAreColumnsButNoRows()
        {
            var result = await new DataQueryHandlers(PipelineRunner.Database(Booking("2026-01-01", 1)))
                .Handle(new RunDataQuery(Ask("bookings", By("source"), Of("count")), AllPages, new[] { 5 }, new[] { 9 }), default);
            Assert.Empty(result.Rows);
            Assert.Equal(new[] { "Source", "Count" }, result.Columns.Select(c => c.Label));
        }
    }
}
