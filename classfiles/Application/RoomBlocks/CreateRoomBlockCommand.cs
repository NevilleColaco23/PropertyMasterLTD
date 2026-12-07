using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.RoomBlocks
{
    public class CreateRoomBlockCommand : IRequest<RoomBlockDto>
    {
        public int PropertyId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string? Reason { get; set; }
        public int UserId { get; set; }
    }

    public class CreateRoomBlockCommandHandler : IRequestHandler<CreateRoomBlockCommand, RoomBlockDto>
    {
        private readonly IMongoDatabase _database;

        public CreateRoomBlockCommandHandler(IMongoDatabase database) => _database = database;

        public async Task<RoomBlockDto> Handle(CreateRoomBlockCommand request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.RoomNumber))
                throw new InvalidOperationException("Room number is required");
            if (request.EndDate.Date <= request.StartDate.Date)
                throw new InvalidOperationException("The end date must be after the start date");

            // Dates are whole days, kept as UTC midnight like booking dates
            var start = DateTime.SpecifyKind(request.StartDate.Date, DateTimeKind.Utc);
            var end = DateTime.SpecifyKind(request.EndDate.Date, DateTimeKind.Utc);

            // The room must exist in that property (room codes like "101" repeat across properties)
            var rooms = _database.GetCollection<BsonDocument>(MongoCollections.RoomCollection);
            var room = await rooms.Find(PropertyMaster.Application.Bookings.RoomOfProperty.Filter(request.PropertyId, request.RoomNumber))
                .FirstOrDefaultAsync(cancellationToken);
            if (room == null)
                throw new InvalidOperationException($"Room '{request.RoomNumber}' not found");

            // Can't block a room that has guests booked in that period (cancelled bookings don't count)
            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            var bf = Builders<BsonDocument>.Filter;
            var booking = await bookings.Find(bf.And(
                    bf.Eq("propertyId", request.PropertyId),
                    bf.Eq("roomNumber", request.RoomNumber),
                    bf.Nin("status", new[] { "cancelled", "Cancelled", "canceled", "Canceled" }),
                    bf.Lt("checkInDate", end),
                    bf.Gt("checkOutDate", start)))
                .FirstOrDefaultAsync(cancellationToken);
            if (booking != null)
                throw new InvalidOperationException(
                    $"Room '{request.RoomNumber}' has a booking ({booking.GetValue("bookingId", "").AsString}) in that period. Cancel or move it first.");

            if (await RoomBlockAvailability.FindOverlappingBlockAsync(
                    _database, request.PropertyId, request.RoomNumber, start, end, cancellationToken) != null)
                throw new InvalidOperationException("The room is already blocked in that period");

            var blockId = "BLK-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            var reason = string.IsNullOrWhiteSpace(request.Reason) ? string.Empty : request.Reason.Trim();

            await _database.GetCollection<BsonDocument>(MongoCollections.RoomBlocksCollection).InsertOneAsync(new BsonDocument
            {
                { "blockId", blockId },
                { "propertyId", request.PropertyId },
                { "roomNumber", request.RoomNumber },
                { "startDate", start },
                { "endDate", end },
                { "reason", reason },
                { "status", "active" },
                { "createdBy", request.UserId },
                { "createdAt", DateTime.UtcNow }
            }, cancellationToken: cancellationToken);

            return new RoomBlockDto
            {
                BlockId = blockId, PropertyId = request.PropertyId, RoomNumber = request.RoomNumber,
                StartDate = start, EndDate = end, Reason = reason
            };
        }
    }
}
