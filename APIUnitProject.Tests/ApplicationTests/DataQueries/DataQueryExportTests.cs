using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Common;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.DataQueries;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    public class DataQueryExportTests
    {
        private static readonly string[] AllPages = { "query-builder", "bookingsReport", "guest-master", "rooms-master" };

        private List<BsonDocument>? _pipeline;
        private AggregateOptions? _options;

        /// <summary>A database whose bookings arrive in one batch, and that then fails when an error is given.</summary>
        private IMongoDatabase Database(IEnumerable<BsonDocument>? first = null, Exception? then = null)
        {
            var bookings = new Mock<IMongoCollection<BsonDocument>>();
            bookings.Setup(c => c.AggregateAsync(It.IsAny<PipelineDefinition<BsonDocument, BsonDocument>>(), It.IsAny<AggregateOptions>(), It.IsAny<CancellationToken>()))
                .Callback((PipelineDefinition<BsonDocument, BsonDocument> p, AggregateOptions o, CancellationToken _) =>
                {
                    var registry = MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry;
                    _pipeline = p.Render(registry.GetSerializer<BsonDocument>(), registry).Documents.ToList();
                    _options = o;
                })
                .ReturnsAsync(() => Cursor(new object?[] { first ?? Array.Empty<BsonDocument>(), then }.OfType<object>().ToArray()));

            var database = new Mock<IMongoDatabase>();
            database.Setup(d => d.GetCollection<BsonDocument>(MongoCollections.BookingsCollection, null)).Returns(bookings.Object);
            database.Setup(d => d.GetCollection<BsonDocument>(MongoCollections.PropertyCollection, null)).Returns(Found(new BsonDocument { { "_id", 5 }, { "Name", "Sea View" } }));
            database.Setup(d => d.GetCollection<BsonDocument>(MongoCollections.GuestsCollection, null))
                .Returns(Found(new BsonDocument { { "guestId", 81L }, { "firstName", "=Jörg" }, { "lastName", "Groß" } }));
            return database.Object;
        }

        private static IMongoCollection<BsonDocument> Found(BsonDocument document)
        {
            var collection = new Mock<IMongoCollection<BsonDocument>>();
            collection.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => Cursor(new object[] { new[] { document } }));
            return collection.Object;
        }

        private static IAsyncCursor<BsonDocument> Cursor(object[] batches)
        {
            var at = -1;
            var cursor = new Mock<IAsyncCursor<BsonDocument>>();
            cursor.Setup(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).Returns(() =>
                ++at < batches.Length && batches[at] is Exception error ? Task.FromException<bool>(error) : Task.FromResult(at < batches.Length));
            cursor.Setup(c => c.Current).Returns(() => (IEnumerable<BsonDocument>)batches[at]);
            return cursor.Object;
        }

        private static ExportDataQuery Ask(int[] permitted, int[] scope, string[]? pages = null, DataQueryCondition? condition = null, params string[] columns) =>
            new(new RunDataQuery(new DataQueryRequest
            {
                DataSet = "bookings", Columns = columns.ToList()!, Conditions = condition == null ? null : new() { condition }, SortField = "checkIn"
            }, pages ?? AllPages, permitted, scope));

        private static string[] Lines(string csv) => csv.TrimEnd('\r', '\n').Split("\r\n");

        private static MongoDB.Driver.Core.Connections.ConnectionId Connection => new(
            new MongoDB.Driver.Core.Servers.ServerId(new MongoDB.Driver.Core.Clusters.ClusterId(), new System.Net.DnsEndPoint("localhost", 1)));

        [Fact]
        public async Task File_HasPlainNumbersAndDates_ProtectedText_AndTheCurrency()
        {
            var database = Database(new[]
            {
                new BsonDocument { { "guestName", 81L }, { "room", "=1+1" }, { "nights", 3 }, { "checkIn", new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc) }, { "balance", -1234.5 }, { "property", 5 }, { "currency", "EUR" } },
                new BsonDocument { { "guestName", BsonNull.Value }, { "room", "@SUM(A1), \"x\"" }, { "nights", BsonNull.Value }, { "checkIn", BsonNull.Value }, { "balance", 0 }, { "property", 5 }, { "currency", "-cmd" } }
            });

            var export = await new DataQueryHandlers(database).Handle(
                Ask(new[] { 5 }, new[] { 5 }, columns: new[] { "guestName", "room", "nights", "checkIn", "balance", "property" }), default);

            Assert.Equal(new[]
            {
                "Guest name,Room,Nights,Check-in,Unpaid balance,Property,Currency",
                "'=Jörg Groß,'=1+1,3,2026-03-01,-1234.50,Sea View,EUR",
                ",\"'@SUM(A1), \"\"x\"\"\",,,0.00,Sea View,'-cmd"
            }, Lines(export.Csv));
            Assert.Equal((2, false), (export.Rows, export.HasMore));
        }

        [Fact]
        public void File_StartsWithTheUtf8Mark() => Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a' }, Csv.File("a"));

        [Fact]
        public async Task Scope_IsTheFirstStage_AndTimeAndOrderAreThoseOfARun()
        {
            await new DataQueryHandlers(Database(Array.Empty<BsonDocument>())).Handle(Ask(new[] { 5, 7 }, new[] { 7, 99 }, columns: "room"), default);

            Assert.Equal(new BsonDocument("$match", new BsonDocument("propertyId", new BsonDocument("$in", new BsonArray { 7 }))), _pipeline![0]);
            Assert.Equal(new[] { "checkIn", "_id" }, _pipeline[^2]["$sort"].AsBsonDocument.Names);
            Assert.Equal(TimeSpan.FromSeconds(10), _options!.MaxTime);
        }

        [Theory]
        [InlineData(new[] { 5 }, new int[0])]
        [InlineData(new[] { 5 }, new[] { 99 })]
        public async Task NoProperty_GivesOnlyTheHeader_WithoutAskingTheDatabase(int[] permitted, int[] scope)
        {
            var export = await new DataQueryHandlers(new Mock<IMongoDatabase>(MockBehavior.Strict).Object).Handle(Ask(permitted, scope, columns: "room"), default);
            Assert.Equal(("Room\r\n", 0), (export.Csv, export.Rows));
        }

        [Fact]
        public async Task SameFieldsAreRefused_AsInARun()
        {
            var handlers = new DataQueryHandlers(Database());
            var hotel = new DataQueryCondition { Field = "property", Comparison = "isAnyOf", Values = new() { JsonSerializer.SerializeToElement("99") } };
            foreach (var ask in new[]
            {
                Ask(new[] { 5 }, new[] { 5 }, columns: "email"),
                Ask(new[] { 5 }, new[] { 5 }, new[] { "query-builder", "bookingsReport" }, columns: "guestName"),
                Ask(new[] { 5 }, new[] { 5 }, new[] { "query-builder" }, columns: "room"),
                Ask(new[] { 5 }, new[] { 5 }, condition: hotel, columns: "room")
            })
            {
                await Assert.ThrowsAsync<InputValidationException>(() => handlers.Handle(ask.Query, default));
                await Assert.ThrowsAsync<InputValidationException>(() => handlers.Handle(ask, default));
            }
            Assert.Null(_pipeline);
        }

        [Theory]
        [InlineData(10_000, false)]
        [InlineData(10_001, true)]
        public async Task MoreThan10000Rows_AreCutOff_AndSaidSo(int found, bool more)
        {
            var export = await new DataQueryHandlers(Database(Enumerable.Range(0, found).Select(i => new BsonDocument("room", $"R{i}")).ToArray()))
                .Handle(Ask(new[] { 5 }, new[] { 5 }, columns: "room"), default);

            Assert.Equal((10_000, more), (export.Rows, export.HasMore));
            var lines = Lines(export.Csv);
            Assert.Equal((10_001, "R9999"), (lines.Length, lines[^1]));
            Assert.Equal(10_001, _pipeline![^1]["$limit"]);
        }

        [Fact]
        public async Task ErrorHalfwayThroughTheRows_GivesAnError_AndNoFile()
        {
            var rows = new[] { new BsonDocument("room", "1") };
            var ask = Ask(new[] { 5 }, new[] { 5 }, columns: "room");

            var slow = new DataQueryHandlers(Database(rows, new MongoExecutionTimeoutException(Connection, "operation exceeded time limit")));
            Assert.Equal(DataQueryHandlers.TimeoutMessage, (await Assert.ThrowsAsync<InputValidationException>(() => slow.Handle(ask, default))).Errors["query"][0]);

            var broken = new DataQueryHandlers(Database(rows, new MongoCommandException(Connection, "failed on secret", new BsonDocument("x", "secret"), new BsonDocument("code", 292))));
            Assert.DoesNotContain("secret", (await Assert.ThrowsAsync<InvalidOperationException>(() => broken.Handle(ask, default))).ToString());

            var lost = new DataQueryHandlers(Database(rows, new MongoConnectionException(Connection, "lost")));
            await Assert.ThrowsAsync<InvalidOperationException>(() => lost.Handle(ask, default));
        }
    }
}
