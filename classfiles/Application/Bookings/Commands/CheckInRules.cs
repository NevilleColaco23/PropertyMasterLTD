using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// The rules for checking a guest in, kept free of database code so they can be tested on their own.
    /// Throws InvalidOperationException with a message staff can read.
    /// </summary>
    public static class CheckInRules
    {
        public static void Validate(string? status, DateTime checkInDate, DateTime checkOutDate, DateTime today, CheckInBookingRequest r)
        {
            if (string.Equals(status, BookingStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A cancelled booking can't be checked in");
            if (CheckOutRules.IsInTheHouse(status))
                throw new InvalidOperationException("This booking is already checked in");
            if (string.Equals(status, BookingStatuses.CheckedOut, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This booking is already checked out");

            // Timing: the stay must not be over; before the arrival date needs staff to confirm
            if (today.Date >= checkOutDate.Date)
                throw new InvalidOperationException($"The stay ended on {checkOutDate:d MMM yyyy}, so it can't be checked in");
            if (today.Date < checkInDate.Date && !r.EarlyCheckInConfirmed)
                throw new InvalidOperationException(
                    $"Arrival is on {checkInDate:d MMM yyyy}. Confirm early check-in to continue");

            var g = r.Guest;
            if (string.IsNullOrWhiteSpace(g.FirstName))
                throw new InvalidOperationException("Guest name is required");
            if (string.IsNullOrWhiteSpace(g.IdType) || string.IsNullOrWhiteSpace(g.IdNumber))
                throw new InvalidOperationException("Guest ID type and number are required");
            if (string.IsNullOrWhiteSpace(g.PhoneNumber) && string.IsNullOrWhiteSpace(g.Email))
                throw new InvalidOperationException("Add a phone number or email for the guest");

            // Checking in confirms the booking, so it needs what confirming needs
            if (r.TotalPrice <= 0)
                throw new InvalidOperationException("Enter the total price");
            if (r.PaymentStatusId == 0)
                throw new InvalidOperationException("Select a payment status");
            if (r.BookingSourceId == 0)
                throw new InvalidOperationException("Select a booking source");
            if (r.NumberOfGuests < 1 || r.NumberOfGuests > 20)
                throw new InvalidOperationException("Number of guests must be between 1 and 20");

            // Payment is optional, but if given it must make sense
            if (r.AmountPaid is < 0)
                throw new InvalidOperationException("The amount paid can't be negative");
        }

        /// <summary>Total paid after this check-in: money received now adds to what was already paid.</summary>
        public static double AmountPaidAfter(double paidBefore, double received) => Math.Round(paidBefore + received, 2);

        /// <summary>What staff are told when another guest hasn't been checked out of the room yet.</summary>
        public static string RoomOccupiedMessage(string roomNumber, string otherBookingId, DateTime otherCheckIn, DateTime otherCheckOut)
            => $"Room '{roomNumber}' still has booking {otherBookingId} ({otherCheckIn:d MMM yyyy} - {otherCheckOut:d MMM yyyy}) " +
               "checked in. Check that guest out first, and then try again.";
    }
}
