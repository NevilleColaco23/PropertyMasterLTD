using System.Text.Json;
using APIUnitProject.Tests.AssistantTests;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using Moq;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Application.UserAccessReport;
using PropertyMaster.Application.UserAccounts;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>Users, menu access and activity: the data for system admins, run from the request to the rows.</summary>
    public class DataQueryAdminDataTests
    {
        private static readonly string[] EveryPage = DataQueryCatalog.DataSets.SelectMany(DataQueryCatalog.PagesOf).Append(DataQueryCatalog.QueryBuilderPage).Distinct().ToArray();
        private static readonly string[] Admin = { DataQueryCatalog.QueryBuilderPage, DataQueryCatalog.SystemAdminsOnly, DataQueryCatalog.NotTheDemoGuest };
        private static readonly string[] NotAdmin = EveryPage.Where(p => p != DataQueryCatalog.SystemAdminsOnly).ToArray();
        private static readonly string[] AdminData = { "users", "menuAccess", "activity" };

        private static DateTime At(string moment) => DateTime.SpecifyKind(DateTime.Parse(moment, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

        private sealed class Clock : TimeProvider
        {
            public DateTime Now { get; set; } = At("2026-03-15 10:00");
            public override DateTimeOffset GetUtcNow() => new(Now);
        }

        private static BsonDocument Account(int id, string name, string? email, params (int Id, BsonValue Active)[] hotels) => new()
        {
            { "_id", id }, { "UserName", name }, { "Email", (BsonValue?)email ?? BsonNull.Value }, { "Alias", $"Alias {id}" }, { "EmailConfirmed", id != 2 }, { "CreatedOn", At("2025-01-0" + id) },
            { "PasswordHash", "secret-hash" }, { "SecurityStamp", "secret-stamp" },
            { "PropertyAccessList", new BsonArray(hotels.Select(h => new BsonDocument { { "Id", h.Id }, { "IsActive", h.Active } })) }
        };

        private static BsonDocument Log(string time, int userId, string? name, string type = "Update", string entity = "Booking", object? success = null, string? message = "Changed a booking", int? hotel = null, string origin = "Server") => new()
        {
            { "_id", ObjectId.GenerateNewId() }, { "Timestamp", At(time) }, { "UserId", userId }, { "Username", (BsonValue?)name ?? BsonNull.Value }, { "ActivityType", type }, { "EntityType", entity },
            { "IsSuccess", BsonValue.Create(success ?? true) }, { "DisplayMessage", (BsonValue?)message ?? BsonNull.Value }, { "Module", entity == "User Session" ? "Account" : "Bookings" },
            { "PropertyId", hotel is { } id ? id : BsonNull.Value }, { "Origin", origin }, { "IPAddress", "203.0.113.9" }, { "UserAgent", "Firefox" }, { "SessionId", "s-1" }, { "StackTrace", "at X" }
        };

        private static BsonDocument SignIn(string time, string typed, bool success, string type = "Create", string entity = "User Session") =>
            Log(time, 0, typed, type, entity, success, $"{typed.Split('@')[0]} created a User Session");

        /// <summary>The signed-in admin may work only with hotel 5. The others are in the system too.</summary>
        private readonly Dictionary<string, BsonDocument[]> _data = new()
        {
            ["Users"] = new[]
            {
                Account(1, "ann", "ann@example.com", (5, true), (7, true)), Account(2, "Ben", "ben@example.com", (7, true), (5, false), (9, "true")),
                Account(3, "$secret", null)   // looks like a field path
            },
            ["Property"] = new BsonDocument[]
            {
                new() { { "_id", 5 }, { "Name", "Sea View" } }, new() { { "_id", 7 }, { "Name", "Alpine Lodge" } }, new() { { "_id", 9 }, { "Name", "Old Mill" }, { "IsDeleted", true } }
            },
            ["Menus"] = new BsonDocument[] { new() { { "_id", 1 }, { "label", "Rooms" } }, new() { { "_id", 2 }, { "MenuName", "Guests" } } },
            ["MenuPermissions"] = Array.Empty<BsonDocument>(),
            ["UserActivityLogs"] = Array.Empty<BsonDocument>()
        };

        private readonly Clock _clock = new();
        private readonly List<(string Collection, List<BsonDocument> Stages)> _asked = new();
        private readonly Mock<ISystemAdminStore> _admins = new(MockBehavior.Strict);
        private readonly Mock<IUserAccountAdmin> _accounts = new(MockBehavior.Strict);

        public DataQueryAdminDataTests()
        {
            _admins.Setup(a => a.AllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<SystemAdminEntry> { new(1, default, 1, null) });
            _accounts.Setup(a => a.TwoFactorUserIdsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { 1 });
        }

        private MongoDB.Driver.IMongoDatabase Database() => PipelineRunner.DatabaseOf(_data, (name, stages) => _asked.Add((name, stages)));

        private IAdminQueryData Lists(MongoDB.Driver.IMongoDatabase database) =>
            new AdminQueryData(database, new MongoUserAccessReportStore(database), _admins.Object, _accounts.Object, _clock);

        private DataQueryHandlers Handlers()
        {
            var database = Database();
            return new(database, _clock, Lists(database));
        }

        private static DataQueryCondition Cond(string field, string comparison, params object[] values) =>
            new() { Field = field, Comparison = comparison, Values = values.Select(v => JsonSerializer.SerializeToElement(v)).ToList() };

        private static DataQueryRequest List(string dataSet, string columns, params DataQueryCondition[] conditions) =>
            new() { DataSet = dataSet, Columns = columns.Split(' ').ToList<string?>(), Conditions = conditions.ToList<DataQueryCondition?>() };

        private static DataQueryRequest Any(DataQueryRequest of) => new() { DataSet = of.DataSet, Columns = of.Columns, Conditions = of.Conditions, Match = "any" };

        private static DataQueryRequest Groups(string dataSet, string by, params DataQueryCondition[] conditions) => new()
        {
            DataSet = dataSet, GroupBy = new() { new() { Field = by.Split(':')[0], By = by.Split(':').ElementAtOrDefault(1) } }, Totals = new() { new() { Kind = "count" } },
            Conditions = conditions.ToList<DataQueryCondition?>()
        };

        private static RunDataQuery Query(DataQueryRequest request, string[]? pages = null) => new(request, pages ?? Admin, new[] { 5 }, new[] { 5 });

        private Task<DataQueryResult> Run(DataQueryRequest request, string[]? pages = null) => Handlers().Handle(Query(request, pages), default);

        private Task<DataQueryExport> Export(DataQueryRequest request, string[]? pages = null) => Handlers().Handle(new ExportDataQuery(Query(request, pages)), default);

        private static string[] Rows(DataQueryResult result) => result.Rows.Select(r => string.Join("|", result.Columns.Select(c => r[c.Key]?.ToString() ?? ""))).ToArray();

        private async Task<string[]> Rows(DataQueryRequest request) => Rows(await Run(request)).Order(StringComparer.Ordinal).ToArray();

        private async Task<string> Refused(DataQueryRequest request, string[]? pages = null)
        {
            var refusal = await Assert.ThrowsAsync<InputValidationException>(() => Run(request, pages));
            await Assert.ThrowsAsync<InputValidationException>(() => Export(request, pages));
            return string.Join(" ", refusal.Errors.SelectMany(e => e.Value));
        }

        // ----- Who gets it -----

        [Fact]
        public async Task WithoutTheAdminRight_TheDataIsNowhere_AndItsListsAreNotEvenRead()
        {
            Assert.Equal(AdminData, DataQueryCatalog.DataSets.Where(s => s.WholeSystem).Select(s => s.Key));
            Assert.Equal(AdminData, DataQueryCatalog.DataSets.Where(s => s.Page == DataQueryCatalog.SystemAdminsOnly).Select(s => s.Key));

            foreach (var collection in new[] { "Users", "Menus", "MenuPermissions", "UserActivityLogs" }) _data.Remove(collection);   // the strict database fails when asked
            _data["Departments"] = _data["Positions"] = Array.Empty<BsonDocument>();
            var catalog = await Handlers().Handle(new GetDataCatalogQuery(NotAdmin, new[] { 5 }), default);
            Assert.Empty(catalog.DataSets.Select(s => s.Key).Intersect(AdminData));
            foreach (var dataSet in AdminData) Assert.Contains("not available", await Refused(List(dataSet, "property"), NotAdmin));

            // Without a source for the lists an error is thrown: nothing is ever shown with empty ones
            await Assert.ThrowsAsync<InvalidOperationException>(() => new DataQueryHandlers(Database(), _clock).Handle(Query(List("users", "userName")), default));
        }

        [Fact]
        public async Task ASavedQuery_CannotBeSavedOrOpenedWithoutTheRight()
        {
            var hotels = new Dictionary<int, string> { [5] = "Sea View" };
            var lists = await Lists(Database()).ReadAsync(AdminNeeds.Hotels);
            var choices = new SavedQueryChoices { DataSet = "activity", Columns = new() { "time", "user" }, Conditions = new() { Cond("property", "isAnyOf", "7") } };
            Assert.Throws<InputValidationException>(() => SavedDataQueryRules.Query(choices, NotAdmin, hotels));

            var saved = new SavedDataQuery { Name = "x", Query = SavedDataQueryRules.Query(choices, Admin, hotels, adminLists: lists) };
            var opened = SavedDataQueryRules.Describe(saved, Admin, hotels, adminLists: lists);
            Assert.Empty(opened.Removed);
            // The added period is saved with it, and the hotel is not one of the admin's own
            Assert.Equal(new[] { "property isAnyOf 7", "time lastDays 7" }, opened.Query!.Conditions.Select(c => $"{c.Field} {c.Comparison} {string.Join(",", c.Values)}"));

            Assert.Null(SavedDataQueryRules.Describe(saved, NotAdmin, hotels).Query);
        }

        // ----- The whole system -----

        [Fact]
        public async Task TheSelectedHotels_NeverNarrowIt_AndTheCatalogSaysSo()
        {
            var catalog = await Handlers().Handle(new GetDataCatalogQuery(Admin, new[] { 5 }), default);
            Assert.All(AdminData, key => Assert.Contains("whole system", catalog.DataSets.Single(s => s.Key == key).ScopeNote));
            Assert.Equal(new[] { "Alpine Lodge", "Old Mill (deleted)", "Sea View" }, catalog.DataSets.Single(s => s.Key == "users").Fields.Single(f => f.Key == "property").Choices.Select(c => c.Label));
            Assert.All(DataQueryCatalog.Describe(NotAdmin, new Dictionary<int, string>()).DataSets, s => Assert.Null(s.ScopeNote));

            foreach (var hotels in new[] { new[] { 5 }, Array.Empty<int>() })   // also without any hotel
                Assert.Equal(3, (await Handlers().Handle(new RunDataQuery(List("users", "userName"), Admin, hotels, hotels), default)).Total);
        }

        // ----- Users -----

        [Fact]
        public async Task Users_ShowTheirAccount_AndOnlyTheirActiveHotels()
        {
            Assert.Equal(new[]
            {
                "$secret|Alias 3||Yes|No|2025-01-03|", "Ben|Alias 2|ben@example.com|No|No|2025-01-02|Alpine Lodge", "ann|Alias 1|ann@example.com|Yes|Yes|2025-01-01|Alpine Lodge, Sea View"
            }, await Rows(List("users", "userName alias email emailConfirmed twoStepLogin createdOn property")));
            Assert.Equal(new[] { "$secret", "Ben" }, await Rows(List("users", "userName", Cond("twoStepLogin", "isNo"))));
            Assert.Equal(new[] { "Alpine Lodge|2", "Sea View|1", "|1" }, await Rows(Groups("users", "property")));
            Assert.Equal("Hotel", (await Run(Groups("users", "property"))).Columns[0].Label);

            var file = await Export(List("users", "userName email"));
            Assert.Equal(new[] { PrivateData.Contact }, file.Private);
            Assert.DoesNotContain("secret-", file.Csv);
        }

        [Fact]
        public async Task StaffGroups_AreByProperty_NotByProperties()
        {
            var field = DataQueryCatalog.Describe(EveryPage, new Dictionary<int, string>()).DataSets.Single(s => s.Key == "staff").Fields.Single(f => f.Key == "property");
            Assert.Equal(("Properties", "Property"), (field.Label, field.GroupLabel));
            await Task.CompletedTask;
        }

        // ----- Menu access -----

        private static BsonDocument Permission(int user, int menu, string level = "read") => new() { { "_id", ObjectId.GenerateNewId() }, { "UserId", user }, { "MenuID", menu }, { "AccessLevel", level }, { "isActive", true } };

        [Fact]
        public async Task MenuAccess_ShowsKnownUsersAndMenus_WithTheLevelOfTheApp()
        {
            _data["MenuPermissions"] = new[]
            {
                Permission(1, 1, " Write ").Add("From", At("0001-01-01")).Add("To", At("2026-12-31")), Permission(2, 2, "admin"), Permission(3, 1, "hidden"),
                Permission(99, 1), Permission(1, 99),   // a user and a menu that are gone
                new() { { "_id", 1 }, { "userId", 2 }, { "menuId", 1L }, { "accessLevel", "read" }, { "IsActive", false } }   // older names
            };
            Assert.Equal(new[] { "$secret|Rooms|Hidden|||Yes", "Ben|Guests|Read only|||Yes", "Ben|Rooms|Read only|||No", "ann|Rooms|Read & write||2026-12-31|Yes" },
                await Rows(List("menuAccess", "user menu accessLevel from to countsToday")));
            Assert.Equal(new[] { "$secret|1", "Ben|2", "ann|1" }, await Rows(Groups("menuAccess", "user")));
        }

        /// <summary>Every mix of what a permission can hold, for a normal user and a system admin.</summary>
        [Fact]
        public async Task CountsToday_IsExactlyMenuPermissionRule()
        {
            var now = _clock.Now;
            var actives = new (string, BsonValue?)[] { ("isActive", true), ("isActive", false), ("IsActive", true), ("isActive", "true"), ("isActive", BsonNull.Value), ("isActive", null) };
            var dates = new BsonValue?[] { null, BsonNull.Value, "2026-01-01", At("0001-01-01"), At("0001-12-31"), At("2020-01-01"), now, now.AddMilliseconds(1), now.AddMilliseconds(-1), At("2030-01-01") };
            var permissions = new List<BsonDocument>();
            foreach (var (name, active) in actives)
                foreach (var from in dates)
                    foreach (var to in dates)
                        foreach (var (fromName, toName) in new[] { ("From", "To"), ("from", "to") })
                            foreach (var user in new[] { 1, 2 })
                            {
                                var d = new BsonDocument { { "_id", permissions.Count }, { "UserId", user }, { "MenuID", 1 } };
                                if (active != null) d[name] = active;
                                if (from != null) d[fromName] = from;
                                if (to != null) d[toName] = to;
                                permissions.Add(d);
                            }
            // Both spellings at once: the first valid one decides
            permissions.Add(new() { { "_id", -1 }, { "UserId", 2 }, { "MenuID", 1 }, { "isActive", "x" }, { "IsActive", true }, { "From", "x" }, { "from", At("2030-01-01") } });

            var expression = AdminListsExpression("countsToday", await Lists(Database()).ReadAsync(AdminNeeds.Accounts | AdminNeeds.Menus | AdminNeeds.SystemAdmins));
            Assert.All(permissions, p => Assert.Equal(MenuPermissionRule.Counts(p, p["UserId"] == 1 ? null : now), ExpressionEvaluator.Eval(expression, p)!.AsBoolean));

            _data["MenuPermissions"] = permissions.ToArray();
            var expected = permissions.Count(p => MenuPermissionRule.Counts(p, p["UserId"] == 1 ? null : now));
            Assert.Equal(expected, (await Run(List("menuAccess", "user", Cond("countsToday", "isYes")))).Total);
        }

        private static BsonValue AdminListsExpression(string field, AdminLists lists) =>
            DataQueryCatalog.ForUser(DataQueryCatalog.Find("menuAccess")!, Admin, new Dictionary<int, string>(), adminLists: lists).Fields.Single(f => f.Key == field).Expression;

        // ----- Activity: the period -----

        private static DataQueryCondition[] Between(string from, string to) => new[] { Cond("time", "between", from, to) };

        [Fact]
        public async Task WithoutAPeriod_TheLast7DaysAreAdded_AndSaid()
        {
            _data["UserActivityLogs"] = new[] { Log("2026-03-15 09:05", 1, "ann"), Log("2026-03-09 00:00", 1, "ann"), Log("2026-03-08 23:59", 1, "ann") };
            foreach (var request in new[] { List("activity", "time"), Any(List("activity", "time", Cond("success", "isYes"))), Groups("activity", "time:day") })
            {
                var result = await Run(request);
                Assert.Equal(2, result.Total);
                Assert.Equal(new DataQueryDays("2026-03-09", "2026-03-15"), result.Days);
                Assert.Equal(("time", "lastDays", "7"), (result.AddedCondition!.Field, result.AddedCondition.Comparison, Assert.Single(result.AddedCondition.Values)));
            }
            Assert.Equal(new[] { "2026-03-15 09:05", "2026-03-09 00:00" }, Rows(await Run(new() { DataSet = "activity", Columns = new() { "time" }, SortField = "time", SortDirection = "desc" })));
            Assert.Contains("Time (UTC)\r\n2026-03-15 09:05\r\n", (await Export(List("activity", "time", Cond("time", "today")))).Csv);

            var chosen = await Run(List("activity", "time", Cond("time", "lastDays", 90)));
            Assert.Null(chosen.AddedCondition);
            Assert.Equal((3L, "2025-12-16"), (chosen.Total, chosen.Days!.From));
            var other = await Run(List("users", "userName"));
            Assert.Null(other.Days);
        }

        [Fact]
        public async Task ThePeriod_IsTheFirstStage_AndHasAtMost90Days()
        {
            var requests = new[]
            {
                List("activity", "time", Between("2026-01-01", "2026-03-31")),   // 90 days
                List("activity", "time", Cond("time", "after", "2025-12-31"), Cond("time", "before", "2026-04-01"))
            };
            foreach (var request in requests)
            {
                _asked.Clear();
                await Run(request);
                await Export(request);
                Assert.Equal(2, _asked.Count);
                Assert.All(_asked, a => Assert.Equal(new BsonDocument("$match", new BsonDocument("Timestamp", new BsonDocument { { "$gte", At("2026-01-01") }, { "$lt", At("2026-04-01") } })), a.Stages[0]));
            }

            foreach (var conditions in new[]
            {
                Between("2026-01-01", "2026-04-01"), new[] { Cond("time", "lastDays", 91) }, new[] { Cond("time", "nextDays", 91) }, new[] { Cond("time", "after", "2025-12-01") },
                new[] { Cond("time", "before", "2026-03-01") }, new[] { Cond("time", "isEmpty") }, new[] { Cond("time", "isNotEmpty") }, new[] { Cond("time", "isEmpty"), Cond("time", "today") }
            })
            {
                await Refused(List("activity", "time", conditions));
                await Refused(Any(List("activity", "time", conditions.Append(Cond("user", "is", "ann")).ToArray())));
                await Refused(Groups("activity", "user", conditions));
            }
            Assert.Contains("at most 90 days", await Refused(List("activity", "time", Between("2026-01-01", "2026-04-01"))));
        }

        [Fact]
        public async Task MatchAny_CannotGetAroundThePeriod()
        {
            _data["UserActivityLogs"] = new[] { Log("2026-03-14 09:00", 1, "ann"), Log("2026-03-14 10:00", 2, "Ben"), Log("2020-01-01", 1, "ann") };
            var any = Any(List("activity", "user", Cond("user", "is", "ann"), Cond("time", "lastDays", 7), Cond("user", "is", "nobody")));
            Assert.Equal(new[] { "ann" }, await Rows(any));
            Assert.Equal(2, (await Run(Any(List("activity", "user", Cond("time", "lastDays", 7))))).Total);
        }

        [Theory]
        [InlineData("today")]
        [InlineData("nextDays")]
        [InlineData("lastDays")]
        public async Task JustAfterMidnightInGermany_TodayIsTheUtcDay_AndNoError(string comparison)
        {
            _clock.Now = At("2026-07-14 22:30");   // 00:30 on the 15th in Germany
            _data["UserActivityLogs"] = new[] { Log("2026-07-14 22:10", 1, "ann"), Log("2026-07-13 23:00", 1, "ann") };
            var request = List("activity", "time", comparison == "today" ? Cond("time", "today") : Cond("time", comparison, 1));
            var german = new DataQueryRequest { DataSet = request.DataSet, Columns = request.Columns, Conditions = request.Conditions, LocalDate = "2026-07-15" };

            var result = await Run(german);
            Assert.Equal(new[] { "2026-07-14 22:10" }, Rows(result));
            Assert.Equal(new DataQueryDays("2026-07-14", "2026-07-14"), result.Days);
        }

        [Fact]
        public async Task ADayThatHasNotBegunInUtc_IsEmpty_AndNoError()
        {
            _clock.Now = At("2026-07-14 22:30");
            _data["UserActivityLogs"] = new[] { Log("2026-07-14 22:10", 1, "ann") };
            foreach (var condition in new[] { Cond("time", "on", "2026-07-15"), Cond("time", "after", "2026-07-14"), Cond("time", "after", "2026-07-15") })
                Assert.Equal(0, (await Run(List("activity", "time", condition))).Total);
        }

        [Fact]
        public async Task ThePeriod_DoesNotTakeThePlaceOfAnotherCondition()
        {
            var ten = Enumerable.Range(0, 10).Select(_ => Cond("success", "isYes")).ToArray();
            await Run(List("activity", "time", ten.Append(Cond("time", "today")).ToArray()));
            await Refused(List("activity", "time", ten.Append(Cond("success", "isYes")).ToArray()));
        }

        // ----- Activity: what somebody typed to sign in -----

        private const string Typed = "Hunter2!pass";

        [Fact]
        public async Task TextTypedInAFailedSignIn_IsNeverShownFilteredGroupedOrExported()
        {
            _data["UserActivityLogs"] = new[]
            {
                SignIn("2026-03-14 08:00", Typed, false), SignIn("2026-03-14 08:01", Typed, false, "Login", "Session"), SignIn("2026-03-14 08:02", $"{Typed}@example.com", false),
                Log("2026-03-14 08:03", 0, Typed, success: false, message: $"{Typed} asked"), Log("2026-03-14 08:04", 0, Typed, message: $"{Typed} asked"),   // no signed-in user
                Log("2026-03-14 08:05", 2, Typed, "Create", "User Session", false, $"{Typed} created a User Session")   // signed in, and tried again
            };
            var everything = string.Join(" ", DataQueryCatalog.Find("activity")!.Fields.Select(f => f.Key));
            var shown = await Run(List("activity", everything));
            Assert.Equal(6, shown.Total);
            Assert.All(shown.Rows, r => Assert.Null(r["user"]));
            Assert.Equal(4, shown.Rows.Count(r => (string?)r["message"] == "Failed sign-in"));
            Assert.Equal(2, shown.Rows.Count(r => r["message"] == null));

            Assert.DoesNotContain("Hunter2", JsonSerializer.Serialize(shown));
            Assert.DoesNotContain("Hunter2", (await Export(List("activity", everything))).Csv);
            Assert.Equal(new[] { "|6" }, await Rows(Groups("activity", "user")));
            Assert.DoesNotContain("Hunter2", (await Export(Groups("activity", "user"))).Csv);
            foreach (var field in new[] { "user", "message", "module" })
                foreach (var comparison in new[] { "is", "contains", "startsWith" })
                    Assert.Equal(0, (await Run(List("activity", "time", Cond(field, comparison, "Hunter2")))).Total);

            var limited = List("activity", everything);
            Assert.DoesNotContain("Hunter2", JsonSerializer.Serialize(await Run(new() { DataSet = "activity", Columns = limited.Columns, SortField = "user", Limit = JsonSerializer.SerializeToElement(3) })));
        }

        [Fact]
        public async Task AFailedSignIn_ShowsTheUser_OnlyWhenTheAccountExists()
        {
            _data["UserActivityLogs"] = new[]
            {
                SignIn("2026-03-14 08:00", "ANN", false), SignIn("2026-03-14 08:01", " Ben@Example.com ", false), SignIn("2026-03-14 08:02", "annn", false), SignIn("2026-03-14 08:03", "", false),
                SignIn("2026-03-14 08:04", "ann@example.com", true)
            };
            Assert.Equal(new[]
            {
                "2026-03-14 08:00|ann|Failed sign-in|No", "2026-03-14 08:01|Ben|Failed sign-in|No", "2026-03-14 08:02||Failed sign-in|No", "2026-03-14 08:03||Failed sign-in|No",
                "2026-03-14 08:04|ann|ann created a User Session|Yes"
            }, await Rows(List("activity", "time user message success")));
            Assert.Equal(2, (await Run(List("activity", "time", Cond("user", "is", "ann")))).Total);
            Assert.Equal(4, (await Run(List("activity", "time", Cond("message", "is", "Failed sign-in")))).Total);
        }

        [Fact]
        public async Task OtherActivity_ShowsItsUserActionHotelAndMessage_ButNoMessageOfABrowser()
        {
            _data["UserActivityLogs"] = new[]
            {
                Log("2026-03-14 08:00", 1, "ann", "StatusChange", hotel: 7), Log("2026-03-14 08:01", 2, "Ben", "Brand new", success: false, hotel: 99),
                Log("2026-03-14 08:02", 2, "Ben", message: "typed by a browser", origin: "Client")
            };
            Assert.Equal(new[]
            {
                "ann|Status change|Bookings|Alpine Lodge|Yes|Changed a booking", "Ben|Other|Bookings||No|Changed a booking", "Ben|Update|Bookings||Yes|"
            }.Order(StringComparer.Ordinal), await Rows(List("activity", "user action module property success message")));
            Assert.Equal(1, (await Run(List("activity", "time", Cond("property", "isAnyOf", "7")))).Total);

            await Refused(Groups("activity", "message"));
            Assert.Equal(new[] { PrivateData.Messages }, (await Export(List("activity", "message"))).Private);
        }

        // ----- Suggestions -----

        private async Task<(DataQuerySuggestResult Result, QuerySuggesterRequest Asked)> Suggest(string dataSet, string[] pages, object[]? conditions = null)
        {
            QuerySuggesterRequest? asked = null;
            var ai = new Mock<IQuerySuggester>();
            ai.Setup(a => a.SuggestAsync(It.IsAny<QuerySuggesterRequest>(), It.IsAny<CancellationToken>()))
                .Callback((QuerySuggesterRequest r, CancellationToken _) => asked = r)
                .ReturnsAsync(new QuerySuggesterAnswer(JsonSerializer.Serialize(new
                {
                    language = "en", mentionsCancelledOrStatus = false, dataSet, columns = Array.Empty<string>(), match = "all", conditions = conditions ?? Array.Empty<object>(),
                    groupBy = Array.Empty<object>(), totals = Array.Empty<object>(), sortField = (string?)null, sortDirection = "asc", limit = (int?)null, notUnderstood = Array.Empty<string>()
                })));
            var policy = new Mock<IAssistantAccessPolicy>();
            policy.Setup(p => p.CheckAsync(It.IsAny<AssistantCaller>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AssistantAccessResult(AssistantAccessStatus.Allowed, 5, 1));
            _data["Departments"] = _data["Positions"] = Array.Empty<BsonDocument>();
            var result = await new SuggestDataQueryHandler(Database(), ai.Object, policy.Object, new FakeUsageStore(), new FakeClock(), NullLogger<SuggestDataQueryHandler>.Instance)
                .Handle(new SuggestDataQuery(new SuggestDataQueryRequest { Text = "what did people do" }, new AssistantCaller(7, false), pages, new[] { 5 }), default);
            return (result, asked!);
        }

        [Fact]
        public async Task ASuggestion_NeedsTheRight_AndSendsTheAiNoNames()
        {
            foreach (var dataSet in AdminData)
            {
                var (refused, asked) = await Suggest(dataSet, NotAdmin);
                Assert.Equal(DataQuerySuggestOutcome.Unusable, refused.Outcome);
                Assert.Empty(asked.Catalog.DataSets.Select(s => s.Key).Intersect(AdminData));
            }

            _data.Remove("Users");   // the strict database fails when it is asked for
            _data.Remove("Menus");
            var (allowed, sent) = await Suggest("users", EveryPage);
            Assert.Equal(DataQuerySuggestOutcome.Suggested, allowed.Outcome);
            var told = JsonSerializer.Serialize(sent.Catalog);
            Assert.All(new[] { "ann", "Ben", "Rooms Master", "Alpine Lodge", "Old Mill" }, name => Assert.DoesNotContain($"\"{name}\"", told));
            Assert.Contains("\"Sea View\"", told);
        }

        [Fact]
        public async Task ASuggestionForActivity_ShowsItsPeriodBeforeItRuns()
        {
            var (without, _) = await Suggest("activity", Admin);
            var added = Assert.Single(without.Suggestion!.Query.Conditions);
            Assert.Equal(("time", "lastDays", "7"), (added.Field, added.Comparison, Assert.Single(added.Values)));
            Assert.Equal(("time", "desc"), (without.Suggestion.Query.SortField, without.Suggestion.Query.SortDirection));

            var (with, _) = await Suggest("activity", Admin, new object[]
            {
                new { field = "time", comparison = "after", values = new[] { "2026-01-01" } }, new { field = "time", comparison = "before", values = new[] { "2026-02-01" } }
            });
            Assert.Equal(new[] { "after", "before" }, with.Suggestion!.Query.Conditions.Select(c => c.Comparison));
            Assert.Empty(with.Suggestion.NotUnderstood);

            var (tooLong, _) = await Suggest("activity", Admin, new object[] { new { field = "time", comparison = "lastDays", values = new[] { "365" } } });
            Assert.Contains("Time (UTC)", Assert.Single(tooLong.Suggestion!.NotUnderstood));
            Assert.Equal("7", Assert.Single(Assert.Single(tooLong.Suggestion.Query.Conditions).Values));
        }
    }
}
