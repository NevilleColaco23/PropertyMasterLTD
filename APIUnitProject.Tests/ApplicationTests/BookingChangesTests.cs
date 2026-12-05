using MongoDB.Bson;
using PropertyMaster.Application.Bookings;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>The "old → new" text that goes into the booking's log.</summary>
    public class BookingChangesTests
    {
        private static Dictionary<string, object?> D(params (string key, object? value)[] pairs)
            => pairs.ToDictionary(p => p.key, p => p.value);

        private const long Paid = 50000000000000013;
        private const long Pending = 50000000000000012;

        [Fact]
        public void ListsOnlyTheFieldsThatChanged()
        {
            var text = BookingChanges.Describe(
                D(("numberOfGuests", 1), ("totalPrice", 500.0)),
                D(("numberOfGuests", 1), ("totalPrice", 750.0)));

            Assert.Equal("Price: 500 → 750", text);
        }

        [Fact]
        public void NothingChanged_IsEmpty()
            => Assert.Equal("", BookingChanges.Describe(D(("totalPrice", 500.0)), D(("totalPrice", 500.0))));

        [Fact]
        public void AFieldThatWasNotThereBefore_ReadsAsNone()
            => Assert.Equal("Price: (none) → 10", BookingChanges.Describe(D(), D(("totalPrice", 10.0))));

        [Fact]
        public void ARemovedField_ReadsAsNone()
            => Assert.Equal("Amount paid: 500 → (none)", BookingChanges.Describe(D(("amountPaid", 500.0)), D(("amountPaid", null))));

        [Fact]
        public void AWholeNumberAndTheSameNumberAsADouble_AreNotAChange()
            => Assert.Equal("", BookingChanges.Describe(D(("totalPrice", 10)), D(("totalPrice", 10.0))));

        [Fact]
        public void SeveralChanges_AreJoinedWithSemicolons()
            => Assert.Equal("Guests: 1 → 2; Price: (none) → 3000",
                BookingChanges.Describe(D(("numberOfGuests", 1)), D(("numberOfGuests", 2), ("totalPrice", 3000.0))));

        [Fact]
        public void PaymentStatusAndSource_ShowTheirNamesNotIds()
        {
            var text = BookingChanges.Describe(
                D(("paymentStatusId", Pending), ("bookingSourceId", 50000000000000002L)),
                D(("paymentStatusId", Paid), ("bookingSourceId", 50000000000000004L)));

            Assert.Equal("Payment status: Pending → Paid; Booking source: Walk-in → OTA", text);
        }

        [Fact]
        public void AnUnknownId_ShowsTheNumber()
            => Assert.Equal("Payment status: (none) → 42", BookingChanges.Describe(D(), D(("paymentStatusId", 42L))));

        [Fact]
        public void DatesShowAsDayMonthYear()
            => Assert.Equal("Check-in date: 27 Nov 2026 → 28 Nov 2026",
                BookingChanges.Describe(
                    D(("checkInDate", new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc))),
                    D(("checkInDate", new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc)))));

        [Fact]
        public void BooleansShowAsYesNo()
            => Assert.Equal("Confirmed: No → Yes", BookingChanges.Describe(D(("isConfirmed", false)), D(("isConfirmed", true))));

        [Fact]
        public void ARoomChange_ReadsNaturally()
            => Assert.Equal("Room: 101 → 202", BookingChanges.Describe(D(("roomNumber", "101")), D(("roomNumber", "202"))));

        [Fact]
        public void ListsShowTheirItems_AndAnEmptyListIsNone()
        {
            Assert.Equal("Requests: (none) → Late arrival", BookingChanges.Describe(D(("specialRequests", new List<object>())), D(("specialRequests", new[] { "Late arrival" }))));
            Assert.Equal("Requests: Late arrival → (none)", BookingChanges.Describe(D(("specialRequests", new List<object> { "Late arrival" })), D(("specialRequests", Array.Empty<string>()))));
        }

        [Fact]
        public void ABookingWithNoStatus_ReadsAsConfirmed()
            => Assert.Equal("Status: confirmed → checkedin", BookingChanges.Describe(D(), D(("status", "checkedin"))));

        [Fact]
        public void Values_ReadsTheFieldsThatExist_AndSkipsMissingAndNull()
        {
            var doc = new BsonDocument { { "totalPrice", 12.5 }, { "numberOfGuests", 2 }, { "amountPaid", BsonNull.Value }, { "other", "x" } };

            var values = BookingChanges.Values(doc, new[] { "totalPrice", "numberOfGuests", "amountPaid", "paymentMethod" });

            Assert.Equal(2, values.Count);
            Assert.Equal(12.5, values["totalPrice"]);
            Assert.Equal(2, values["numberOfGuests"]);
        }

        [Fact]
        public void Values_FromABooking_FeedDescribeEndToEnd()
        {
            var booking = new BsonDocument
            {
                { "totalPrice", 14088.0 }, { "paymentStatusId", Pending },
                { "specialRequests", new BsonArray { "Late arrival" } }
            };
            var after = D(("totalPrice", 14088.0), ("paymentStatusId", Paid), ("specialRequests", new[] { "Late arrival" }));

            Assert.Equal("Payment status: Pending → Paid",
                BookingChanges.Describe(BookingChanges.Values(booking, after.Keys), after));
        }

        // ---- guest details: old and new values ----

        [Fact]
        public void GuestChanged_ShowsOldAndNewForEachChangedDetail()
        {
            var before = new BsonDocument { { "firstName", "Lucas" }, { "phoneNumber", "+91-111" }, { "idNumber", "A1234567" }, { "email", "l@x.com" } };
            var after = new Dictionary<string, string?>
            {
                ["firstName"] = "Luke", ["phoneNumber"] = "+91-222", ["idNumber"] = "B7654321", ["email"] = "l@x.com"
            };

            Assert.Equal("Guest first name: Lucas → Luke; Guest phone: +91-111 → +91-222; Guest ID number: A1234567 → B7654321",
                BookingChanges.GuestChanged(before, after));
        }

        // The case from real use: the last name was edited from O'Connor to Sam O'Connor
        [Fact]
        public void GuestChanged_LastNameEdited_ShowsBothNames_ApostropheAndAll()
        {
            var before = new BsonDocument { { "firstName", "Lucas" }, { "lastName", "O'Connor" } };
            var after = new Dictionary<string, string?> { ["firstName"] = "Lucas", ["lastName"] = "Sam O'Connor" };

            Assert.Equal("Guest last name: O'Connor → Sam O'Connor", BookingChanges.GuestChanged(before, after));
        }


        [Fact]
        public void GuestChanged_NothingChanged_IsEmpty()
        {
            var before = new BsonDocument { { "firstName", "Lucas" }, { "email", "l@x.com" } };
            Assert.Equal("", BookingChanges.GuestChanged(before, new Dictionary<string, string?> { ["firstName"] = " Lucas ", ["email"] = "l@x.com" }));
        }

        [Fact]
        public void GuestChanged_ADetailThatWasEmptyAndIsNowFilled_ReadsFromNone()
        {
            var before = new BsonDocument { { "firstName", "Lucas" } };
            Assert.Equal("Guest nationality: (none) → France",
                BookingChanges.GuestChanged(before, new Dictionary<string, string?> { ["firstName"] = "Lucas", ["nationality"] = "France" }));
        }

        [Fact]
        public void GuestChanged_ADetailThatIsClearedReadsToNone()
        {
            var before = new BsonDocument { { "address", "12 Rue X" } };
            Assert.Equal("Guest address: 12 Rue X → (none)",
                BookingChanges.GuestChanged(before, new Dictionary<string, string?> { ["address"] = "" }));
        }

        [Fact]
        public void GuestChanged_DateOfBirthIsComparedAndShownAsADay()
        {
            var before = new BsonDocument { { "dateOfBirth", new DateTime(1988, 4, 12, 0, 0, 0, DateTimeKind.Utc) } };
            Assert.Equal("", BookingChanges.GuestChanged(before, new Dictionary<string, string?> { ["dateOfBirth"] = "1988-04-12" }));
            Assert.Equal("Guest date of birth: 12 Apr 1988 → 1 Jan 1990",
                BookingChanges.GuestChanged(before, new Dictionary<string, string?> { ["dateOfBirth"] = "1990-01-01" }));
        }

        [Fact]
        public void GuestChanged_IgnoresFieldsItDoesNotKnow()
            => Assert.Equal("", BookingChanges.GuestChanged(new BsonDocument(), new Dictionary<string, string?> { ["needsDetails"] = "false" }));

        [Fact]
        public void GuestChanged_WithNoGuestOnRecord_SaysNothing()
            => Assert.Equal("", BookingChanges.GuestChanged(null, new Dictionary<string, string?> { ["firstName"] = "Lucas" }));
    }
}
