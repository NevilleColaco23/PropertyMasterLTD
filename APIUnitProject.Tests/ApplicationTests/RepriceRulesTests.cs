using PropertyMaster.Application.Bookings.Commands;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class RepriceRulesTests
    {
        private static RepriceBookingRequest Req(string mode, double? rate = null, double? pct = null, double? amount = null, double? total = null) =>
            new() { Mode = mode, RatePerNight = rate, DiscountPercent = pct, DiscountAmount = amount, NewTotal = total, Reason = "test" };

        [Fact]
        public void Nights_IsTheDayDifference_AndAtLeastOne()
        {
            Assert.Equal(3, RepriceRules.Nights(new DateTime(2026, 12, 1), new DateTime(2026, 12, 4)));
            Assert.Equal(1, RepriceRules.Nights(new DateTime(2026, 12, 1, 14, 0, 0), new DateTime(2026, 12, 1, 18, 0, 0)));
        }

        [Theory]
        [InlineData("rate", 95.5, null, null, null, 286.5)]       // 95.50 x 3 nights
        [InlineData("discount", null, 10.0, null, null, 270.0)]   // 10% off 300
        [InlineData("discount", null, null, 45.0, null, 255.0)]   // 45 off 300
        [InlineData("total", null, null, null, 199.99, 199.99)]
        [InlineData("RATE", 0.0, null, null, null, 0.0)]          // mode is case-insensitive; a free stay is allowed
        public void NewTotal_FollowsTheMode(string mode, double? rate, double? pct, double? amount, double? total, double expected)
            => Assert.Equal(expected, RepriceRules.NewTotal(Req(mode, rate, pct, amount, total), currentTotal: 300, nights: 3));

        [Theory]
        [InlineData("rate", null, null, null, null)]           // no rate
        [InlineData("rate", -1.0, null, null, null)]
        [InlineData("discount", null, null, null, null)]       // neither percent nor amount
        [InlineData("discount", null, 0.0, null, null)]
        [InlineData("discount", null, 120.0, null, null)]
        [InlineData("discount", null, null, 301.0, null)]      // more than the total
        [InlineData("total", null, null, null, -5.0)]
        [InlineData("something", null, null, null, 10.0)]
        public void NewTotal_RejectsBadInput(string mode, double? rate, double? pct, double? amount, double? total)
            => Assert.Throws<InvalidOperationException>(() => RepriceRules.NewTotal(Req(mode, rate, pct, amount, total), 300, 3));

        [Fact]
        public void Validate_NeedsAReason_AChange_AndANonCancelledBooking()
        {
            Assert.Throws<InvalidOperationException>(() => RepriceRules.Validate("confirmed", 300, 250, "  "));
            Assert.Throws<InvalidOperationException>(() => RepriceRules.Validate("confirmed", 300, 300, "same"));
            Assert.Throws<InvalidOperationException>(() => RepriceRules.Validate("cancelled", 300, 250, "why"));
            Assert.Throws<InvalidOperationException>(() => RepriceRules.Validate("confirmed", 300, 250, new string('x', 301)));
            RepriceRules.Validate("checkedout", 300, 250, "Early check-out");   // a checked-out bill can still be corrected
        }

        [Fact]
        public void Settle_HigherPriceOnAPaidBooking_LeavesTheDifferenceOwed()
        {
            // Marked Paid with no amount recorded: the old total counts as paid
            var r = RepriceRules.Settle(oldTotal: 300, newTotal: 360, amountPaid: 0, markedPaid: true);
            Assert.Equal(300, r.AmountPaid);
            Assert.Equal(60, r.BalanceDue);
            Assert.False(r.MarkedPaid);
        }

        [Fact]
        public void Settle_LowerPrice_StaysPaid_AndReportsAnyOverpayment()
        {
            var r = RepriceRules.Settle(oldTotal: 300, newTotal: 240, amountPaid: 300, markedPaid: true);
            Assert.Equal(0, r.BalanceDue);
            Assert.Equal(60, r.Overpaid);
            Assert.True(r.MarkedPaid);
        }

        [Fact]
        public void Settle_UnpaidBooking_JustMovesTheBalance()
        {
            var r = RepriceRules.Settle(oldTotal: 300, newTotal: 250, amountPaid: 100, markedPaid: false);
            Assert.Equal(100, r.AmountPaid);
            Assert.Equal(150, r.BalanceDue);
            Assert.False(r.MarkedPaid);

            // A discount that brings the total down to what was paid settles it
            Assert.True(RepriceRules.Settle(300, 100, 100, false).MarkedPaid);
        }
    }
}
