using MyWarehouse.Application.Bookings.Commands;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class UndoRulesTests
    {
        [Theory]
        [InlineData("checkedin")]
        [InlineData("checkin")]      // seeded data's "in the house"
        public void UndoCheckIn_IsAllowedForAGuestInTheHouse(string status)
            => UndoRules.ValidateUndoCheckIn(status);

        [Theory]
        [InlineData(null, "isn't checked in")]
        [InlineData("confirmed", "isn't checked in")]
        [InlineData("cancelled", "isn't checked in")]
        [InlineData("checkedout", "Undo the check-out first")]
        public void UndoCheckIn_IsRefusedOtherwise(string? status, string expectedInMessage)
        {
            var ex = Assert.Throws<InvalidOperationException>(() => UndoRules.ValidateUndoCheckIn(status));
            Assert.Contains(expectedInMessage, ex.Message);
        }

        [Fact]
        public void UndoCheckOut_IsAllowedForACheckedOutGuest() => UndoRules.ValidateUndoCheckOut("checkedout");

        [Theory]
        [InlineData(null)]
        [InlineData("confirmed")]
        [InlineData("checkedin")]
        [InlineData("cancelled")]
        public void UndoCheckOut_IsRefusedOtherwise(string? status)
        {
            var ex = Assert.Throws<InvalidOperationException>(() => UndoRules.ValidateUndoCheckOut(status));
            Assert.Contains("isn't checked out", ex.Message);
        }

        [Theory]
        [InlineData(9000, 3000.0, 6000)]       // take back the payment made at check-out
        [InlineData(9000, null, 9000)]       // older check-outs didn't record it: leave as is
        [InlineData(2000, 3000.0, 0)]          // never below zero
        [InlineData(100.10, 0.05, 100.05)]   // rounded to cents
        public void AmountPaidAfterUndo(double paid, double? checkOutPayment, double expected)
            => Assert.Equal(expected, UndoRules.AmountPaidAfterUndo(paid, checkOutPayment));
    }
}
