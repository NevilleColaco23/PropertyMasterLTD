using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using PropertyMaster.Application.Common.Bookings;
using PropertyMaster.Application.Models;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class BookingsListDeserializationTests
    {
        static BookingsListDeserializationTests()
        {
            // Same as WebApi/Startup.cs
            ConventionRegistry.Register("IgnoreExtraElementsTest",
                new ConventionPack { new IgnoreExtraElementsConvention(true) }, _ => true);
        }

        private static BsonDocument Booking(BsonValue id) => new BsonDocument
        {
            { "_id", id },
            { "bookingId", "HR0Y7W5LSZ" },
            { "propertyId", 1 },
            { "guestId", new BsonInt64(9000016) },
            { "roomNumber", "xxxco10" },
            { "bookingDate", new BsonDateTime(DateTime.UtcNow) },
            { "checkInDate", new BsonDateTime(DateTime.UtcNow) },
            { "checkOutDate", new BsonDateTime(DateTime.UtcNow.AddDays(1)) },
            { "numberOfGuests", 1 },
            { "totalPrice", 6 },
            { "paymentStatusId", new BsonInt64(50000000000000012) },
            { "bookingSourceId", new BsonInt64(50000000000000002) },
            { "specialRequests", new BsonArray() },
            { "isConfirmed", true },
            { "status", "cancelled" },
            { "cancelledAt", new BsonDateTime(DateTime.UtcNow) },
            { "cancelledBy", 7 },
            { "cancellationReason", "Guest changed plans" },
            { "lastModified", new BsonDateTime(DateTime.UtcNow) }
        };

        private static PagingMongoModel.PagedResult<GetBookingsListDTO> Page(BsonValue id)
            => BsonSerializer.Deserialize<PagingMongoModel.PagedResult<GetBookingsListDTO>>(new BsonDocument
            {
                { "results", new BsonArray { Booking(id) } },
                { "totalCount", new BsonArray { new BsonDocument("count", 1) } }
            });

        [Fact]
        public void CancelledBooking_WithNumericId_DeserializesIntoReportDto()
        {
            var r = Page(new BsonInt64(1)).results[0];
            Assert.Equal("1", r._id);
            Assert.Equal("cancelled", r.status);
            Assert.Equal("Guest changed plans", r.cancellationReason);
        }

        // Regression: a booking whose _id is an ObjectId made the whole report (and the Cancelled filter) return 500.
        [Fact]
        public void Booking_WithObjectId_DeserializesIntoReportDto()
        {
            var id = ObjectId.GenerateNewId();
            Assert.Equal(id.ToString(), Page(id).results[0]._id);
        }
    }
}
