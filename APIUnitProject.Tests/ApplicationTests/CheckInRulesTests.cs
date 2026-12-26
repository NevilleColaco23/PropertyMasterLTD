using PropertyMaster.Application.Bookings.Commands;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class CheckInRulesTests
    {
        private static readonly DateTime CheckIn = new(2026, 11, 29);
        private static readonly DateTime CheckOut = new(2026, 12, 2);

        private static CheckInBookingRequest Valid() => new()
        {
            UserId = 7,
            NumberOfGuests = 2,
            TotalPrice = 9000,
            PaymentStatusId = 50000000000000012,
            BookingSourceId = 50000000000000002,
            Guest = new CheckInGuestRequest
            {
                FirstName = "Priya", PhoneNumber = "+91-9800000000", IdType = "Passport", IdNumber = "A1234567"
            }
        };

        private static void Run(string? status, DateTime today, CheckInBookingRequest r)
            => CheckInRules.Validate(status, CheckIn, CheckOut, today, r);

        private static string Error(string? status, DateTime today, CheckInBookingRequest r)
            => Assert.Throws<InvalidOperationException>(() => Run(status, today, r)).Message;

        [Fact]
        public void OnArrivalDay_WithAllDetails_IsAllowed() => Run(null, CheckIn, Valid());

        [Fact]
        public void OnArrivalDay_PaymentIsOptional() // no AmountPaid, no method
        {
            var r = Valid();
            r.AmountPaid = null;
            r.PaymentMethod = null;
            Run("confirmed", CheckIn, r);
        }

        [Fact]
        public void AfterArrivalDay_StillBeforeCheckOut_IsAllowed() => Run("confirmed", CheckIn.AddDays(1), Valid());

        [Fact]
        public void BeforeArrival_WithoutConfirmation_AsksForEarlyCheckIn()
            => Assert.Contains("early check-in", Error("confirmed", CheckIn.AddDays(-2), Valid()));

        [Fact]
        public void BeforeArrival_WithConfirmation_IsAllowed()
        {
            var r = Valid();
            r.EarlyCheckInConfirmed = true;
            Run("confirmed", CheckIn.AddDays(-2), r);
        }

        [Theory]
        [InlineData(0)]   // on the check-out day
        [InlineData(5)]   // well after
        public void OnOrAfterCheckOutDay_IsRefused(int daysAfterCheckOut)
            => Assert.Contains("ended", Error("confirmed", CheckOut.AddDays(daysAfterCheckOut), Valid()));

        [Fact]
        public void CancelledBooking_IsRefused() => Assert.Contains("cancelled", Error("cancelled", CheckIn, Valid()));

        [Theory]
        [InlineData("checkedin")]
        [InlineData("checkin")]      // seeded data's "in the house"
        [InlineData("CheckIn")]
        public void AlreadyCheckedIn_IsRefused(string status) => Assert.Contains("already checked in", Error(status, CheckIn, Valid()));

        [Fact]
        public void AlreadyCheckedOut_IsRefused() => Assert.Contains("already checked out", Error("checkedout", CheckIn, Valid()));

        [Theory]
        [InlineData("Guest name")]
        [InlineData("ID")]
        [InlineData("phone number or email")]
        [InlineData("total price")]
        [InlineData("payment status")]
        [InlineData("booking source")]
        public void MissingRequiredDetail_IsRefused(string expectedInMessage)
        {
            var r = Valid();
            switch (expectedInMessage)
            {
                case "Guest name": r.Guest.FirstName = " "; break;
                case "ID": r.Guest.IdNumber = ""; break;
                case "phone number or email": r.Guest.PhoneNumber = null; r.Guest.Email = null; break;
                case "total price": r.TotalPrice = 0; break;
                case "payment status": r.PaymentStatusId = 0; break;
                case "booking source": r.BookingSourceId = 0; break;
            }
            Assert.Contains(expectedInMessage, Error("confirmed", CheckIn, r), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void EmailAlone_IsEnoughContact()
        {
            var r = Valid();
            r.Guest.PhoneNumber = null;
            r.Guest.Email = "priya@example.com";
            Run("confirmed", CheckIn, r);
        }

        [Fact]
        public void NegativeAmountPaid_IsRefused()
        {
            var r = Valid();
            r.AmountPaid = -1;
            Assert.Contains("negative", Error("confirmed", CheckIn, r));
        }

        [Theory]
        [InlineData(0, 3000, 3000)]
        [InlineData(2000, 3000, 5000)]
        [InlineData(0.1, 0.2, 0.3)]   // rounded to cents
        public void AmountPaidAfter_AddsToWhatWasAlreadyPaid(double before, double received, double expected)
            => Assert.Equal(expected, CheckInRules.AmountPaidAfter(before, received));

        [Fact]
        public void RoomOccupiedMessage_NamesTheRoom_TheOtherBooking_AndWhatToDo()
        {
            var message = CheckInRules.RoomOccupiedMessage("101", "DUMMY-0023", new DateTime(2026, 11, 27), new DateTime(2026, 11, 30));

            Assert.Contains("Room '101'", message);
            Assert.Contains("DUMMY-0023", message);
            Assert.Contains("27 Nov 2026 - 30 Nov 2026", message);
            Assert.Contains("Check that guest out first", message);
        }
    }
}
