using MongoDB.Bson;
using MyWarehouse.Application.Bookings;
using MyWarehouse.Application.Bookings.Commands;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class BookingLogTests
    {
        private static readonly DateTime At = new(2026, 11, 29, 22, 19, 33, DateTimeKind.Utc);

        [Fact]
        public void Entry_HasTimeActionUserAndDetail()
            => Assert.Equal("2026-11-29 22:19:33 UTC | Check-in undone | by neville@example.com (user 19) | details kept",
                BookingLog.Entry("Check-in undone", "neville@example.com (user 19)", "details kept", At));

        [Fact]
        public void Entry_WithoutDetail_EndsAfterTheUser()
            => Assert.Equal("2026-11-29 22:19:33 UTC | Checked in | by user 7", BookingLog.Entry("Checked in", "user 7", null, At));

        [Fact]
        public void Entry_WithoutUser_OmitsIt()
            => Assert.Equal("2026-11-29 22:19:33 UTC | Booking created", BookingLog.Entry("Booking created", null, null, At));

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        public void Entry_IgnoresBlankDetail(string detail)
            => Assert.Equal("2026-11-29 22:19:33 UTC | Cancelled | by user 7", BookingLog.Entry("Cancelled", "user 7", detail, At));

        [Fact]
        public void Entry_UsesTheCurrentTimeByDefault()
        {
            var before = DateTime.UtcNow.AddSeconds(-2);
            var line = BookingLog.Entry("X", "user 1");
            var stamp = DateTime.Parse(line[..19]);
            Assert.InRange(stamp, before, DateTime.UtcNow.AddSeconds(2));
        }

        [Theory]
        [InlineData(1, "neville@example.com", "neville@example.com (user 1)")]
        [InlineData(1, "  neville@example.com ", "neville@example.com (user 1)")]
        [InlineData(19, null, "user 19")]
        [InlineData(19, "", "user 19")]
        [InlineData(19, "   ", "user 19")]
        public void UserLabel_IsNameAndId_OrJustTheIdWhenNoName(int id, string? name, string expected)
            => Assert.Equal(expected, BookingLog.UserLabel(id, name));

        [Fact]
        public void EntryWithAUserLabel_ReadsLikeTheExample()
            => Assert.Equal("2026-11-29 21:35:45 UTC | Checked in | by neville@example.com (user 1)",
                BookingLog.Entry("Checked in", BookingLog.UserLabel(1, "neville@example.com"), null,
                    new DateTime(2026, 11, 29, 21, 35, 45, DateTimeKind.Utc)));
    }

    public class PreCheckInSnapshotTests
    {
        [Fact]
        public void Capture_KeepsOnlyTheFieldsACheckInWrites_ThatExist()
        {
            var booking = new BsonDocument
            {
                { "bookingId", "B1" }, { "roomNumber", "101" },      // not written by a check-in: never captured
                { "numberOfGuests", 2 }, { "totalPrice", 500.0 }, { "isConfirmed", false }
            };

            var snapshot = PreCheckInSnapshot.Capture(booking);

            Assert.Equal(3, snapshot.ElementCount);
            Assert.Equal(2, snapshot["numberOfGuests"].AsInt32);
            Assert.False(snapshot["isConfirmed"].AsBoolean);
            Assert.False(snapshot.Contains("roomNumber"));
        }

        [Fact]
        public void Capture_SkipsNullValues()
        {
            var snapshot = PreCheckInSnapshot.Capture(new BsonDocument { { "totalPrice", BsonNull.Value } });
            Assert.Equal(0, snapshot.ElementCount);
        }

        [Fact]
        public void Restore_PutsBackWhatWasThere_AndRemovesWhatWasNot()
        {
            // Before the check-in: no price, no payment amount, unconfirmed with 1 guest
            var snapshot = new BsonDocument { { "numberOfGuests", 1 }, { "isConfirmed", false } };

            var restore = PreCheckInSnapshot.Restore(snapshot);

            Assert.Equal(1, restore["numberOfGuests"]!.AsInt32);
            Assert.False(restore["isConfirmed"]!.AsBoolean);
            Assert.Null(restore["totalPrice"]);         // wasn't there: to be removed
            Assert.Null(restore["amountPaid"]);
            Assert.Null(restore["paymentMethod"]);
        }

        [Fact]
        public void Restore_CoversEveryFieldACheckInWrites()
            => Assert.Equal(PreCheckInSnapshot.Fields.OrderBy(f => f), PreCheckInSnapshot.Restore(new BsonDocument()).Keys.OrderBy(f => f));
    }
}
