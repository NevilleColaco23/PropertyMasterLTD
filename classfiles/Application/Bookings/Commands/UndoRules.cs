using MyWarehouse.Domain.Bookings;

namespace MyWarehouse.Application.Bookings.Commands
{
    /// <summary>Which bookings can have a check-in / check-out undone. Free of database code so it can be tested alone.</summary>
    public static class UndoRules
    {
        public static void ValidateUndoCheckIn(string? status)
        {
            if (string.Equals(status, BookingStatuses.CheckedOut, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This guest has already checked out. Undo the check-out first");
            if (!CheckOutRules.IsInTheHouse(status))
                throw new InvalidOperationException("This booking isn't checked in");
        }

        public static void ValidateUndoCheckOut(string? status)
        {
            if (!string.Equals(status, BookingStatuses.CheckedOut, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This booking isn't checked out");
        }

        /// <summary>Amount paid after taking back a payment that was recorded at check-out (never below zero).</summary>
        public static double AmountPaidAfterUndo(double amountPaid, double? checkOutPayment)
            => Math.Max(0, Math.Round(amountPaid - (checkOutPayment ?? 0), 2));
    }
}
