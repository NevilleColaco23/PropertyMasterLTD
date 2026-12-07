using System.Text.Json.Serialization;
using MediatR;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>Guest details collected at check-in.</summary>
    public class CheckInGuestRequest
    {
        public string FirstName { get; set; } = string.Empty;
        public string? LastName { get; set; }
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Nationality { get; set; }

        /// <summary>Passport, National ID, Driving licence, ...</summary>
        public string IdType { get; set; } = string.Empty;
        public string IdNumber { get; set; } = string.Empty;
        public DateTime? DateOfBirth { get; set; }
        public string? Address { get; set; }
    }

    /// <summary>
    /// Everything staff fill in to check a guest in. Checking in also confirms the booking, so it needs the
    /// same details as the Edit &amp; confirm screen (price, payment status, source, contact) plus the guest's ID.
    /// Taking a payment is optional.
    /// </summary>
    public class CheckInBookingRequest
    {
        public int UserId { get; set; }

        /// <summary>The hotel's local date (yyyy-MM-dd). Falls back to the server's UTC date when not sent.</summary>
        public DateTime? LocalDate { get; set; }

        /// <summary>Staff confirmed they want to check in before the arrival date.</summary>
        public bool EarlyCheckInConfirmed { get; set; }

        public int NumberOfGuests { get; set; } = 1;
        public double TotalPrice { get; set; }

        // Master-data ids exceed JavaScript's safe integer range, so clients send them as strings.
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long PaymentStatusId { get; set; }

        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long BookingSourceId { get; set; }

        public string? SpecialRequests { get; set; }

        /// <summary>Optional: money taken at check-in.</summary>
        public double? AmountPaid { get; set; }
        public string? PaymentMethod { get; set; }

        public CheckInGuestRequest Guest { get; set; } = new();
    }

    public class CheckInBookingCommand : IRequest<bool>
    {
        public string BookingId { get; }
        public CheckInBookingRequest Request { get; }

        public CheckInBookingCommand(string bookingId, CheckInBookingRequest request)
        {
            BookingId = bookingId;
            Request = request;
        }
    }
}
