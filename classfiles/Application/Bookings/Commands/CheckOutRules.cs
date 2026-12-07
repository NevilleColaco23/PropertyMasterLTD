using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// The rules for checking a guest out, kept free of database code so they can be tested on their own.
    /// Throws InvalidOperationException with a message staff can read.
    /// </summary>
    public static class CheckOutRules
    {
        public static bool IsInTheHouse(string? status)
            => string.Equals(status, BookingStatuses.CheckedIn, StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, BookingStatuses.LegacyCheckIn, StringComparison.OrdinalIgnoreCase);

        /// <summary>Money still owed after this check-out (0 when settled).</summary>
        public static double BalanceDue(double totalPrice, double paidBefore, double? received, long paymentStatusId)
        {
            if (paymentStatusId == BookingStatuses.PaidPaymentStatusId) return 0;   // marked Paid at check-in or earlier
            var due = totalPrice - paidBefore - (received ?? 0);
            return due > 0 ? Math.Round(due, 2) : 0;
        }

        public static void Validate(
            string? status, DateTime checkOutDate, DateTime today,
            double totalPrice, double paidBefore, long paymentStatusId, CheckOutBookingRequest r)
        {
            if (string.Equals(status, BookingStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A cancelled booking can't be checked out");
            if (string.Equals(status, BookingStatuses.CheckedOut, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This booking is already checked out");
            if (!IsInTheHouse(status))
                throw new InvalidOperationException("The guest hasn't been checked in yet. Check them in first");

            if (r.AmountReceived is < 0)
                throw new InvalidOperationException("The amount received can't be negative");

            // Leaving before the booked date needs confirming (the stay is shortened)
            if (today.Date < checkOutDate.Date && !r.EarlyCheckOutConfirmed)
                throw new InvalidOperationException(
                    $"The booked check-out is {checkOutDate:d MMM yyyy}. Confirm early check-out to continue");

            // Leaving with a bill outstanding needs confirming
            var due = BalanceDue(totalPrice, paidBefore, r.AmountReceived, paymentStatusId);
            if (due > 0 && !r.BalanceDueConfirmed)
                throw new InvalidOperationException(
                    $"A balance of {due:0.##} is unpaid. Take the payment, or confirm checking out with the balance due");
        }
    }
}
