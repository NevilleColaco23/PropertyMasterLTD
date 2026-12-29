using System.Text.Json;
using MongoDB.Bson;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.DataQueries;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>Staff, room blocks, properties, contact details and guest notes, run from the request to the rows.</summary>
    public class DataQueryMoreDataTests
    {
        private static readonly string[] AllPages = DataQueryCatalog.DataSets.Where(s => !s.WholeSystem).SelectMany(DataQueryCatalog.PagesOf).Append(DataQueryCatalog.QueryBuilderPage).Distinct().ToArray();
        private static readonly string[] DemoGuest = AllPages.Where(p => p != DataQueryCatalog.NotTheDemoGuest).ToArray();

        private static DateTime Day(string day) => DateTime.SpecifyKind(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

        private static BsonDocument Person(string name, int department, params int[] hotels) => new()
        {
            { "_id", ObjectId.GenerateNewId() }, { "firstName", name }, { "lastName", "Lee" }, { "email", $"{name}@example.com" }, { "phoneNumber", "+49301234567" },
            { "departmentId", department }, { "positionId", 1 }, { "shift", "Night" }, { "hireDate", Day("2024-05-02") }, { "propertyIds", new BsonArray(hotels) }
        };

        /// <summary>Hotels 5 and 7 are the user's. Hotel 9 is not, and its name must never show.</summary>
        private readonly Dictionary<string, BsonDocument[]> _data = new()
        {
            ["staff"] = new[]
            {
                Person("ann", 1, 5, 9), Person("ben", 1, 5, 7).Add("isActive", false), Person("cat", 2, 7).Add("isActive", BsonNull.Value),
                Person("dan", 2, 9), Person("eve", 99, 5), Person("fay", 1)
            },
            ["Departments"] = new BsonDocument[] { new() { { "_id", 1 }, { "name", "Kitchen" } }, new() { { "_id", 2 }, { "name", "Housekeeping" }, { "isActive", false } } },
            ["Positions"] = new BsonDocument[] { new() { { "_id", 1 }, { "name", "Cook" } } },
            ["RoomBlocks"] = new BsonDocument[]
            {
                new() { { "_id", 1 }, { "propertyId", 5 }, { "roomNumber", "101" }, { "startDate", Day("2026-03-01") }, { "endDate", Day("2026-03-04") }, { "reason", "Paint" }, { "status", "active" } },
                new() { { "_id", 2 }, { "propertyId", 5 }, { "roomNumber", "102" }, { "startDate", Day("2026-03-05") }, { "endDate", Day("2026-03-06") }, { "reason", "Leak" }, { "status", "removed" } },
                new() { { "_id", 3 }, { "propertyId", 7 }, { "roomNumber", "1" }, { "startDate", Day("2026-03-07") }, { "endDate", Day("2026-03-09") }, { "reason", "" } },
                new() { { "_id", 4 }, { "propertyId", 9 }, { "roomNumber", "9" }, { "startDate", Day("2026-03-07") }, { "endDate", Day("2026-03-09") }, { "status", "active" } }
            },
            ["Property"] = new BsonDocument[]
            {
                new() { { "_id", 5 }, { "Name", "Sea View" }, { "PropertyCode", "SEA1" }, { "Active", true }, { "CreatedAt", Day("2024-01-02") } },
                new() { { "_id", 7 }, { "Name", "Alpine Lodge" }, { "PropertyCode", "ALP1" }, { "Active", false }, { "IsDeleted", true } },
                new() { { "_id", 9 }, { "Name", "Hidden Palace" }, { "PropertyCode", "HID1" }, { "Active", true } }
            },
            ["Room"] = new BsonDocument[]
            {
                new() { { "_id", 1 }, { "PropertyId", 5 }, { "Active", true } }, new() { { "_id", 2 }, { "PropertyId", 5 }, { "Active", true } },
                new() { { "_id", 3 }, { "PropertyId", 5 }, { "Active", false } }, new() { { "_id", 4 }, { "PropertyId", 5 }, { "Active", true }, { "IsDeleted", true } },
                new() { { "_id", 5 }, { "PropertyId", 9 }, { "Active", true } }
            },
            ["Bookings"] = new BsonDocument[]
            {
                new() { { "_id", 1 }, { "propertyId", 5 }, { "roomNumber", "1" }, { "specialRequests", new BsonArray { "Quiet room", "", BsonNull.Value, "Cot" } }, { "remarks", "=Regular" }, { "adults", 2 } },
                new() { { "_id", 2 }, { "propertyId", 5 }, { "roomNumber", "2" }, { "specialRequests", "Late arrival" } },
                new() { { "_id", 3 }, { "propertyId", 5 }, { "roomNumber", "3" }, { "specialRequests", new BsonArray() } },
                new() { { "_id", 4 }, { "propertyId", 5 }, { "roomNumber", "4" } }
            },
            ["Guests"] = new BsonDocument[] { new() { { "_id", 1 }, { "guestId", 81L }, { "propertyId", 5 }, { "firstName", "Zoe" }, { "email", "zoe@example.com" }, { "phoneNumber", "+49 30 12" }, { "address", "@Main St 1" } } }
        };

        private readonly List<(string Collection, List<BsonDocument> Stages)> _asked = new();

        private DataQueryHandlers Handlers() => new(PipelineRunner.DatabaseOf(_data, (name, stages) => _asked.Add((name, stages))));

        private static DataQueryCondition Cond(string field, string comparison, params object[] values) =>
            new() { Field = field, Comparison = comparison, Values = values.Select(v => JsonSerializer.SerializeToElement(v)).ToList() };

        private static DataQueryRequest List(string dataSet, string columns, params DataQueryCondition[] conditions) =>
            new() { DataSet = dataSet, Columns = columns.Split(' ').ToList<string?>(), Conditions = conditions.ToList<DataQueryCondition?>() };

        private static DataQueryRequest With(DataQueryRequest list, string match = "all", int? limit = null, string? sort = null) => new()
        {
            DataSet = list.DataSet, Columns = list.Columns, Conditions = list.Conditions, Match = match, SortField = sort,
            Limit = limit is { } n ? JsonSerializer.SerializeToElement(n) : null
        };

        private static DataQueryRequest Groups(string dataSet, string by, string total = "count", params DataQueryCondition[] conditions) => new()
        {
            DataSet = dataSet, GroupBy = by.Split(' ').Select(g => (DataQueryGroup?)new DataQueryGroup { Field = g.Split(':')[0], By = g.Split(':').ElementAtOrDefault(1) }).ToList(),
            Totals = new() { new DataQueryTotal { Kind = total.Split(':')[0], Field = total.Split(':').ElementAtOrDefault(1) } }, Conditions = conditions.ToList<DataQueryCondition?>()
        };

        private static RunDataQuery Query(DataQueryRequest request, string[]? pages = null, int[]? scope = null, int[]? permitted = null) =>
            new(request, pages ?? AllPages, permitted ?? new[] { 5, 7 }, scope ?? new[] { 5, 7 });

        private Task<DataQueryResult> Run(DataQueryRequest request, string[]? pages = null, int[]? scope = null, int[]? permitted = null) =>
            Handlers().Handle(Query(request, pages, scope, permitted), default);

        private static string[] Rows(DataQueryResult result) => result.Rows.Select(r => string.Join("|",
            result.Columns.Select(c => Convert.ToString(r[c.Key], System.Globalization.CultureInfo.InvariantCulture)))).ToArray();

        private async Task<string[]> Rows(DataQueryRequest request, int[]? scope = null) => Rows(await Run(request, scope: scope));

        private Task Refused(DataQueryRequest request, params string[] pages) => Assert.ThrowsAsync<InputValidationException>(() => Run(request, pages));

        // ----- Access and scope of every new data set -----

        [Theory]
        [InlineData("staff", "firstName", "staff-master", "propertyIds")]
        [InlineData("roomBlocks", "room", "bookingsReport", "propertyId")]
        [InlineData("properties", "active", "property-master", "_id")]
        public async Task IsRefusedWithoutItsPage_AndTheHotelScopeIsAlwaysItsOwnFirstStage(string dataSet, string column, string page, string idField)
        {
            await Refused(List(dataSet, column), AllPages.Where(p => p != page).ToArray());
            Assert.Empty(_asked);
            Assert.DoesNotContain(DataQueryCatalog.Describe(AllPages.Where(p => p != page).ToList(), new Dictionary<int, string>()).DataSets, s => s.Key == dataSet);

            var any = With(List(dataSet, column, Cond("property", "isNoneOf", "5"), Cond("property", "isAnyOf", "5")), match: "any");
            var limited = With(List(dataSet, column), limit: 1);
            foreach (var request in new[] { List(dataSet, column), any, limited, Groups(dataSet, "property") })
            {
                _asked.Clear();
                await Run(request, scope: new[] { 5, 9 });   // 9 is not the user's
                await Handlers().Handle(new ExportDataQuery(Query(request, scope: new[] { 5, 9 })), default);
                Assert.True(_asked.Count >= 2);
                Assert.All(_asked, a => Assert.Equal(new BsonDocument("$match", new BsonDocument(idField, new BsonDocument("$in", new BsonArray { 5 }))), a.Stages[0]));
            }
        }

        [Fact]
        public async Task TheDemoGuest_SeesTheNewDataOfTheDemoPropertyOnly_WithoutContactDetailsNotesOrTheCode()
        {
            var catalog = DataQueryCatalog.Describe(DemoGuest, new Dictionary<int, string> { [5] = "Sea View" });
            Assert.Equal(DataQueryCatalog.DataSets.Where(s => !s.WholeSystem).Select(s => s.Key), catalog.DataSets.Select(s => s.Key));
            var offered = catalog.DataSets.SelectMany(s => s.Fields.Select(f => $"{s.Key}.{f.Key}")).ToList();
            var hidden = new[]
            {
                "staff.email", "staff.phone", "guests.email", "guests.phone", "guests.address", "properties.code",
                "bookings.specialRequests", "bookings.remarks", "bookings.roomPreferences", "bookings.checkOutNotes"
            };
            foreach (var key in hidden)
            {
                Assert.DoesNotContain(key, offered);
                var (dataSet, field) = (key.Split('.')[0], key.Split('.')[1]);
                await Refused(List(dataSet, field), DemoGuest);
                await Refused(List(dataSet, "property", Cond(field, "contains", "a")), DemoGuest);
                await Refused(With(List(dataSet, "property"), sort: field), DemoGuest);
            }
            Assert.DoesNotContain("code", catalog.DataSets.Single(s => s.Key == "properties").Defaults.Columns);

            var staff = await Run(List("staff", "firstName property"), DemoGuest, new[] { 5 }, new[] { 5 });
            Assert.Equal(new[] { "eve|Sea View", "ben|Sea View", "ann|Sea View" }, Rows(staff));   // ben's other hotel is hidden too
        }

        // ----- Staff -----

        [Fact]
        public async Task APersonOfTwoHotels_NeverShowsTheHiddenOne()
        {
            Assert.Equal(new[] { "eve|Sea View", "cat|Alpine Lodge", "ben|Alpine Lodge, Sea View", "ann|Sea View" }, (await Rows(List("staff", "firstName property"))));
            Assert.Equal(new[] { "Alpine Lodge|2", "Sea View|3" }, (await Rows(Groups("staff", "property"))).Order());

            // Only one hotel is selected: the other one of ben is not told either
            Assert.Equal(new[] { "eve|Sea View", "ben|Sea View", "ann|Sea View" }, await Rows(List("staff", "firstName property"), new[] { 5 }));
            await Refused(List("staff", "firstName", Cond("property", "isAnyOf", "9")), AllPages);

            var file = await Handlers().Handle(new ExportDataQuery(Query(List("staff", "firstName property"))), default);
            Assert.Contains("ben,\"Alpine Lodge, Sea View\"", file.Csv);
            Assert.DoesNotContain("9", file.Csv);
            Assert.DoesNotContain("Hidden", file.Csv);
        }

        [Fact]
        public async Task StaffOfNoHotelOfTheUser_AreNeverCounted()
        {
            var list = await Run(List("staff", "firstName"));
            Assert.Equal(4, list.Total);   // not dan of hotel 9, and not fay who has no hotel
            Assert.Equal(new[] { "No|1", "Yes|3" }, (await Rows(Groups("staff", "active"))).Order());
            Assert.Equal(new[] { "Housekeeping|1", "Kitchen|2", "|1" }, (await Rows(Groups("staff", "department"))).Order(StringComparer.Ordinal));

            var limited = await Run(With(List("staff", "firstName"), limit: 2));
            Assert.Equal((2L, 4L), (limited.Total, limited.Matching));

            foreach (var name in new[] { "dan", "fay" }) Assert.Equal(0, (await Run(List("staff", "firstName", Cond("firstName", "is", name)))).Total);
        }

        [Fact]
        public async Task GroupsByHotel_OfStaffOfOneHotel_HaveNoGroupForAnotherOne()
        {
            Assert.Equal(new[] { "Sea View|3" }, await Rows(Groups("staff", "property", "count", Cond("property", "isAnyOf", "5"))));
            Assert.Equal(new[] { "Alpine Lodge|1" }, await Rows(Groups("staff", "property", "count", Cond("property", "isNoneOf", "5"))));   // cat; ben works in 5
        }

        [Fact]
        public async Task Staff_ReadTheirFields_AsStaffMasterDoes()
        {
            Assert.Equal(new[] { "ann|ann@example.com|+49301234567|Kitchen|Cook|Night|2024-05-02|Yes" },
                await Rows(List("staff", "firstName email phone department position shift hireDate active", Cond("firstName", "is", "ann"))));
            // A department that is gone from the list is blank, never its number. Only "false" is inactive
            Assert.Equal(new[] { "eve||Yes" }, await Rows(List("staff", "firstName department active", Cond("department", "isNoneOf", "1", "2"))));
            Assert.Equal(new[] { "ben" }, await Rows(List("staff", "firstName", Cond("active", "isNo"))));
            Assert.Equal(new[] { "ben", "ann" }, await Rows(List("staff", "firstName", Cond("department", "isAnyOf", "1"))));
        }

        [Fact]
        public async Task TheDepartmentsAndPositions_AreReadOnlyForUsersOfTheStaffData()
        {
            var with = await Handlers().Handle(new GetDataCatalogQuery(AllPages, new[] { 5 }), default);
            Assert.Equal(new[] { "Housekeeping", "Kitchen" }, with.DataSets.Single(s => s.Key == "staff").Fields.Single(f => f.Key == "department").Choices.Select(c => c.Label));

            _data.Remove("Departments");   // the strict database fails when they are asked for
            _data.Remove("Positions");
            var without = await Handlers().Handle(new GetDataCatalogQuery(AllPages.Where(p => p != "staff-master").ToList(), new[] { 5 }), default);
            Assert.DoesNotContain(without.DataSets, s => s.Key == "staff");
        }

        [Fact]
        public void ASavedStaffQuery_OpensAsItWas_AndLosesWhatTheUserMayNoLongerUse()
        {
            var hotels = new Dictionary<int, string> { [5] = "Sea View" };
            var lists = new StaffListNames(new Dictionary<int, string> { [1] = "Kitchen" }, new Dictionary<int, string>());
            var saved = new SavedDataQuery
            {
                Name = "x", Query = SavedDataQueryRules.Query(new SavedQueryChoices
                {
                    DataSet = "staff", Columns = new() { "firstName", "email", "property" }, Conditions = new() { Cond("department", "isAnyOf", "1") }
                }, AllPages, hotels, lists)
            };

            var opened = SavedDataQueryRules.Describe(saved, AllPages, hotels, lists);
            Assert.Empty(opened.Removed);
            Assert.Equal(new[] { "firstName", "email", "property" }, opened.Query!.Columns);
            Assert.Equal("1", Assert.Single(Assert.Single(opened.Query.Conditions).Values));

            var gone = SavedDataQueryRules.Describe(saved, AllPages, hotels, StaffListNames.None);   // the department was deleted
            Assert.Empty(gone.Query!.Conditions);
            Assert.Contains("Department", Assert.Single(gone.Removed));
            Assert.Null(SavedDataQueryRules.Describe(saved, AllPages.Where(p => p != "staff-master").ToList(), hotels, lists).Query);
        }

        // ----- Room blocks -----

        [Fact]
        public async Task RoomBlocks_ShowNightsAndStatus_AndStartWithTheActiveOnes()
        {
            Assert.Equal(new[] { "Alpine Lodge|1|2||Active", "Sea View|102|1|Leak|Removed", "Sea View|101|3|Paint|Active" }, await Rows(List("roomBlocks", "property room nights reason status")));

            var defaults = DataQueryCatalog.Describe(AllPages, new Dictionary<int, string>()).DataSets.Single(s => s.Key == "roomBlocks").Defaults;
            var start = Assert.Single(defaults.Conditions);
            Assert.Equal(("status", "isAnyOf", "active"), (start.Field, start.Comparison, Assert.Single(start.Values)));
            Assert.Equal(2, (await Run(List("roomBlocks", "room", Cond("status", "isAnyOf", "active")))).Total);
            Assert.Equal(new[] { "Active|5", "Removed|1" }, (await Rows(Groups("roomBlocks", "status", "sum:nights"))).Order());
        }

        // ----- Properties -----

        [Fact]
        public async Task Properties_AreOnlyTheUsersOwn_WithoutDeletedOnes_AndCountTheirActiveRooms()
        {
            Assert.Equal(new[] { "Sea View|SEA1|Yes|2024-01-02|2" }, await Rows(List("properties", "property code active createdOn rooms")));
            Assert.Equal("$lookup", _asked[^1].Stages[2].GetElement(0).Name);
            Assert.Equal(new[] { "Sea View" }, await Rows(List("properties", "property", Cond("rooms", "gt", 1))));
            Assert.Equal(new[] { "Yes|2" }, await Rows(Groups("properties", "active", "sum:rooms")));

            _asked.Clear();
            await Run(List("properties", "property"));
            Assert.DoesNotContain(_asked[0].Stages, s => s.Contains("$lookup"));   // rooms are counted only when asked for
        }

        // ----- Guest notes and contact details -----

        [Fact]
        public async Task SpecialRequests_AreReadAsAListAndAsText()
        {
            Assert.Equal(new[] { "4|", "3|", "2|Late arrival", "1|Quiet room; Cot" }, await Rows(List("bookings", "room specialRequests")));
            Assert.Equal(new[] { "1" }, await Rows(List("bookings", "room", Cond("specialRequests", "contains", "cot"))));
            Assert.Equal(new[] { "2" }, await Rows(List("bookings", "room", Cond("specialRequests", "startsWith", "late"))));

            var file = await Handlers().Handle(new ExportDataQuery(Query(List("bookings", "room specialRequests remarks"))), default);
            Assert.Contains("1,Quiet room; Cot,'=Regular", file.Csv);
            Assert.Contains("2,Late arrival,", file.Csv);
        }

        [Theory]
        [InlineData("specialRequests")]
        [InlineData("remarks")]
        [InlineData("roomPreferences")]
        [InlineData("checkOutNotes")]
        public async Task GuestNotes_NeedGuestMaster_AndCannotBeGrouped(string field)
        {
            await Run(List("bookings", field));
            await Refused(List("bookings", field), AllPages.Where(p => p != "guest-master").ToArray());
            await Refused(List("bookings", "room", Cond(field, "contains", "a")), AllPages.Where(p => p != "guest-master").ToArray());
            await Refused(Groups("bookings", field), AllPages);
        }

        [Fact]
        public async Task AnExport_KnowsWhichPrivateDataItHas()
        {
            async Task<PrivateData[]> Of(DataQueryRequest request) => (await Handlers().Handle(new ExportDataQuery(Query(request)), default)).Private.ToArray();

            Assert.Equal(new[] { PrivateData.Contact }, await Of(List("guests", "firstName email address")));
            Assert.Equal(new[] { PrivateData.Contact }, await Of(List("staff", "phone")));
            Assert.Equal(new[] { PrivateData.Notes }, await Of(List("bookings", "room remarks")));
            Assert.Empty(await Of(List("staff", "firstName")));
            Assert.Empty(await Of(List("guests", "email", Cond("firstName", "is", "nobody"))));   // a file without rows
            Assert.Empty(await Of(List("guests", "firstName", Cond("email", "contains", "example"))));   // the file itself has none
        }

        [Theory]
        [InlineData("+49 30 1234567", "'+49 30 1234567")]
        [InlineData("+49301234567", "'+49301234567")]   // a number for Excel, which would show 4.93E+10
        [InlineData("-1", "'-1")]
        [InlineData("030 1234", "030 1234")]
        [InlineData("=1+1", "'=1+1")]
        [InlineData("+49, 30", "\"'+49, 30\"")]
        public async Task PhoneNumbers_StayReadableInAFile_AndNeverRunAsAFormula(string phone, string expected)
        {
            _data["Guests"][0]["phoneNumber"] = phone;
            var file = await Handlers().Handle(new ExportDataQuery(Query(List("guests", "firstName phone"))), default);
            Assert.Equal($"First name,Phone\r\nZoe,{expected}\r\n", file.Csv);
        }

        [Fact]
        public async Task Bookings_HaveTheNewFields_AndTheFormerDefaults()
        {
            Assert.Equal(new[] { "2" }, await Rows(List("bookings", "adults", Cond("room", "is", "1"))));
            await Run(List("bookings", "children paymentMethod checkedInOn checkedOutOn originalCheckOut lastChanged"));
        }
    }
}
