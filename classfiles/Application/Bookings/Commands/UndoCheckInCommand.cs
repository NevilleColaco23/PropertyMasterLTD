using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using MyWarehouse.Domain.Bookings;

namespace MyWarehouse.Application.Bookings.Commands
{
    /// <summary>Takes a booking back from "checked in" to "confirmed" (a check-in done by mistake).</summary>
    public class UndoCheckInCommand : IRequest<bool>
    {
        public string BookingId { get; }
        public int UserId { get; }

        public UndoCheckInCommand(string bookingId, int userId)
        {
            BookingId = bookingId;
            UserId = userId;
        }
    }

    /// <summary>
    /// Only the check-in itself is undone: the status and who/when. The guest's details and any payment taken stay,
    /// because staff entered them for real and can correct them on the Edit screen.
    /// </summary>
    public class UndoCheckInCommandHandler : IRequestHandler<UndoCheckInCommand, bool>
    {
        private readonly IMongoDatabase _database;

        public UndoCheckInCommandHandler(IMongoDatabase database) => _database = database;

        public async Task<bool> Handle(UndoCheckInCommand request, CancellationToken cancellationToken)
        {
            var f = Builders<BsonDocument>.Filter;
            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);

            var booking = await bookings.Find(f.Eq("bookingId", request.BookingId)).FirstOrDefaultAsync(cancellationToken);
            if (booking == null)
                throw new InvalidOperationException($"Booking '{request.BookingId}' not found");

            var status = booking.TryGetValue("status", out var s) && s.IsString ? s.AsString : null;
            UndoRules.ValidateUndoCheckIn(status);

            var result = await bookings.UpdateOneAsync(
                f.And(f.Eq("bookingId", request.BookingId), f.In("status", new[] { BookingStatuses.CheckedIn, BookingStatuses.LegacyCheckIn })),
                Builders<BsonDocument>.Update
                    .Set("status", BookingStatuses.Confirmed)
                    .Unset("checkedInAt")
                    .Unset("checkedInBy")
                    .Set("lastModified", DateTime.UtcNow),
                cancellationToken: cancellationToken);

            if (result.MatchedCount == 0)
                throw new InvalidOperationException("The booking was just changed. Refresh and try again");
            return true;
        }
    }
}
