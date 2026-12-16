using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Application.Bookings.Services;
using PropertyMaster.Application.Services;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// Booking create, move, date change and cancel each write exactly one activity-log record (the action filter
    /// no longer logs them), with the booking's property, and a log that can't be written never fails the booking.
    /// </summary>
    public class BookingActivityLoggingTests
    {
        private const int PropertyId = 12;
        private const int UserId = 7;
        private const string BookingId = "BK00000001";

        private readonly List<UserActivityLog> _written = new();
        private readonly Mock<IActivityLogWriter> _writer = new();
        private readonly FakeMongo _mongo = new();

        public BookingActivityLoggingTests()
        {
            _writer.Setup(w => w.WriteAsync(It.IsAny<UserActivityLog>(), It.IsAny<CancellationToken>()))
                .Callback<UserActivityLog, CancellationToken>((log, _) => _written.Add(log))
                .Returns(Task.CompletedTask);
            _mongo.Users.Add(new BsonDocument { { "_id", UserId }, { "UserName", "jane" } });
        }

        private BookingActivityLogger Logger() => new(_mongo.Database, _writer.Object);

        private static BookingEntity ExistingBooking(string status = "confirmed") => new()
        {
            BookingId = BookingId,
            PropertyId = PropertyId,
            RoomNumber = "101",
            CheckInDate = new DateTime(2026, 12, 10),
            CheckOutDate = new DateTime(2026, 12, 12),
            TotalPrice = 200,
            Status = status
        };

        private CreateBookingCommandHandler CreateHandler()
        {
            var counter = new Mock<ICounterService>();
            counter.Setup(c => c.GetNextSequenceValue(It.IsAny<string>())).ReturnsAsync(1);
            return new CreateBookingCommandHandler(_mongo.Database, counter.Object, Logger());
        }

        private static CreateBookingCommand CreateCommand(DateTime checkIn, DateTime checkOut) =>
            new(PropertyId, 5, "101", checkIn, checkOut, 2, 200, 1, 1, null, true, UserId);

        private void SetUpCreate()
        {
            _mongo.Rooms.Add(new BsonDocument { { "roomNumber", "101" }, { "propertyId", PropertyId } });
            _mongo.Guests.Add(new BsonDocument { { "guestId", 5L }, { "propertyId", PropertyId } });
        }

        // ---------- one record per successful action ----------

        [Fact]
        public async Task CreateBooking_WritesOneRecord()
        {
            SetUpCreate();
            var booking = await CreateHandler().Handle(CreateCommand(new DateTime(2026, 12, 10), new DateTime(2026, 12, 12)), CancellationToken.None);

            var log = Assert.Single(_written);
            Assert.True(log.IsSuccess);
            Assert.Equal(ActivityType.Create, log.ActivityType);
            Assert.Equal("BookingCreate", log.Metadata!["OperationType"]);
            Assert.StartsWith($"jane created booking {booking.BookingId} for Room 101", log.DisplayMessage);
            AssertBookingFields(log);
        }

        [Fact]
        public async Task MoveBooking_WritesOneRecord()
        {
            _mongo.Bookings.Enqueue(ExistingBooking());
            _mongo.Rooms.Add(new BsonDocument { { "roomNumber", "204" } });

            await new MoveBookingCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger())
                .Handle(new MoveBookingCommand(BookingId, "204", UserId), CancellationToken.None);

            var log = Assert.Single(_written);
            Assert.True(log.IsSuccess);
            Assert.Equal("BookingMove", log.Metadata!["OperationType"]);
            Assert.Equal($"jane moved booking {BookingId} from Room 101 to Room 204", log.DisplayMessage);
            AssertBookingFields(log);
        }

        [Fact]
        public async Task UpdateBookingDates_WritesOneRecord()
        {
            _mongo.Bookings.Enqueue(ExistingBooking());

            await new UpdateBookingDatesCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger())
                .Handle(new UpdateBookingDatesCommand(BookingId, new DateTime(2026, 12, 11), new DateTime(2026, 12, 14), UserId), CancellationToken.None);

            var log = Assert.Single(_written);
            Assert.True(log.IsSuccess);
            Assert.Equal("BookingDateUpdate", log.Metadata!["OperationType"]);
            Assert.StartsWith($"jane changed booking {BookingId} dates", log.DisplayMessage);
            AssertBookingFields(log);
        }

        [Fact]
        public async Task CancelBooking_WritesOneRecord()
        {
            _mongo.Bookings.Enqueue(ExistingBooking());

            await new CancelBookingCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger(), Mock.Of<IBookingCancellationNotifier>())
                .Handle(new CancelBookingCommand(BookingId, UserId, "Guest asked"), CancellationToken.None);

            var log = Assert.Single(_written);
            Assert.True(log.IsSuccess);
            Assert.Equal(ActivityType.Delete, log.ActivityType);
            Assert.Equal("BookingCancellation", log.Metadata!["OperationType"]);
            Assert.Equal("Guest asked", log.Metadata!["CancellationReason"]);
            AssertBookingFields(log);
        }

        private static void AssertBookingFields(UserActivityLog log)
        {
            Assert.Equal(UserId, log.UserId);
            Assert.Equal("jane", log.Username);
            Assert.Equal(PropertyId, log.PropertyId);
            Assert.Equal("Booking", log.EntityType);
            Assert.Equal(BookingActivityLogger.Module, log.Module);
            Assert.Equal("Server", log.Origin);
            Assert.NotNull(log.DurationMs);
        }

        // ---------- one failure record per failed action ----------

        [Fact]
        public async Task CreateBooking_Failure_WritesOneFailureRecord()
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CreateHandler().Handle(CreateCommand(new DateTime(2026, 12, 12), new DateTime(2026, 12, 10)), CancellationToken.None));

            var log = Assert.Single(_written);
            Assert.False(log.IsSuccess);
            Assert.Equal("BookingCreate", log.Metadata!["OperationType"]);
            Assert.Equal(PropertyId, log.PropertyId);
            Assert.NotNull(log.ErrorMessage);
        }

        [Fact]
        public async Task MoveBooking_Failure_WritesOneFailureRecordWithTheBookingsProperty()
        {
            _mongo.Bookings.Enqueue(ExistingBooking()); // the target room doesn't exist

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new MoveBookingCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger())
                    .Handle(new MoveBookingCommand(BookingId, "999", UserId), CancellationToken.None));

            var log = Assert.Single(_written);
            Assert.False(log.IsSuccess);
            Assert.Equal("BookingMove", log.Metadata!["OperationType"]);
            Assert.Equal(PropertyId, log.PropertyId);
        }

        [Fact]
        public async Task UpdateBookingDates_Failure_WritesOneFailureRecord()
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new UpdateBookingDatesCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger())
                    .Handle(new UpdateBookingDatesCommand(BookingId, new DateTime(2026, 12, 14), new DateTime(2026, 12, 11), UserId), CancellationToken.None));

            var log = Assert.Single(_written);
            Assert.False(log.IsSuccess);
            Assert.Equal("BookingDateUpdate", log.Metadata!["OperationType"]);
        }

        [Fact]
        public async Task CancelBooking_Failure_WritesOneFailureRecord()
        {
            _mongo.Bookings.Enqueue(ExistingBooking("cancelled"));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new CancelBookingCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger(), Mock.Of<IBookingCancellationNotifier>())
                    .Handle(new CancelBookingCommand(BookingId, UserId), CancellationToken.None));

            var log = Assert.Single(_written);
            Assert.False(log.IsSuccess);
            Assert.Equal("BookingCancellation", log.Metadata!["OperationType"]);
            Assert.Equal(PropertyId, log.PropertyId);
        }

        // ---------- a failed log write never fails the booking ----------

        [Fact]
        public async Task FailingLogWrite_DoesNotFailTheBookingActions()
        {
            _writer.Setup(w => w.WriteAsync(It.IsAny<UserActivityLog>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException("database unreachable"));
            SetUpCreate();
            _mongo.Rooms.Add(new BsonDocument { { "roomNumber", "204" } });

            var created = await CreateHandler().Handle(CreateCommand(new DateTime(2026, 12, 10), new DateTime(2026, 12, 12)), CancellationToken.None);
            Assert.Equal(PropertyId, created.PropertyId);

            _mongo.Bookings.Enqueue(ExistingBooking());
            var moved = await new MoveBookingCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger())
                .Handle(new MoveBookingCommand(BookingId, "204", UserId), CancellationToken.None);
            Assert.Equal("204", moved.RoomNumber);

            _mongo.Bookings.Enqueue(ExistingBooking());
            var redated = await new UpdateBookingDatesCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger())
                .Handle(new UpdateBookingDatesCommand(BookingId, new DateTime(2026, 12, 11), new DateTime(2026, 12, 14), UserId), CancellationToken.None);
            Assert.Equal(new DateTime(2026, 12, 14), redated.CheckOutDate);

            _mongo.Bookings.Enqueue(ExistingBooking());
            var cancelled = await new CancelBookingCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database, Logger(), Mock.Of<IBookingCancellationNotifier>())
                .Handle(new CancelBookingCommand(BookingId, UserId), CancellationToken.None);
            Assert.Equal("cancelled", cancelled.Status);

            // Each action tried to log once, and only once: the failed write didn't add a "failed" record on top
            _writer.Verify(w => w.WriteAsync(It.IsAny<UserActivityLog>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
        }

        [Fact]
        public async Task FailingUserLookup_StillWritesTheRecord()
        {
            _mongo.FailUsers = true;

            await Logger().LogBookingMove(BookingId, "101", "204", UserId, propertyId: PropertyId);

            var log = Assert.Single(_written);
            Assert.Equal(BookingActivityLogger.UnknownUser, log.Username);
        }

        // ---------- which booking, and what changed ----------

        private void SetUpGuestBooking(string status = "confirmed")
        {
            _mongo.BookingDocuments.Add(new BsonDocument
            {
                { "bookingId", BookingId }, { "guestId", 5L }, { "roomNumber", "101" }, { "status", status }, { "propertyId", PropertyId }
            });
            _mongo.Guests.Add(new BsonDocument { { "guestId", 5L }, { "firstName", "John" }, { "lastName", "Smith" } });
        }

        [Fact]
        public async Task LoggedBookingAction_NamesTheGuest_AndRecordsWhatChanged()
        {
            SetUpGuestBooking();

            await Logger().LogBookingMove(BookingId, "101", "204", UserId);

            var log = Assert.Single(_written);
            Assert.Equal($"jane moved booking {BookingId} (John Smith) from Room 101 to Room 204", log.DisplayMessage);
            Assert.Equal("Room: 101 → 204", log.Metadata![ActivityDetails.ChangesKey]);
            Assert.Equal(BookingId, log.Metadata[ActivityDetails.EntityRefKey]);
        }

        [Fact]
        public async Task LoggedDateChange_RecordsOldAndNewDatesAndPrice()
        {
            await Logger().LogBookingDateUpdate(BookingId,
                new DateTime(2026, 12, 10), new DateTime(2026, 12, 12), new DateTime(2026, 12, 11), new DateTime(2026, 12, 14),
                200m, 300m, UserId);

            var changes = (string)Assert.Single(_written).Metadata![ActivityDetails.ChangesKey];
            Assert.Contains("Check-in date: 10 Dec 2026 → 11 Dec 2026", changes);
            Assert.Contains("Check-out date: 12 Dec 2026 → 14 Dec 2026", changes);
            Assert.Contains("Price: 200 → 300", changes);
        }

        [Fact]
        public async Task FilterLoggedBookingAction_HandlerDescribesTheBookingAndTheChanges()
        {
            SetUpGuestBooking(status: "checkedin");
            var details = new ActivityDetails();

            await new UndoCheckInCommandHandler(_mongo.Database, details).Handle(new UndoCheckInCommand(BookingId, UserId), CancellationToken.None);

            Assert.True(details.IsDescribed);
            Assert.Equal($"undid the check-in of booking {BookingId} (John Smith, Room 101)", details.Sentence(isSuccess: true));
            Assert.Equal($"tried to undo the check-in of booking {BookingId} (John Smith, Room 101)", details.Sentence(isSuccess: false));
            Assert.Equal(BookingId, details.EntityRef);
            Assert.Contains("Status: checkedin → confirmed", details.Changes);
        }

        [Fact]
        public void BookingTarget_LeavesOutWhatIsNotKnown()
        {
            Assert.Equal("booking B1 (John Smith, Room 101)", BookingActivity.Target("B1", "John Smith", "101"));
            Assert.Equal("booking B1 (Room 101)", BookingActivity.Target("B1", null, "101"));
            Assert.Equal("booking B1", BookingActivity.Target("B1", " ", null));
        }

        /// <summary>
        /// Just enough of IMongoDatabase for the booking handlers: finds return the documents set up per collection
        /// (Bookings returns its queue in order, then nothing), updates report one modified document.
        /// </summary>
        internal sealed class FakeMongo
        {
            public readonly Queue<BookingEntity> Bookings = new();
            public readonly List<BsonDocument> Rooms = new();
            public readonly List<BsonDocument> Guests = new();
            public readonly List<BsonDocument> Users = new();
            public readonly List<BsonDocument> BookingDocuments = new();   // the BsonDocument view of Bookings (check-in, undo, ...)
            public bool FailUsers;

            public IMongoDatabase Database { get; }

            public FakeMongo()
            {
                var db = new Mock<IMongoDatabase>();
                db.Setup(d => d.GetCollection<BookingEntity>(MongoCollections.BookingsCollection, It.IsAny<MongoCollectionSettings>()))
                    .Returns(() => BookingsCollection());
                db.Setup(d => d.GetCollection<BsonDocument>(It.IsAny<string>(), It.IsAny<MongoCollectionSettings>()))
                    .Returns<string, MongoCollectionSettings>((name, _) => DocumentCollection(name));
                Database = db.Object;
            }

            private IMongoCollection<BookingEntity> BookingsCollection()
            {
                var c = new Mock<IMongoCollection<BookingEntity>>();
                c.Setup(x => x.FindAsync(It.IsAny<FilterDefinition<BookingEntity>>(), It.IsAny<FindOptions<BookingEntity, BookingEntity>>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(() => Cursor(Bookings.Count > 0 ? new[] { Bookings.Dequeue() } : Array.Empty<BookingEntity>()));
                c.Setup(x => x.UpdateOneAsync(It.IsAny<FilterDefinition<BookingEntity>>(), It.IsAny<UpdateDefinition<BookingEntity>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));
                return c.Object;
            }

            private IMongoCollection<BsonDocument> DocumentCollection(string name)
            {
                var c = new Mock<IMongoCollection<BsonDocument>>();
                var find = c.Setup(x => x.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()));
                if (name == MongoCollections.UsersCollection && FailUsers)
                    find.ThrowsAsync(new TimeoutException("users unreachable"));
                else
                    find.ReturnsAsync(() => Cursor(name switch
                    {
                        _ when name == MongoCollections.RoomCollection => Rooms.Take(1),
                        _ when name == MongoCollections.GuestsCollection => Guests.Take(1),
                        _ when name == MongoCollections.UsersCollection => Users.Take(1),
                        _ when name == MongoCollections.BookingsCollection => BookingDocuments.Take(1),
                        _ => Enumerable.Empty<BsonDocument>()
                    }));
                c.Setup(x => x.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));
                return c.Object;
            }

            private static IAsyncCursor<T> Cursor<T>(IEnumerable<T> items)
            {
                var batch = items.ToList();
                var cursor = new Mock<IAsyncCursor<T>>();
                cursor.SetupSequence(x => x.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
                cursor.SetupSequence(x => x.MoveNext(It.IsAny<CancellationToken>())).Returns(true).Returns(false);
                cursor.Setup(x => x.Current).Returns(batch);
                return cursor.Object;
            }
        }
    }
}
