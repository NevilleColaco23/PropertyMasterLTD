using MongoDB.Bson;
using PropertyMaster.Domain.Bookings;
using Xunit;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace APIUnitProject.Tests.DomainTests
{
    /// <summary>A booking keeps its status as a name (status) and as an id into the BookingStatuses master (statusId).</summary>
    public class BookingStatusIdTests
    {
        [Theory]
        [InlineData("confirmed", BookingStatuses.ConfirmedId)]
        [InlineData("checkedin", BookingStatuses.CheckedInId)]
        [InlineData("checkedout", BookingStatuses.CheckedOutId)]
        [InlineData("cancelled", BookingStatuses.CancelledId)]
        public void EachStatusName_HasItsMasterId(string status, long expected)
            => Assert.Equal(expected, BookingStatuses.IdOf(status));

        [Theory]
        [InlineData("checkin", BookingStatuses.CheckedInId)]       // the old seeded spellings
        [InlineData("checkout", BookingStatuses.CheckedOutId)]
        [InlineData("canceled", BookingStatuses.CancelledId)]
        [InlineData("CheckedIn", BookingStatuses.CheckedInId)]     // case doesn't matter
        [InlineData("  CANCELLED ", BookingStatuses.CancelledId)]
        public void OldSpellingsAndCasing_MapToTheSameIds(string status, long expected)
            => Assert.Equal(expected, BookingStatuses.IdOf(status));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ABookingWithNoStatus_IsConfirmed(string? status)
            => Assert.Equal(BookingStatuses.ConfirmedId, BookingStatuses.IdOf(status));

        [Theory]
        [InlineData("pending")]
        [InlineData("confirmd")]
        public void AnUnknownName_Throws_SoATypoCantWriteTheWrongId(string status)
            => Assert.Throws<ArgumentOutOfRangeException>(() => BookingStatuses.IdOf(status));

        [Fact]
        public void TheFourIds_AreDifferent_AndDontClashWithPaymentStatusOrBookingSourceIds()
        {
            var ids = new[] { BookingStatuses.ConfirmedId, BookingStatuses.CheckedInId, BookingStatuses.CheckedOutId, BookingStatuses.CancelledId };
            Assert.Equal(4, ids.Distinct().Count());

            // payment status ...011-013 and booking source ...002-004 are already taken
            var taken = new long[] { 50000000000000002, 50000000000000003, 50000000000000004, 50000000000000011, 50000000000000012, 50000000000000013 };
            Assert.Empty(ids.Intersect(taken));
        }

        [Fact]
        public void ANewBooking_IsStoredWithBothTheNameAndTheId_InAgreement()
        {
            var doc = new BookingEntity { BookingId = "B1" }.ToBsonDocument();

            Assert.Equal("confirmed", doc["status"].AsString);
            Assert.Equal(BookingStatuses.ConfirmedId, doc["statusId"].AsInt64);
            Assert.Equal(BookingStatuses.IdOf(doc["status"].AsString), doc["statusId"].AsInt64);
        }

        [Fact]
        public void ACancelledBooking_StoresTheCancelledId()
        {
            var doc = new BookingEntity
            {
                BookingId = "B1", Status = BookingStatuses.Cancelled, StatusId = BookingStatuses.CancelledId
            }.ToBsonDocument();

            Assert.Equal("cancelled", doc["status"].AsString);
            Assert.Equal(BookingStatuses.CancelledId, doc["statusId"].AsInt64);
        }

        [Fact]
        public void TheCollectionName_IsBookingStatuses()
            => Assert.Equal("BookingStatuses", PropertyMaster.Application.MongoCollections.BookingStatusesCollection);
    }
}
