using MongoDB.Bson;
using PropertyMaster.Domain.Bookings;
using Xunit;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace APIUnitProject.Tests.DomainTests
{
    public class BookingStatusTests
    {
        [Fact]
        public void NewBooking_DefaultsToConfirmedStatus_AndOmitsCancellationFields()
        {
            var doc = new BookingEntity { BookingId = "B1" }.ToBsonDocument();

            Assert.Equal(BookingStatuses.Confirmed, doc["status"].AsString);
            Assert.False(doc.Contains("cancelledAt"));
            Assert.False(doc.Contains("cancelledBy"));
            Assert.False(doc.Contains("cancellationReason"));
        }

        [Fact]
        public void CancelledBooking_StoresStatusAndCancellationDetails_WithoutTouchingIsConfirmed()
        {
            var at = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
            var doc = new BookingEntity
            {
                BookingId = "B1",
                IsConfirmed = true,
                Status = BookingStatuses.Cancelled,
                CancelledAt = at,
                CancelledBy = 7,
                CancellationReason = "Guest changed plans"
            }.ToBsonDocument();

            Assert.Equal("cancelled", doc["status"].AsString);
            Assert.Equal(7, doc["cancelledBy"].AsInt32);
            Assert.Equal("Guest changed plans", doc["cancellationReason"].AsString);
            Assert.True(doc["isConfirmed"].AsBoolean);
        }
    }
}
