using MediatR;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>What staff fill in to check a guest out.</summary>
    public class CheckOutBookingRequest
    {
        public int UserId { get; set; }

        /// <summary>The hotel's local date (yyyy-MM-dd). Falls back to the server's UTC date when not sent.</summary>
        public DateTime? LocalDate { get; set; }

        /// <summary>Staff confirmed the guest is leaving before the booked check-out date.</summary>
        public bool EarlyCheckOutConfirmed { get; set; }

        /// <summary>Staff confirmed checking out with part of the bill still unpaid.</summary>
        public bool BalanceDueConfirmed { get; set; }

        /// <summary>Optional: money taken at check-out.</summary>
        public double? AmountReceived { get; set; }
        public string? PaymentMethod { get; set; }

        /// <summary>Optional: anything worth recording (room condition, items left behind, ...).</summary>
        public string? Notes { get; set; }
    }

    public class CheckOutBookingCommand : IRequest<bool>
    {
        public string BookingId { get; }
        public CheckOutBookingRequest Request { get; }

        public CheckOutBookingCommand(string bookingId, CheckOutBookingRequest request)
        {
            BookingId = bookingId;
            Request = request;
        }
    }
}
