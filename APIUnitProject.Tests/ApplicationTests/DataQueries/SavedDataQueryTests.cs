using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Infrastructure.ApplicationDependencies.Services;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    public class SavedDataQueryTests
    {
        private static readonly string[] AllPages = { "query-builder", "bookingsReport", "guest-master", "rooms-master" };
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        private readonly FakeStore _store = new();

        private static SavedQueryUser User(int id = 1, string[]? pages = null, params int[] hotels) =>
            new(id, pages ?? AllPages, hotels.Length == 0 ? new[] { 5, 7 } : hotels);

        private SavedDataQueryHandlers Handlers() => new(_store, OnlyHotelNames(), TimeProvider.System);

        private static DataQueryCondition Cond(string field, string comparison, params object[] values) =>
            new() { Field = field, Comparison = comparison, Values = values.Select(v => JsonSerializer.SerializeToElement(v)).ToList() };

        private static SavedQueryChoices Bookings(params DataQueryCondition[] conditions) =>
            new() { DataSet = "bookings", Columns = new() { "room", "guestName" }, Match = "all", Conditions = conditions.ToList()!, SortField = "checkIn", SortDirection = "desc" };

        private Task<SaveDataQueryResult> Create(string? name, SavedQueryChoices? query = null, SavedQueryUser? user = null) =>
            Handlers().Handle(new CreateSavedDataQuery(user ?? User(), new SaveDataQueryRequest { Name = name, Query = query ?? Bookings() }), default);

        private Task<SaveDataQueryResult> Update(string id, string? name = null, SavedQueryChoices? query = null, SavedQueryUser? user = null) =>
            Handlers().Handle(new UpdateSavedDataQuery(user ?? User(), id, new SaveDataQueryRequest { Name = name, Query = query }), default);

        private Task<IReadOnlyList<SavedDataQueryDto>> List(SavedQueryUser? user = null) => Handlers().Handle(new ListSavedDataQueries(user ?? User()), default);

        // ----- Private to the user -----

        [Fact]
        public async Task AnotherUsersQuery_CannotBeRead_Changed_OrDeleted()
        {
            var id = (await Create("Arrivals")).Saved!.Id;
            var other = User(2);

            Assert.Empty(await List(other));
            Assert.Equal(SaveDataQueryOutcome.NotFound, (await Update(id, name: "Mine now", user: other)).Outcome);
            Assert.Equal(SaveDataQueryOutcome.NotFound, (await Update(id, query: Bookings(), user: other)).Outcome);
            Assert.False(await Handlers().Handle(new DeleteSavedDataQuery(2, id), default));

            Assert.Equal("Arrivals", Assert.Single(await List()).Name);
            Assert.True(await Handlers().Handle(new DeleteSavedDataQuery(1, id), default));
            Assert.Empty(await List());
        }

        [Theory]
        [InlineData("nonsense")]
        [InlineData("000000000000000000000000")]
        public async Task UnknownId_IsNotFound(string id)
        {
            Assert.Equal(SaveDataQueryOutcome.NotFound, (await Update(id, name: "x")).Outcome);
            Assert.False(await Handlers().Handle(new DeleteSavedDataQuery(1, id), default));
        }

        [Fact]
        public async Task EveryDatabaseFilter_HasTheUserId()
        {
            var filters = new List<BsonDocument>();
            void Keep(FilterDefinition<SavedDataQuery> f) =>
                filters.Add(f.Render(BsonSerializer.SerializerRegistry.GetSerializer<SavedDataQuery>(), BsonSerializer.SerializerRegistry));
            var queries = new Mock<IMongoCollection<SavedDataQuery>>(MockBehavior.Strict);
            queries.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<SavedDataQuery>>(), It.IsAny<FindOptions<SavedDataQuery, SavedDataQuery>>(), It.IsAny<CancellationToken>()))
                .Callback((FilterDefinition<SavedDataQuery> f, FindOptions<SavedDataQuery, SavedDataQuery> _, CancellationToken _) => Keep(f))
                .ReturnsAsync(Mock.Of<IAsyncCursor<SavedDataQuery>>());
            queries.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<SavedDataQuery>>(), It.IsAny<UpdateDefinition<SavedDataQuery>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                .Callback((FilterDefinition<SavedDataQuery> f, UpdateDefinition<SavedDataQuery> _, UpdateOptions _, CancellationToken _) => Keep(f))
                .ReturnsAsync(new UpdateResult.Acknowledged(0, 0, null));
            queries.Setup(c => c.DeleteOneAsync(It.IsAny<FilterDefinition<SavedDataQuery>>(), It.IsAny<CancellationToken>()))
                .Callback((FilterDefinition<SavedDataQuery> f, CancellationToken _) => Keep(f)).ReturnsAsync(new DeleteResult.Acknowledged(0));
            var store = new MongoSavedDataQueryStore(Database(queries.Object));
            var id = ObjectId.GenerateNewId();

            await store.ListAsync(3, default);
            Assert.Equal(SaveDataQueryOutcome.NotFound, await store.UpdateAsync(3, id, "x", null, DateTime.UtcNow, default));
            Assert.False(await store.DeleteAsync(3, id, default));

            Assert.Equal(3, filters.Count);
            Assert.All(filters, f => Assert.Equal(3, f["userId"].AsInt32));
            Assert.All(filters.Skip(1), f => Assert.Equal(id, f["_id"].AsObjectId));
        }

        // ----- Names and the limit -----

        [Fact]
        public async Task Name_Is1To80Characters_WithoutSpacesAround()
        {
            foreach (var name in new[] { null, "", "   ", new string('x', 81) })
                Assert.Contains("1 to 80", (await Assert.ThrowsAsync<InputValidationException>(() => Create(name))).Errors["name"][0]);
            Assert.Equal(new string('x', 80), (await Create($" {new string('x', 80)} ")).Saved!.Name);
        }

        [Fact]
        public async Task Name_IsUniqueForTheUser_WhateverTheCapitals()
        {
            var first = (await Create("Arrivals")).Saved!;
            var second = (await Create("Departures")).Saved!;

            Assert.Equal(SaveDataQueryOutcome.NameTaken, (await Create("ARRIVALS")).Outcome);
            Assert.Equal(SaveDataQueryOutcome.NameTaken, (await Update(second.Id, name: "arrivals")).Outcome);
            Assert.Equal("ARRIVALS", (await Update(first.Id, name: "ARRIVALS")).Saved!.Name);   // its own name
            Assert.Equal(SaveDataQueryOutcome.Saved, (await Create("Arrivals", user: User(2))).Outcome);
        }

        [Fact]
        public async Task AtMost50_ForEachUser()
        {
            for (var i = 0; i < 50; i++) Assert.Equal(SaveDataQueryOutcome.Saved, (await Create($"Query {i}")).Outcome);
            Assert.Equal(SaveDataQueryOutcome.LimitReached, (await Create("One more")).Outcome);
            Assert.Equal(SaveDataQueryOutcome.Saved, (await Create("One more", user: User(2))).Outcome);
        }

        // ----- What is stored -----

        [Fact]
        public async Task RelativeDates_StayRelative_AndNothingElseIsStored()
        {
            var saved = (await Create("Soon", Bookings(Cond("checkIn", "nextDays", 7), Cond("balance", "gt", 100.5), Cond("room", "is", " 12 ")))).Saved!;

            Assert.Equal(new[] { "checkIn nextDays 7", "balance gt 100.5", "room is 12" }, saved.Query!.Conditions.Select(c => $"{c.Field} {c.Comparison} {c.Values[0]}"));
            var document = Assert.Single(_store.Queries).ToBsonDocument();
            Assert.Equal(new[] { "_id", "createdAt", "name", "nameKey", "query", "updatedAt", "userId" }, document.Names.Order());
            Assert.Equal(new[] { "columns", "conditions", "dataSet", "match", "sortDirection", "sortField" }, document["query"].AsBsonDocument.Names.Order());
        }

        // ----- Only the first N -----

        private static SavedQueryChoices First(object limit, string sortField = "balance") => new()
        {
            DataSet = "bookings", Columns = new() { "room" }, SortField = sortField, SortDirection = "desc", Limit = JsonSerializer.SerializeToElement(limit)
        };

        [Fact]
        public async Task TheLimit_IsSaved_AndOpensAgain()
        {
            Assert.Equal(5, (await Create("Highest", First(5))).Saved!.Query!.Limit);
            var stored = Assert.Single(_store.Queries).ToBsonDocument();
            Assert.Equal(5, stored["query"]["limit"].AsInt32);

            _store.Queries[0] = BsonSerializer.Deserialize<SavedDataQuery>(stored);
            var opened = Assert.Single(await List());
            Assert.Equal((5, "balance"), (opened.Query!.Limit, opened.Query.SortField));
            Assert.Empty(opened.Removed);

            await Assert.ThrowsAsync<InputValidationException>(() => Create("Wrong", First(1001)));
            Assert.Null((await Update(opened.Id, query: Bookings())).Saved!.Query!.Limit);   // cleared by hand
        }

        [Fact]
        public async Task TheLimit_IsLeftOut_WhenItsOrderIsGone()
        {
            await Create("Highest", First(5));
            _store.Queries[0].Query.SortField = "gone";

            var opened = Assert.Single(await List());
            Assert.Null(opened.Query!.Limit);
            Assert.Equal(new[] { "the sorting by a field that is no longer offered", "the limit to the first 5" }, opened.Removed);
        }

        // ----- Groups and totals -----

        private static SavedQueryChoices Grouped(string field, string? by, params (string Kind, string? Field)[] totals) => new()
        {
            DataSet = "bookings", GroupBy = new() { new DataQueryGroup { Field = field, By = by } },
            Totals = totals.Select(t => (DataQueryTotal?)new DataQueryTotal { Kind = t.Kind, Field = t.Field }).ToList(), SortField = totals[0].Kind + "_" + totals[0].Field, SortDirection = "desc"
        };

        [Fact]
        public async Task GroupsAndTotals_AreSaved_AndOpenAsTheyWere()
        {
            await Create("Revenue", Grouped("checkIn", "month", ("sum", "totalPrice"), ("count", null)));

            var stored = Assert.Single(_store.Queries).ToBsonDocument();
            _store.Queries[0] = BsonSerializer.Deserialize<SavedDataQuery>(stored);
            var opened = Assert.Single(await List());

            Assert.Empty(opened.Removed);
            Assert.Empty(opened.Query!.Columns);
            Assert.Equal(new SuggestedGroup("checkIn", "month"), Assert.Single(opened.Query.GroupBy!));
            Assert.Equal(new[] { new SuggestedTotal("sum", "totalPrice"), new SuggestedTotal("count") }, opened.Query.Totals);
            Assert.Equal(("sum_totalPrice", "desc"), (opened.Query.SortField, opened.Query.SortDirection));
            Assert.DoesNotContain("currency", stored.ToString());   // the split is not a choice
        }

        [Fact]
        public async Task AQuerySavedBeforeThereWereGroups_StillOpensAsAList()
        {
            _store.Queries.Add(BsonSerializer.Deserialize<SavedDataQuery>(BsonDocument.Parse("""
                { "_id": { "$oid": "64b000000000000000000001" }, "userId": 1, "name": "Old", "nameKey": "old",
                  "query": { "dataSet": "bookings", "columns": ["room", "checkIn"], "match": "all", "conditions": [{ "field": "nights", "comparison": "gt", "values": ["2"] }], "sortField": "checkIn", "sortDirection": "desc" },
                  "createdAt": { "$date": "2026-01-01T00:00:00Z" }, "updatedAt": { "$date": "2026-01-01T00:00:00Z" } }
                """)));

            var opened = Assert.Single(await List());
            Assert.Empty(opened.Removed);
            Assert.Null(opened.Query!.GroupBy);
            Assert.Null(opened.Query.Totals);
            Assert.Null(opened.Query.Limit);
            Assert.Equal(new[] { "room", "checkIn" }, opened.Query.Columns);
            Assert.Equal(("checkIn", "desc"), (opened.Query.SortField, opened.Query.SortDirection));
            Assert.Equal("nights", Assert.Single(opened.Query.Conditions).Field);
        }

        [Fact]
        public async Task ATotalThatIsNotOfferedAnyMore_IsNamed_AndWithoutAnyLeftItIsAList()
        {
            await Create("Revenue", Grouped("source", null, ("sum", "totalPrice"), ("sum", "tax")));
            var query = _store.Queries[0].Query;

            query.Totals![1].Field = "gone";
            var opened = Assert.Single(await List());
            Assert.Equal("totalPrice", Assert.Single(opened.Query!.Totals!).Field);
            Assert.Equal("the total of a field that is no longer offered", Assert.Single(opened.Removed));

            query.Totals.RemoveAt(0);
            opened = Assert.Single(await List());
            Assert.Null(opened.Query!.GroupBy);
            Assert.NotEmpty(opened.Query.Columns);
            Assert.Contains("the groups and totals: it opens as a list", opened.Removed);
        }

        [Fact]
        public async Task GroupsTheUserCannotRun_AreNotSaved()
        {
            await Assert.ThrowsAsync<InputValidationException>(() => Create("a", Grouped("guestName", null, ("sum", "tax"))));
            await Assert.ThrowsAsync<InputValidationException>(() => Create("a", Grouped("source", null, ("sum", "room"))));
            Assert.Empty(_store.Queries);
        }

        [Theory]
        [InlineData("""{"name":"x","userId":2}""")]
        [InlineData("""{"name":"x","query":{"dataSet":"rooms","columns":["code"],"propertyIds":[5]}}""")]
        [InlineData("""{"name":"x","query":{"dataSet":"rooms","columns":["code"],"localDate":"2026-01-01"}}""")]
        public void UserId_PropertyIds_AndADate_CannotBeSent(string json) =>
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveDataQueryRequest>(json, Web));

        [Fact]
        public async Task ChoicesTheUserCannotRun_AreNotSaved()
        {
            await Assert.ThrowsAsync<InputValidationException>(() => Create("a", new SavedQueryChoices()));
            await Assert.ThrowsAsync<InputValidationException>(() => Create("a", Bookings(Cond("email", "is", "x"))));
            await Assert.ThrowsAsync<InputValidationException>(() => Create("a", Bookings(Cond("property", "isAnyOf", "99"))));
            await Assert.ThrowsAsync<InputValidationException>(() => Create("a", user: User(1, new[] { "query-builder", "bookingsReport" })));   // guestName
            await Assert.ThrowsAsync<InputValidationException>(() => Create("a", user: User(1, new[] { "query-builder", "rooms-master" })));
            Assert.Empty(_store.Queries);
        }

        // ----- Opening with fewer rights than before -----

        [Fact]
        public async Task FieldThatIsGone_IsLeftOut_AndNamed()
        {
            await Create("Guests", Bookings(Cond("room", "is", "12")));

            var opened = Assert.Single(await List(User(1, new[] { "query-builder", "bookingsReport" })));   // no Guest Master any more
            Assert.Equal(new[] { "room" }, opened.Query!.Columns);
            Assert.Single(opened.Query.Conditions);
            Assert.Equal("the column “Guest name”", Assert.Single(opened.Removed));
            Assert.Empty(Assert.Single(await List()).Removed);   // the stored query is as it was
        }

        [Fact]
        public async Task HotelThatIsGone_TakesItsWholeCondition_AndIsNeverNamed()
        {
            await Create("Hotels", Bookings(Cond("property", "isAnyOf", "5", "7"), Cond("room", "is", "12")));

            var opened = Assert.Single(await List(User(1, null, 5)));
            Assert.Equal("room", Assert.Single(opened.Query!.Conditions).Field);
            Assert.Equal("a hotel you no longer have access to", Assert.Single(opened.Removed));
            var json = JsonSerializer.Serialize(opened with { Id = "" });
            Assert.DoesNotContain("Alpine", json);
            Assert.DoesNotContain("\"7\"", json);
        }

        [Fact]
        public async Task ConditionThatIsGone_IsNamedByItsField_WithoutTheValue()
        {
            _store.Queries.Add(new SavedDataQuery
            {
                Id = ObjectId.GenerateNewId(), UserId = 1, Name = "Old", NameKey = "old",
                Query = new() { DataSet = "bookings", Columns = new() { "gone" }, SortField = "gone", Conditions = new()
                {
                    new() { Field = "status", Comparison = "isAnyOf", Values = new() { "secret" } }, new() { Field = "gone", Comparison = "is", Values = new() { "secret" } }
                } }
            });

            var opened = Assert.Single(await List());
            Assert.Equal(new[] { "the column a field that is no longer offered", "the condition on “Status”", "the condition on a field that is no longer offered", "the sorting by a field that is no longer offered" }, opened.Removed);
            Assert.Null(opened.Query!.SortField);
            Assert.NotEmpty(opened.Query.Columns);   // the usual ones
        }

        [Fact]
        public async Task DataSetThatIsGone_CannotBeOpened_ButRenamedAndDeleted()
        {
            var id = (await Create("Arrivals", Bookings(Cond("room", "is", "12")))).Saved!.Id;
            var less = User(1, new[] { "query-builder", "rooms-master" });

            Assert.Null(Assert.Single(await List(less)).Query);
            var renamed = await Update(id, name: "Old arrivals", user: less);
            Assert.Equal(("Old arrivals", true), (renamed.Saved!.Name, renamed.Saved.Query == null));
            Assert.Equal("12", Assert.Single(_store.Queries).Query.Conditions[0].Values[0]);   // renaming left the query alone
            Assert.True(await Handlers().Handle(new DeleteSavedDataQuery(1, id), default));
        }

        // ----- Logs -----

        [Fact]
        public async Task DatabaseErrors_NeverRepeatTheName()
        {
            var queries = new Mock<IMongoCollection<SavedDataQuery>>();
            var insert = queries.Setup(c => c.InsertOneAsync(It.IsAny<SavedDataQuery>(), It.IsAny<InsertOneOptions>(), It.IsAny<CancellationToken>()));
            insert.ThrowsAsync(CommandError());

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new MongoSavedDataQueryStore(Database(queries.Object)).InsertAsync(new SavedDataQuery { Name = "Ann Lee" }, default));
            Assert.Contains("11000", error.Message);
            Assert.DoesNotContain("Ann Lee", error.ToString());
        }

        [Fact]
        public void Requests_DoNotShowNamesOrValues_AsText()
        {
            var request = new SaveDataQueryRequest { Name = "Ann Lee", Query = Bookings(Cond("room", "is", "Ann Lee")) };
            Assert.DoesNotContain("Ann", new CreateSavedDataQuery(User(), request).ToString());
            Assert.DoesNotContain("Ann", new UpdateSavedDataQuery(User(), "1", request).ToString());
        }

        [Fact]
        public async Task Index_ThatCannotBeCreated_IsLogged_WithoutTheNames_AndTheAppGoesOn()
        {
            var indexes = new Mock<IMongoIndexManager<SavedDataQuery>>();
            indexes.Setup(i => i.CreateOneAsync(It.IsAny<CreateIndexModel<SavedDataQuery>>(), It.IsAny<CreateOneIndexOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(CommandError());
            var queries = new Mock<IMongoCollection<SavedDataQuery>>();
            queries.Setup(c => c.Indexes).Returns(indexes.Object);
            using var services = new ServiceCollection().AddSingleton(Database(queries.Object)).BuildServiceProvider();
            var log = new ListLogger();
            using var initializer = new SavedDataQueryIndexInitializer(services.GetRequiredService<IServiceScopeFactory>(), log);

            await initializer.StartAsync(default);
            await initializer.ExecuteTask!;   // would throw, and stop the app, if the error got out

            Assert.Contains("11000", Assert.Single(log.Lines));
            Assert.DoesNotContain("Ann Lee", log.Lines[0]);
        }

        [Fact]
        public void Index_IsUnique_ForUserAndName()
        {
            var keys = MongoSavedDataQueryStore.UniqueName.Keys.Render(BsonSerializer.SerializerRegistry.GetSerializer<SavedDataQuery>(), BsonSerializer.SerializerRegistry);
            Assert.Equal(new[] { "userId", "nameKey" }, keys.Names);
            Assert.True(MongoSavedDataQueryStore.UniqueName.Options.Unique);
        }

        private static MongoCommandException CommandError() => new(
            new MongoDB.Driver.Core.Connections.ConnectionId(new MongoDB.Driver.Core.Servers.ServerId(new MongoDB.Driver.Core.Clusters.ClusterId(), new System.Net.DnsEndPoint("localhost", 1))),
            "dup key: { nameKey: \"Ann Lee\" }", new BsonDocument("x", "Ann Lee"), new BsonDocument("code", 11000));

        private static IMongoDatabase Database(IMongoCollection<SavedDataQuery> queries)
        {
            var database = new Mock<IMongoDatabase>();
            database.Setup(d => d.GetCollection<SavedDataQuery>(MongoCollections.SavedDataQueriesCollection, null)).Returns(queries);
            return database.Object;
        }

        private static IMongoDatabase OnlyHotelNames()
        {
            var properties = new Mock<IMongoCollection<BsonDocument>>();
            properties.Setup(p => p.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    var cursor = new Mock<IAsyncCursor<BsonDocument>>();
                    cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
                    cursor.Setup(c => c.Current).Returns(new[] { new BsonDocument { ["_id"] = 5, ["Name"] = "Sea View" }, new BsonDocument { ["_id"] = 7, ["Name"] = "Alpine Lodge" } });
                    return cursor.Object;
                });
            var database = new Mock<IMongoDatabase>(MockBehavior.Strict);
            database.Setup(d => d.GetCollection<BsonDocument>(MongoCollections.PropertyCollection, null)).Returns(properties.Object);
            return database.Object;
        }

        private sealed class ListLogger : ILogger<SavedDataQueryIndexInitializer>
        {
            public List<string> Lines { get; } = new();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel level) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) => Lines.Add(format(state, ex) + ex);
        }

        private sealed class FakeStore : ISavedDataQueryStore
        {
            public List<SavedDataQuery> Queries { get; } = new();

            public Task<IReadOnlyList<SavedDataQuery>> ListAsync(int userId, CancellationToken ct) =>
                Task.FromResult<IReadOnlyList<SavedDataQuery>>(Queries.Where(q => q.UserId == userId).ToList());

            public Task<bool> InsertAsync(SavedDataQuery query, CancellationToken ct) { Queries.Add(query); return Task.FromResult(true); }

            public Task<SaveDataQueryOutcome> UpdateAsync(int userId, ObjectId id, string? name, SavedQueryDocument? query, DateTime updatedAt, CancellationToken ct)
            {
                var found = Queries.FirstOrDefault(q => q.UserId == userId && q.Id == id);
                if (found == null) return Task.FromResult(SaveDataQueryOutcome.NotFound);
                if (name != null) (found.Name, found.NameKey) = (name, SavedDataQueryRules.NameKey(name));
                if (query != null) found.Query = query;
                found.UpdatedAt = updatedAt;
                return Task.FromResult(SaveDataQueryOutcome.Saved);
            }

            public Task<bool> DeleteAsync(int userId, ObjectId id, CancellationToken ct) => Task.FromResult(Queries.RemoveAll(q => q.UserId == userId && q.Id == id) == 1);
        }
    }
}
