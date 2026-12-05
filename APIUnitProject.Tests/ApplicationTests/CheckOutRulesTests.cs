using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Domain.Bookings;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class CheckOutRulesTests
    {
        private static readonly DateTime CheckOut = new(2026, 12, 2);
        private const long Pending = 50000000000000012;

        private static CheckOutBookingRequest Request() => new() { UserId = 7 };

        private static void Run(string? status, DateTime today, double total, double paid, long paymentStatus, CheckOutBookingRequest r)
            => CheckOutRules.Validate(status, CheckOut, today, total, paid, paymentStatus, r);

        private static string Error(string? status, DateTime today, double total, double paid, long paymentStatus, CheckOutBookingRequest r)
            => Assert.Throws<InvalidOperationException>(() => Run(status, today, total, paid, paymentStatus, r)).Message;

        [Theory]
        [InlineData("checkedin")]
        [InlineData("checkin")]      // what seeded data uses for "in the house"
        [InlineData("CheckedIn")]
        public void CheckedInGuest_OnCheckOutDay_FullyPaid_IsAllowed(string status)
            => Run(status, CheckOut, 9000, 9000, Pending, Request());

        [Fact]
        public void AfterTheBookedDate_IsAllowed_NoEarlyConfirmationNeeded()
            => Run("checkedin", CheckOut.AddDays(2), 9000, 9000, Pending, Request());

        [Theory]
        [InlineData(null)]
        [InlineData("confirmed")]
        public void NotCheckedIn_AsksToCheckInFirst(string? status)
            => Assert.Contains("Check them in first", Error(status, CheckOut, 9000, 9000, Pending, Request()));

        [Fact]
        public void Cancelled_IsRefused() => Assert.Contains("cancelled", Error("cancelled", CheckOut, 0, 0, Pending, Request()));

        [Fact]
        public void AlreadyCheckedOut_IsRefused() => Assert.Contains("already checked out", Error("checkedout", CheckOut, 0, 0, Pending, Request()));

        [Fact]
        public void BeforeTheBookedDate_WithoutConfirmation_AsksForEarlyCheckOut()
            => Assert.Contains("early check-out", Error("checkedin", CheckOut.AddDays(-1), 9000, 9000, Pending, Request()));

        [Fact]
        public void BeforeTheBookedDate_WithConfirmation_IsAllowed()
        {
            var r = Request();
            r.EarlyCheckOutConfirmed = true;
            Run("checkedin", CheckOut.AddDays(-1), 9000, 9000, Pending, r);
        }

        [Fact]
        public void UnpaidBalance_WithoutConfirmation_IsRefused_AndSaysHowMuch()
            => Assert.Contains("3000", Error("checkedin", CheckOut, 9000, 6000, Pending, Request()));

        [Fact]
        public void UnpaidBalance_WithConfirmation_IsAllowed()
        {
            var r = Request();
            r.BalanceDueConfirmed = true;
            Run("checkedin", CheckOut, 9000, 6000, Pending, r);
        }

        [Fact]
        public void PaymentAtCheckOut_CoveringTheBalance_IsAllowed()
        {
            var r = Request();
            r.AmountReceived = 3000;
            Run("checkedin", CheckOut, 9000, 6000, Pending, r);
        }

        [Fact]
        public void MarkedPaid_NeedsNoAmount()
            => Run("checkedin", CheckOut, 9000, 0, BookingStatuses.PaidPaymentStatusId, Request());

        [Fact]
        public void NegativeAmountReceived_IsRefused()
        {
            var r = Request();
            r.AmountReceived = -5;
            Assert.Contains("negative", Error("checkedin", CheckOut, 9000, 9000, Pending, r));
        }

        [Theory]
        [InlineData(9000, 6000, null, Pending, 3000)]                                   // part paid
        [InlineData(9000, 6000, 3000.0, Pending, 0)]                                    // balance taken now
        [InlineData(9000, 0, null, 50000000000000013, 0)]                               // marked Paid
        [InlineData(9000, 9500, null, Pending, 0)]                                      // overpaid is not a balance
        public void BalanceDue_IsWhatIsLeftAfterPayments(double total, double paid, double? received, long status, double expected)
            => Assert.Equal(expected, CheckOutRules.BalanceDue(total, paid, received, status));
    }
}
