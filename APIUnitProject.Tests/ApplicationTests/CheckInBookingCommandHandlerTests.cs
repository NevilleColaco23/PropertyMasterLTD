using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Bookings.Commands;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>What the check-in asks the database and writes to the booking: who is in the room, the payment and the status guard.</summary>
    public class CheckInBookingCommandHandlerTests
    {
        private const string BookingId = "BK00000001";
        private static readonly DateTime CheckIn = new(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime CheckOut = new(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);

        private readonly BsonDocument _booking = new()
        {
            { "bookingId", BookingId }, { "propertyId", 12 }, { "roomNumber", "101" }, { "status", "confirmed" },
            { "checkInDate", CheckIn }, { "checkOutDate", CheckOut }, { "totalPrice", 9000.0 }
        };
        private BsonDocument? _inHouse;   // what the "who is in the room" search finds
        private readonly List<BsonDocument> _searches = new();
        private readonly List<(BsonDocument Filter, BsonDocument Update)> _updates = new();

        private IMongoDatabase Database()
        {
            var bookings = new Mock<IMongoCollection<BsonDocument>>();
            bookings.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((FilterDefinition<BsonDocument> filter, FindOptions<BsonDocument, BsonDocument> _, CancellationToken _) =>
                {
                    _searches.Add(Render(filter));
                    return Cursor(_searches.Count == 1 ? _booking : _inHouse);
                });
            bookings.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((FilterDefinition<BsonDocument> filter, UpdateDefinition<BsonDocument> update, UpdateOptions _, CancellationToken _) =>
                {
                    _updates.Add((Render(filter), update.Render(BsonDocumentSerializer(), BsonSerializer.SerializerRegistry).AsBsonDocument));
                    return new UpdateResult.Acknowledged(1, 1, null);
                });

            var other = new Mock<IMongoCollection<BsonDocument>>();   // users and guests: nothing found
            other.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => Cursor(null));

            var db = new Mock<IMongoDatabase>();
            db.Setup(d => d.GetCollection<BsonDocument>(It.IsAny<string>(), It.IsAny<MongoCollectionSettings>()))
                .Returns<string, MongoCollectionSettings>((name, _) => name == MongoCollections.BookingsCollection ? bookings.Object : other.Object);
            return db.Object;
        }

        private static IBsonSerializer<BsonDocument> BsonDocumentSerializer() => BsonSerializer.SerializerRegistry.GetSerializer<BsonDocument>();

        private static BsonDocument Render(FilterDefinition<BsonDocument> filter) => filter.Render(BsonDocumentSerializer(), BsonSerializer.SerializerRegistry);

        private static IAsyncCursor<BsonDocument> Cursor(BsonDocument? document)
        {
            var cursor = new Mock<IAsyncCursor<BsonDocument>>();
            cursor.SetupSequence(x => x.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
            cursor.Setup(x => x.Current).Returns(document == null ? Array.Empty<BsonDocument>() : new[] { document });
            return cursor.Object;
        }

        private Task CheckInAsync(double? received = null) =>
            new CheckInBookingCommandHandler(Database()).Handle(new CheckInBookingCommand(BookingId, new CheckInBookingRequest
            {
                UserId = 7, LocalDate = CheckIn, NumberOfGuests = 2, TotalPrice = 9000, AmountPaid = received,
                PaymentStatusId = 50000000000000012, BookingSourceId = 50000000000000002,
                Guest = new CheckInGuestRequest { FirstName = "Test", PhoneNumber = "000", IdType = "Passport", IdNumber = "X1" }
            }), CancellationToken.None);

        private BsonDocument Written() => Assert.Single(_updates).Update["$set"].AsBsonDocument;
        private string LogLine() => Assert.Single(_updates).Update["$push"]["log"].AsString;

        // ---------- the room ----------

        [Theory]
        [InlineData("2026-11-30")]   // still booked into the room
        [InlineData("2026-11-27")]   // should have left two days ago, but was never checked out
        public async Task RoomWithAGuestStillInIt_IsRefused(string otherCheckOut)
        {
            _inHouse = new BsonDocument
            {
                { "bookingId", "BK00000002" }, { "status", "checkedin" },
                { "checkInDate", CheckIn.AddDays(-5) }, { "checkOutDate", DateTime.SpecifyKind(DateTime.Parse(otherCheckOut), DateTimeKind.Utc) }
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CheckInAsync());

            Assert.Contains("Room '101'", ex.Message);
            Assert.Contains("BK00000002", ex.Message);
            Assert.Contains("Check that guest out first", ex.Message);
            Assert.Empty(_updates);
        }

        [Fact]
        public async Task RoomSearch_IsForGuestsInTheHouse_WhoseStayStartsBeforeThisOneEnds()
        {
            await CheckInAsync();

            var search = _searches[1];
            Assert.Equal(12, search["propertyId"].AsInt32);
            Assert.Equal("101", search["roomNumber"].AsString);
            Assert.Equal(BookingId, search["bookingId"]["$ne"].AsString);
            Assert.Equal(new BsonArray { "checkedin", "checkin" }, search["status"]["$in"].AsBsonArray);
            Assert.Equal(new BsonDocument("$lt", CheckOut), search["checkInDate"].AsBsonDocument);
            Assert.False(search.Contains("checkOutDate"));   // an overdue guest still counts
        }

        // ---------- the payment ----------

        [Fact]
        public async Task MoneyReceived_IsAddedToWhatWasAlreadyPaid_AndTheNewTotalIsLogged()
        {
            _booking["amountPaid"] = 2000.0;

            await CheckInAsync(received: 3000);

            Assert.Equal(5000, Written()["amountPaid"].ToDouble());
            Assert.Contains("Amount paid: 2000 → 5000", LogLine());
        }

        [Fact]
        public async Task NoMoneyReceived_LeavesTheAmountPaidAlone()
        {
            _booking["amountPaid"] = 2000.0;

            await CheckInAsync();

            Assert.False(Written().Contains("amountPaid"));
            Assert.DoesNotContain("Amount paid", LogLine());
        }

        [Fact]
        public async Task UndoCheckIn_RestoresTheAmountPaidBeforeTheCheckIn()
        {
            _booking["amountPaid"] = 2000.0;
            await CheckInAsync(received: 3000);
            _booking.Merge(Written(), overwriteExistingElements: true);
            Assert.Equal(5000, _booking["amountPaid"].ToDouble());

            _searches.Clear();
            _updates.Clear();
            await new UndoCheckInCommandHandler(Database()).Handle(new UndoCheckInCommand(BookingId, 7), CancellationToken.None);

            Assert.Equal(2000, Written()["amountPaid"].ToDouble());
        }

        // ---------- the status ----------

        [Fact]
        public async Task FinalUpdate_SkipsABookingThatIsNoLongerWaitingForCheckIn()
        {
            await CheckInAsync();

            var refused = Assert.Single(_updates).Filter["status"]["$nin"].AsBsonArray;
            Assert.Equal(new BsonArray { "checkedin", "checkin", "checkedout", "cancelled" }, refused);
        }
    }
}
