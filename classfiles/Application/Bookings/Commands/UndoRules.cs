using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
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

        /// <summary>
        /// Where the guest's stay ends once the check-out is undone: the originally booked end when an early check-out
        /// had shortened it, otherwise the current check-out date.
        /// </summary>
        public static DateTime StayEnd(DateTime currentCheckOut, DateTime? bookedCheckOut)
            => bookedCheckOut is { } booked && booked > currentCheckOut ? booked : currentCheckOut;

        /// <summary>What staff are told when another guest is in the room at the same time.</summary>
        public static string RoomOccupiedMessage(string roomNumber, string otherBookingId, DateTime otherCheckIn, DateTime otherCheckOut)
            => $"Room '{roomNumber}' has booking {otherBookingId} ({otherCheckIn:d MMM yyyy} - {otherCheckOut:d MMM yyyy}) " +
               "checked in at the same time, so this check-out can't be undone. " +
               "Check that guest out, or undo their check-in, and then try again.";

        /// <summary>Amount paid after taking back a payment that was recorded at check-out (never below zero).</summary>
        public static double AmountPaidAfterUndo(double amountPaid, double? checkOutPayment)
            => Math.Max(0, Math.Round(amountPaid - (checkOutPayment ?? 0), 2));
    }
}
