using System.Text.Json;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Application.Reports;
using APIUnitProject.Tests.ControllersTest;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    public class DataQueryTests
    {
        private const long Paid = 50000000000000013;
        private static readonly string[] AllPages = { "query-builder", "bookingsReport", "guest-master", "rooms-master" };
        private static readonly Dictionary<int, string> Hotels = new() { [5] = "$ea View", [7] = "Alpine Lodge" };
        private static readonly StaffListNames Lists = new(new Dictionary<int, string> { [1] = "Kitchen" }, new Dictionary<int, string> { [2] = "Cook" });
        private static readonly DateTime Now = new(2026, 3, 15, 13, 45, 0, DateTimeKind.Utc);

        private static DataSetDefinition Set(string key, params string[] pages) =>
            DataQueryCatalog.ForUser(DataQueryCatalog.Find(key)!, pages.Length == 0 ? AllPages : pages, Hotels, Lists);

        private static DataQueryCondition Cond(string field, string comparison, params object[] values) => new()
        {
            Field = field, Comparison = comparison, Values = values.Select(v => JsonSerializer.SerializeToElement(v)).ToList()
        };

        private static DataQueryRequest Ask(string dataSet, string column, params DataQueryCondition[] conditions) =>
            new() { DataSet = dataSet, Columns = new() { column }, Conditions = conditions.ToList()!, LocalDate = "2026-03-15" };

        private static List<BsonDocument> Pipeline(DataQueryRequest request) =>
            DataQueryPipeline.Build(DataQueryValidator.Validate(request, Set(request.DataSet!), Now), new[] { 5, 7 });

        /// <summary>The one condition of a bookings query, as it is sent to the database.</summary>
        private static BsonValue Test(string field, string comparison, params object[] values) =>
            Pipeline(Ask("bookings", "room", Cond(field, comparison, values)))[3]["$match"]["$and"][0][field];

        private static string Refused(DataQueryRequest request, DataSetDefinition? set = null) =>
            string.Join(" ", Assert.Throws<InputValidationException>(() => DataQueryValidator.Validate(request, set ?? Set(request.DataSet!), Now))
                .Errors.SelectMany(e => e.Value));

        private static BsonValue Field(string dataSet, string field, BsonDocument document) =>
            ExpressionEvaluator.Eval(Set(dataSet).Fields.Single(f => f.Key == field).Expression, document) ?? BsonNull.Value;

        // ----- Scope -----

        [Theory]
        [InlineData("bookings", "room", "propertyId")]
        [InlineData("guests", "firstName", "propertyId")]
        [InlineData("rooms", "code", "PropertyId")]
        public void Scope_IsTheFirstStageAlone_AndConditionsComeLater_EvenWithMatchAny(string dataSet, string column, string idField)
        {
            var pipeline = Pipeline(new DataQueryRequest
            {
                DataSet = dataSet, Columns = new() { column }, Match = "any",
                Conditions = new() { Cond(column, "is", "x"), Cond("property", "isNoneOf", "5") }
            });

            Assert.Equal(new BsonDocument("$match", new BsonDocument(idField, new BsonDocument("$in", new BsonArray { 5, 7 }))), pipeline[0]);
            var conditions = Assert.Single(pipeline.Skip(1), s => s.Contains("$match") && s["$match"].AsBsonDocument.Contains("$or"));
            Assert.Equal(1, conditions["$match"].AsBsonDocument.ElementCount);
            Assert.Equal(2, conditions["$match"]["$or"].AsBsonArray.Count);
        }

        [Fact]
        public void PropertyCondition_MapsTheChoiceToTheId_InItsOwnMatch_AndLeavesTheScopeAsItIs()
        {
            var pipeline = Pipeline(Ask("rooms", "code", Cond("property", "isAnyOf", "7")));

            Assert.Equal(new BsonArray { 5, 7 }, pipeline[0]["$match"]["PropertyId"]["$in"]);
            Assert.Equal("$PropertyId", pipeline[2]["$project"]["property"]);
            Assert.Equal(new BsonArray { 7 }, pipeline[3]["$match"]["$and"][0]["property"]["$in"]);
        }

        [Theory]
        [InlineData("bookings", "room")]
        [InlineData("guests", "firstName")]
        [InlineData("rooms", "code")]
        public void Property_OffersOnlyTheUsersHotels_AndRefusesAnother(string dataSet, string column)
        {
            var property = Set(dataSet).Fields.Single(f => f.Key == "property");
            Assert.Equal(DataFieldType.Choice, property.Type);
            Assert.Equal(new[] { "$ea View", "Alpine Lodge" }, property.Choices.Select(c => c.Label));
            Assert.Contains("not in the list", Refused(Ask(dataSet, column, Cond("property", "isAnyOf", "5", "99"))));
        }

        [Fact]
        public void Pipeline_WithoutProperties_IsNeverBuilt() => Assert.Throws<ArgumentException>(() =>
            DataQueryPipeline.Build(DataQueryValidator.Validate(Ask("rooms", "code"), Set("rooms"), Now), Array.Empty<int>()));

        [Theory]
        [InlineData("bookings", "room")]
        [InlineData("rooms", "code")]
        public void DeletedDocuments_AreLeftOut(string dataSet, string column) =>
            Assert.Equal(new BsonDocument("IsDeleted", new BsonDocument("$ne", true)), Pipeline(Ask(dataSet, column))[1]["$match"]);

        // ----- Sorting and pages -----

        [Fact]
        public void Sort_AlwaysEndsWithId_AndPagesAreCut()
        {
            var rows = Pipeline(new DataQueryRequest
            {
                DataSet = "bookings", Columns = new() { "room" }, SortField = "checkIn", SortDirection = "desc", Page = 3, PageSize = 20
            })[^1]["$facet"]["rows"].AsBsonArray;

            Assert.Equal(new[] { "checkIn", "_id" }, rows[0]["$sort"].AsBsonDocument.Names);
            Assert.Equal(-1, rows[0]["$sort"]["checkIn"]);
            Assert.Equal(40, rows[1]["$skip"].ToInt64());
            Assert.Equal(20, rows[2]["$limit"]);
            Assert.Equal(new[] { "_id" }, Pipeline(Ask("rooms", "code"))[^1]["$facet"]["rows"][0]["$sort"].AsBsonDocument.Names);
        }

        [Fact]
        public void Choices_SortByTheirLabel_AndAHotelNameIsNeverReadAsAField()
        {
            var pipeline = Pipeline(new DataQueryRequest { DataSet = "rooms", Columns = new() { "code" }, SortField = "property" });

            var branches = pipeline[^2]["$addFields"]["_sort"]["$switch"]["branches"].AsBsonArray;
            Assert.Equal(new BsonDocument("$literal", "$ea View"), branches[0]["then"]);
            Assert.Equal(new[] { "_sort", "_id" }, pipeline[^1]["$facet"]["rows"][0]["$sort"].AsBsonDocument.Names);
        }

        // ----- Refusals -----

        [Theory]
        [InlineData("propertyId")]
        [InlineData("$where")]
        [InlineData("email")]
        [InlineData(null)]
        public void UnknownFields_AreRefused_InColumnsConditionsAndSort(string? key)
        {
            Assert.Contains("columns", Refused(new DataQueryRequest { DataSet = "bookings", Columns = new() { "room", key } }));
            Assert.Contains("Condition 2", Refused(Ask("bookings", "room", Cond("room", "is", "1"), Cond(key!, "is", "x"))));
            if (key != null)
                Assert.Contains("sort", Refused(new DataQueryRequest { DataSet = "bookings", Columns = new() { "room" }, SortField = key }));
        }

        [Fact]
        public void Request_WithAnythingElseInTheJson_IsRefused()
        {
            var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DataQueryRequest>("""{"dataSet":"rooms","pipeline":[]}""", web));
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DataQueryRequest>("""{"conditions":[{"field":"code","$gt":1}]}""", web));
            Assert.Equal("rooms", JsonSerializer.Deserialize<DataQueryRequest>("""{"dataSet":"rooms","columns":["code"]}""", web)!.DataSet);
        }

        [Theory]
        [InlineData("room", "gt", "5", "does not fit")]
        [InlineData("nights", "contains", "5", "does not fit")]
        [InlineData("nights", "eq", "secret", "enter a number")]
        [InlineData("checkIn", "on", "31/01/2026", "enter a date")]
        [InlineData("checkIn", "on", "2026-02-30", "enter a date")]
        [InlineData("checkIn", "lastDays", "0", "whole number")]
        [InlineData("checkIn", "lastDays", "1.5", "whole number")]
        [InlineData("checkIn", "today", "secret", "takes no value")]
        [InlineData("status", "isAnyOf", "secret", "not in the list")]
        [InlineData("room", "is", " ", "enter some text")]
        [InlineData("nights", "between", "1", "two values")]
        public void BadConditions_AreRefused_NamingTheConditionButNotTheValue(string field, string comparison, string value, string expected)
        {
            var message = Refused(Ask("bookings", "room", Cond("room", "is", "1"), Cond(field, comparison, value)));
            Assert.Contains("Condition 2 (", message);
            Assert.Contains(expected, message);
            Assert.DoesNotContain("secret", message);
        }

        [Fact]
        public void ValuesOfTheWrongKind_AreRefused()
        {
            Assert.Contains("enter some text", Refused(Ask("bookings", "room", Cond("room", "is", new Dictionary<string, int> { ["$gt"] = 1 }))));
            Assert.Contains("enter a number", Refused(Ask("bookings", "room", Cond("nights", "eq", true))));
            Assert.Contains("must not be after", Refused(Ask("bookings", "room", Cond("nights", "between", 5, 2))));
        }

        [Fact]
        public void Limits_AllowTheMaximum_AndRefuseOneMore()
        {
            DataQueryRequest With(int columns = 1, int conditions = 0, int list = 1, int text = 1, int pageSize = 25, int page = 1) => new()
            {
                DataSet = "bookings", Columns = Enumerable.Repeat<string?>("room", columns).ToList(), PageSize = pageSize, Page = page,
                Conditions = Enumerable.Repeat<DataQueryCondition?>(Cond("room", "is", new string('x', text)), conditions)
                    .Append(Cond("status", "isAnyOf", Enumerable.Repeat<object>("confirmed", list).ToArray())).ToList()
            };

            DataQueryValidator.Validate(With(columns: 20, conditions: 9, list: 50, text: 200, pageSize: 100), Set("bookings"), Now);
            Assert.Contains("at most 20 columns", Refused(With(columns: 21)));
            Assert.Contains("at least one column", Refused(With(columns: 0)));
            Assert.Contains("at most 10 conditions", Refused(With(conditions: 10)));
            Assert.Contains("at most 50 values", Refused(With(list: 51)));
            Assert.Contains("at most 200 characters", Refused(With(conditions: 1, text: 201)));
            Assert.Contains("Page size", Refused(With(pageSize: 101)));
            Assert.Contains("Page size", Refused(With(pageSize: 0)));
            Assert.Contains("Page must", Refused(With(page: 0)));
        }

        // ----- What a user may see -----

        [Fact]
        public void GuestName_IsMissing_AndRefused_WithoutGuestMaster()
        {
            var without = Set("bookings", "query-builder", "bookingsReport");
            Assert.DoesNotContain(without.Fields, f => f.Key == "guestName");
            Assert.Contains("not available", Refused(new DataQueryRequest { DataSet = "bookings", Columns = new() { "guestName" } }, without));
            Assert.Contains("not available", Refused(Ask("bookings", "room", Cond("guestName", "is", "x")), without));
            Assert.Contains("not available", Refused(new DataQueryRequest { DataSet = "bookings", Columns = new() { "room" }, SortField = "guestName" }, without));
        }

        [Fact]
        public void GuestName_IsDisplayOnly()
        {
            DataQueryValidator.Validate(Ask("bookings", "guestName"), Set("bookings"), Now);
            Assert.Contains("cannot be used", Refused(Ask("bookings", "room", Cond("guestName", "is", "x"))));
            Assert.Contains("cannot be sorted", Refused(new DataQueryRequest { DataSet = "bookings", Columns = new() { "room" }, SortField = "guestName" }));
        }

        [Fact]
        public void Catalog_HasOnlyViewableDataSets_AndNothingAboutTheDatabase()
        {
            var catalog = DataQueryCatalog.Describe(new[] { "query-builder", "bookingsReport" }, Hotels);
            Assert.Equal(new[] { "bookings", "roomBlocks" }, catalog.DataSets.Select(s => s.Key));

            var json = JsonSerializer.Serialize(DataQueryCatalog.Describe(AllPages, Hotels));
            foreach (var secret in new[] { "isConfirmed", "roomNumber", "numberOfGuests", "paymentStatusId", "5000000000000", "PropertyId", "\"$propertyId", "IsDeleted", "email", "phone\",\"type", "dateOfBirth" })
                Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
        }

        [Fact]
        public void Defaults_LeaveOutAColumnTheUserMayNotSee()
        {
            DataSetDefaultsDto Bookings(params string[] pages) => DataQueryCatalog.Describe(pages, Hotels).DataSets.Single(s => s.Key == "bookings").Defaults;

            Assert.Contains("guestName", Bookings(AllPages).Columns);
            var without = Bookings("query-builder", "bookingsReport");
            Assert.DoesNotContain("guestName", without.Columns);
            Assert.Equal(Bookings(AllPages).Columns.Where(c => c != "guestName"), without.Columns);
        }

        [Fact]
        public void Defaults_AreAcceptedAsTheyAre()
        {
            foreach (var set in DataQueryCatalog.Describe(AllPages, Hotels).DataSets)
            {
                var plan = DataQueryValidator.Validate(new DataQueryRequest
                {
                    DataSet = set.Key, Columns = set.Defaults.Columns.ToList()!, SortField = set.Defaults.SortField, SortDirection = set.Defaults.SortDirection,
                    Conditions = set.Defaults.Conditions.Select(c => (DataQueryCondition?)Cond(c.Field, c.Comparison, c.Values.ToArray<object>())).ToList()
                }, Set(set.Key), Now);
                Assert.Equal(DataQueryCatalog.Find(set.Key)!.DefaultColumns, plan.Columns.Select(c => c.Key));
                Assert.NotNull(plan.Sort);
            }
        }

        // ----- Currency of the rows -----

        [Fact]
        public void Currency_IsInTheRows_WhenAMoneyColumnIsChosen_WithoutBeingAColumn()
        {
            // The most columns allowed, without the currency among them
            var columns = Enumerable.Repeat<string?>("room", 19).Append("totalPrice").ToList();
            var request = new DataQueryRequest { DataSet = "bookings", Columns = columns };
            var plan = DataQueryValidator.Validate(request, Set("bookings"), Now);

            Assert.True(Pipeline(request)[2]["$project"].AsBsonDocument.Contains("currency"));
            Assert.Equal(new[] { "room", "totalPrice" }, DataQueryRows.Columns(plan).Select(c => c.Key));
            var row = DataQueryRows.Row(plan, new BsonDocument { { "room", "12" }, { "totalPrice", 80.5 }, { "currency", "EUR" } }, new Dictionary<long, string>());
            Assert.Equal("EUR", row["currency"]);
        }

        [Fact]
        public void Currency_DoesNotCountForTheLimit_WhenTwentyOtherFieldsAreChosen()
        {
            var set = Set("bookings");
            var keys = set.Fields.Select(f => f.Key).Where(k => k != "currency").Take(DataQueryValidator.MaxColumns).ToList();
            Assert.Equal(DataQueryValidator.MaxColumns, keys.Count);

            var plan = DataQueryValidator.Validate(new DataQueryRequest { DataSet = "bookings", Columns = keys.ToList()! }, set, Now);

            Assert.Equal(20, plan.Columns.Count);
            Assert.True(DataQueryPipeline.Build(plan, new[] { 5 })[2]["$project"].AsBsonDocument.Contains("currency"));
            Assert.Equal("EUR", DataQueryRows.Row(plan, new BsonDocument("currency", "EUR"), new Dictionary<long, string>())["currency"]);
        }

        [Theory]
        [InlineData("bookings", "room")]
        [InlineData("rooms", "nightlyRate")]   // rooms have no currency in the data
        public void Currency_IsNotRead_WhenThereIsNoneToShow(string dataSet, string column) =>
            Assert.False(Pipeline(Ask(dataSet, column))[2]["$project"].AsBsonDocument.Contains("currency"));

        [Fact]
        public void Currency_ChosenAsAColumnToo_IsInTheRowOnce()
        {
            var plan = DataQueryValidator.Validate(new DataQueryRequest { DataSet = "bookings", Columns = new() { "currency", "paid" } }, Set("bookings"), Now);
            Assert.Equal(2, DataQueryRows.Row(plan, new BsonDocument("currency", "EUR"), new Dictionary<long, string>()).Count);
        }

        [Fact]
        public async Task Access_NeedsTheMenuPermission_ExceptForTheDemoGuest()
        {
            var menus = new Mock<IMenuPageAccess>();
            menus.Setup(m => m.ForUser(3, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(PageAccess.None);
            menus.Setup(m => m.ForUser(3, "rooms-master", It.IsAny<CancellationToken>())).ReturnsAsync(new PageAccess(true, false));
            var access = new DataQueryAccess(menus.Object, TestAccess.StaffPage(false));

            Assert.Equal(new[] { "rooms-master" }, await access.ViewablePages(3, false, AllPages));
            Assert.Equal(AllPages.Order(), (await access.ViewablePages(3, true, AllPages)).Order());
        }

        // ----- Comparisons -----

        [Fact]
        public void TypedText_IsNeverAPattern()
        {
            const string typed = "a.*(b)$|^[c]\\";
            foreach (var comparison in new[] { "is", "contains", "startsWith" })
            {
                var regex = Test("room", comparison, typed).AsBsonRegularExpression;
                Assert.Contains(Regex.Escape(typed), regex.Pattern);
                Assert.Equal("i", regex.Options);
                Assert.Matches(new Regex(regex.Pattern), typed);
                Assert.DoesNotMatch(new Regex(regex.Pattern), "axx(b)");
            }
            Assert.Equal("^10\\z", Test("room", "is", "10").AsBsonRegularExpression.Pattern);
            Assert.Equal("^10\\z", Test("room", "isNot", "10")["$not"].AsBsonRegularExpression.Pattern);
        }

        [Theory]
        [InlineData("on", "2026-03-10", null, "2026-03-10", "2026-03-11")]
        [InlineData("between", "2026-02-27", "2026-02-28", "2026-02-27", "2026-03-01")]
        [InlineData("today", null, null, "2026-03-15", "2026-03-16")]
        [InlineData("thisMonth", null, null, "2026-03-01", "2026-04-01")]
        [InlineData("lastDays", "7", null, "2026-03-09", "2026-03-16")]
        [InlineData("nextDays", "7", null, "2026-03-15", "2026-03-22")]
        [InlineData("after", "2026-03-10", null, "2026-03-11", null)]
        [InlineData("before", "2026-03-10", null, null, "2026-03-10")]
        public void Dates_AreWholeUtcDays(string comparison, string? first, string? second, string? from, string? before)
        {
            var expected = new BsonDocument();
            if (from != null) expected.Add("$gte", DateTime.SpecifyKind(DateTime.Parse(from), DateTimeKind.Utc));
            if (before != null) expected.Add("$lt", DateTime.SpecifyKind(DateTime.Parse(before), DateTimeKind.Utc));
            Assert.Equal(expected, Test("checkIn", comparison, new[] { first, second }.OfType<object>().ToArray()));
        }

        [Fact]
        public void Today_IsTheBrowsersDate_OrElseTheServersUtcDay()
        {
            var sent = new DataQueryRequest { DataSet = "rooms", Columns = new() { "code" }, LocalDate = "2026-03-16" };
            var none = new DataQueryRequest { DataSet = "rooms", Columns = new() { "code" } };
            Assert.Equal(new DateTime(2026, 3, 16), DataQueryValidator.Validate(sent, Set("rooms"), Now).Today);
            Assert.Equal(new DateTime(2026, 3, 15), DataQueryValidator.Validate(none, Set("rooms"), Now).Today);
        }

        [Fact]
        public void EveryComparisonInTheCatalog_CanBeBuilt()
        {
            foreach (var set in DataQueryCatalog.DataSets.Select(s => Set(s.Key)))
                foreach (var field in set.Fields.Where(f => f.CanFilter))
                    foreach (var comparison in DataQueryCatalog.Comparisons[field.Type])
                    {
                        object value = field.Type switch
                        {
                            DataFieldType.Date => "2026-03-10", DataFieldType.Choice => field.Choices[0].Key, DataFieldType.Text => "x", _ => 3
                        };
                        var values = comparison.Input switch
                        {
                            ComparisonInput.None => Array.Empty<object>(), ComparisonInput.Two => new[] { value, value },
                            ComparisonInput.Days => new object[] { 3 }, _ => new[] { value }
                        };
                        Assert.NotEmpty(Pipeline(Ask(set.Key, field.Key, Cond(field.Key, comparison.Key, values)))[^2]["$match"]["$and"].AsBsonArray);
                    }
        }

        // ----- Booking rules, compared with the reports -----

        [Theory]
        [InlineData("{ status: 'confirmed' }", "Booked")]
        [InlineData("{ }", "Booked")]
        [InlineData("{ status: null }", "Booked")]
        [InlineData("{ status: '' }", "Booked")]
        [InlineData("{ status: ' CheckIn ' }", "Checked in")]
        [InlineData("{ status: 'checkedin' }", "Checked in")]
        [InlineData("{ status: 'checkout' }", "Checked out")]
        [InlineData("{ status: 'Canceled' }", "Cancelled")]
        [InlineData("{ Status: 'Cancelled' }", "Cancelled")]
        [InlineData("{ status: 'No-Show' }", "No-Show")]   // unknown: as stored, not an error and not Booked
        [InlineData("{ status: 'Booked?' }", "Booked?")]
        public void Status_ReadsOldSpellings_AndShowsAnUnknownOneAsStored(string booking, string shown)
        {
            var plan = DataQueryValidator.Validate(Ask("bookings", "status"), Set("bookings"), Now);
            var row = new BsonDocument("status", Field("bookings", "status", BsonDocument.Parse(booking)));
            Assert.Equal(shown, DataQueryRows.Row(plan, row, new Dictionary<long, string>())["status"]);
        }

        [Fact]
        public void UnknownStatus_IsNotOneOfTheChoices()
        {
            var value = Field("bookings", "status", BsonDocument.Parse("{ status: 'No-Show' }"));
            Assert.DoesNotContain(Set("bookings").Fields.Single(f => f.Key == "status").Choices, c => c.Value == value);
        }

        [Theory]
        [InlineData("{ status: 'cancelled', cancelledAt: ISODate('2026-01-02T10:00:00Z'), lastModified: ISODate('2026-02-02T10:00:00Z') }", "2026-01-02")]
        [InlineData("{ status: 'canceled', lastModified: ISODate('2026-02-02T10:00:00Z') }", "2026-02-02")]
        [InlineData("{ status: 'cancelled' }", null)]
        [InlineData("{ status: 'confirmed', lastModified: ISODate('2026-02-02T10:00:00Z') }", null)]
        [InlineData("{ status: 'checkedin', cancelledAt: ISODate('2026-01-02T10:00:00Z') }", null)]
        [InlineData("{ status: 'No-Show', lastModified: ISODate('2026-02-02T10:00:00Z') }", null)]
        public void CancelledOn_FollowsTheCancellationsReport_AndIsBlankWhenNotCancelled(string booking, string? expected)
        {
            var value = Field("bookings", "cancelledOn", BsonDocument.Parse(booking));
            Assert.Equal(expected, value.IsBsonNull ? null : value.ToUniversalTime().ToString("yyyy-MM-dd"));
        }

        [Theory]
        [InlineData("paymentStatus", "paymentStatusId", 50000000000000013, "Paid")]
        [InlineData("paymentStatus", "paymentStatusId", 50000000000000012, "Pending")]
        [InlineData("paymentStatus", "paymentStatusId", 50000000000000011, "Cancelled")]
        [InlineData("paymentStatus", "paymentStatusId", 5000000000000011, "Unknown")]   // one zero short, from old seed scripts
        [InlineData("paymentStatus", "paymentStatusId", 0, null)]
        [InlineData("paymentStatus", "other", 1, null)]
        [InlineData("source", "bookingSourceId", 50000000000000002, "Walk-in")]
        [InlineData("source", "bookingSourceId", 50000000000000003, "Phone")]
        [InlineData("source", "bookingSourceId", 50000000000000004, "OTA")]
        [InlineData("source", "bookingSourceId", 5000000000000001, "Unknown")]
        [InlineData("source", "other", 1, null)]
        public void MasterIds_ShowTheirLabel_UnknownOrBlank(string field, string stored, long id, string? shown)
        {
            var plan = DataQueryValidator.Validate(Ask("bookings", field), Set("bookings"), Now);
            var row = new BsonDocument(field, Field("bookings", field, new BsonDocument(stored, id)));
            Assert.Equal(shown, DataQueryRows.Row(plan, row, new Dictionary<long, string>())[field]);
        }

        [Fact]
        public void Unknown_CanBeChosenInTheFilter()
        {
            Assert.Equal(new BsonArray { "unknown", "paid" }, Test("paymentStatus", "isAnyOf", "unknown", "paid")["$in"]);
            Assert.Equal(new BsonArray { "unknown" }, Test("source", "isAnyOf", "unknown")["$in"]);
        }

        [Theory]
        [InlineData("{ totalPrice: 100.5, amountPaid: 40.25, taxAmount: 5, checkInDate: ISODate('2026-01-01'), checkOutDate: ISODate('2026-01-04') }")]
        [InlineData("{ totalPrice: 100, amountPaid: 150, checkInDate: ISODate('2026-01-01T15:00:00Z'), checkOutDate: ISODate('2026-01-02T10:00:00Z') }")]
        [InlineData("{ totalPrice: 100, checkinDate: ISODate('2026-01-01'), checkoutDate: ISODate('2026-01-01') }")]
        [InlineData("{ totalPrice: 100, paymentStatusId: NumberLong('50000000000000013'), checkInDate: ISODate('2026-01-01'), checkOutDate: ISODate('2026-01-09') }")]
        [InlineData("{ totalPrice: 100, amountPaid: null, paymentStatusId: NumberLong('50000000000000013'), checkInDate: ISODate('2026-01-01'), checkOutDate: ISODate('2026-01-02') }")]
        [InlineData("{ totalPrice: 'x', numberOfGuests: 3, checkInDate: ISODate('2026-01-05'), checkOutDate: ISODate('2026-01-01') }")]
        public void MoneyAndNights_AreTheSameAsInTheReports(string json)
        {
            var document = BsonDocument.Parse(json);
            var report = ReportBooking.FromDocument(document);

            Assert.Equal(report.Total, Field("bookings", "totalPrice", document).ToDouble());
            Assert.Equal(report.Tax, Field("bookings", "tax", document).ToDouble());
            Assert.Equal(report.Paid, Field("bookings", "paid", document).ToDouble());
            Assert.Equal(report.Balance, Field("bookings", "balance", document).ToDouble());
            Assert.Equal(report.Nights, Field("bookings", "nights", document).ToInt32());
            Assert.Equal(report.Guests, Field("bookings", "guests", document).ToInt32());
        }

        [Fact]
        public void Nights_AreBlank_WhenAStayDateIsMissing() =>
            Assert.True(Field("bookings", "nights", BsonDocument.Parse("{ checkInDate: ISODate('2026-01-01') }")).IsBsonNull);

        // ----- Handler -----

        private static RunDataQuery Run(DataQueryRequest request, int[] permitted, int[] scope) => new(request, AllPages, permitted, scope);

        [Theory]
        [InlineData(new int[0], new int[0])]
        [InlineData(new[] { 5 }, new int[0])]
        [InlineData(new[] { 5 }, new[] { 99 })]   // a property outside the permitted ones is dropped here too
        public async Task NoProperty_GivesAnEmptyResult_WithoutAskingTheDatabase(int[] permitted, int[] scope)
        {
            var database = new Mock<IMongoDatabase>(MockBehavior.Strict);
            var result = await new DataQueryHandlers(database.Object).Handle(Run(Ask("bookings", "room"), permitted, scope), default);

            Assert.Empty(result.Rows);
            Assert.Equal(0, result.Total);
            Assert.Equal(new ReportColumn("room", "Room"), Assert.Single(result.Columns));
            database.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task DataSet_OfAPageTheUserMayNotView_IsRefusedByTheHandlerToo() => await Assert.ThrowsAsync<InputValidationException>(() =>
            new DataQueryHandlers(Mock.Of<IMongoDatabase>()).Handle(
                new RunDataQuery(Ask("guests", "firstName"), new[] { "query-builder" }, new[] { 5 }, new[] { 5 }), default));

        [Fact]
        public async Task Run_ReturnsRows_WithNamesOfTheHotelAndGuest_AndLimitsTheTime()
        {
            var db = new FakeDatabase(new BsonDocument
            {
                { "rows", new BsonArray { new BsonDocument { { "_id", 1 }, { "property", 5 }, { "guestName", 81L } } } },
                { "total", new BsonArray { new BsonDocument("n", 41) } }
            });
            var request = new DataQueryRequest { DataSet = "bookings", Columns = new() { "property", "guestName" } };

            var result = await new DataQueryHandlers(db.Database).Handle(Run(request, new[] { 5, 7 }, new[] { 5 }), default);

            Assert.Equal(41, result.Total);
            Assert.Equal("Sea View", result.Rows[0]["property"]);
            Assert.Equal("Ann Lee", result.Rows[0]["guestName"]);
            Assert.Equal(TimeSpan.FromSeconds(10), db.Options!.MaxTime);
            var guests = db.GuestFilter!.ToString();
            Assert.Contains("\"propertyId\" : { \"$in\" : [5] }", guests);
        }

        [Fact]
        public async Task Timeout_AsksForACondition_AndOtherDatabaseErrorsDoNotRepeatTheCommand()
        {
            var connection = new MongoDB.Driver.Core.Connections.ConnectionId(
                new MongoDB.Driver.Core.Servers.ServerId(new MongoDB.Driver.Core.Clusters.ClusterId(), new System.Net.DnsEndPoint("localhost", 1)));
            var request = Ask("bookings", "room", Cond("room", "is", "secret"));

            var slow = new FakeDatabase(new MongoExecutionTimeoutException(connection, "operation exceeded time limit"));
            var refused = await Assert.ThrowsAsync<InputValidationException>(() => new DataQueryHandlers(slow.Database).Handle(Run(request, new[] { 5 }, new[] { 5 }), default));
            Assert.Equal("This query took too long. Add a condition to narrow it.", refused.Errors["query"][0]);

            var broken = new FakeDatabase(new MongoCommandException(connection, "failed on secret", new BsonDocument("x", "secret"), new BsonDocument("code", 292)));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new DataQueryHandlers(broken.Database).Handle(Run(request, new[] { 5 }, new[] { 5 }), default));
            Assert.Contains("292", error.Message);
            Assert.DoesNotContain("secret", error.ToString());
        }

        /// <summary>Answers the aggregation, the hotel names and the guest names, and keeps what was asked.</summary>
        private sealed class FakeDatabase
        {
            public IMongoDatabase Database { get; }
            public AggregateOptions? Options { get; private set; }
            public BsonDocument? GuestFilter { get; private set; }

            public FakeDatabase(BsonDocument answer) : this(answer, null) { }
            public FakeDatabase(Exception error) : this(null, error) { }

            private FakeDatabase(BsonDocument? answer, Exception? error)
            {
                var bookings = new Mock<IMongoCollection<BsonDocument>>();
                var aggregate = bookings.Setup(c => c.AggregateAsync(It.IsAny<PipelineDefinition<BsonDocument, BsonDocument>>(), It.IsAny<AggregateOptions>(), It.IsAny<CancellationToken>()));
                if (error != null) aggregate.ThrowsAsync(error);
                else aggregate.Callback((PipelineDefinition<BsonDocument, BsonDocument> _, AggregateOptions o, CancellationToken _) => Options = o).ReturnsAsync(Cursor(answer!));

                var database = new Mock<IMongoDatabase>();
                database.Setup(d => d.GetCollection<BsonDocument>("Bookings", null)).Returns(bookings.Object);
                database.Setup(d => d.GetCollection<BsonDocument>("Property", null)).Returns(Found(_ => { }, new BsonDocument { { "_id", 5 }, { "Name", "Sea View" } }));
                database.Setup(d => d.GetCollection<BsonDocument>("Guests", null)).Returns(Found(f => GuestFilter = f,
                    new BsonDocument { { "guestId", 81L }, { "firstName", "Ann" }, { "lastName", "Lee" } }));
                Database = database.Object;
            }

            private static IMongoCollection<BsonDocument> Found(Action<BsonDocument> asked, BsonDocument document)
            {
                var collection = new Mock<IMongoCollection<BsonDocument>>();
                collection.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                    .Callback((FilterDefinition<BsonDocument> f, FindOptions<BsonDocument, BsonDocument> _, CancellationToken _) =>
                        asked(f.Render(BsonSerializer.SerializerRegistry.GetSerializer<BsonDocument>(), BsonSerializer.SerializerRegistry)))
                    .ReturnsAsync(() => Cursor(document));
                return collection.Object;
            }

            private static IAsyncCursor<BsonDocument> Cursor(BsonDocument document)
            {
                var cursor = new Mock<IAsyncCursor<BsonDocument>>();
                cursor.SetupSequence(x => x.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
                cursor.Setup(x => x.Current).Returns(new[] { document });
                return cursor.Object;
            }
        }
    }
}
