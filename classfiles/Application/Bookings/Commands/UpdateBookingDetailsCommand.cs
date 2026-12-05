using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using MediatR;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Guest details staff fill in when completing a quick booking.
    /// </summary>
    public class UpdateBookingGuestRequest
    {
        public string FirstName { get; set; } = string.Empty;
        public string? LastName { get; set; }
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Nationality { get; set; }
    }

    /// <summary>
    /// Request body for completing / editing a booking. Dates and room are changed through
    /// the dedicated update-dates and move-room endpoints.
    /// </summary>
    public class UpdateBookingDetailsRequest
    {
        [Range(1, 20, ErrorMessage = "Number of guests must be between 1 and 20")]
        public int NumberOfGuests { get; set; } = 1;

        [Range(0, double.MaxValue, ErrorMessage = "Total price must be a positive value")]
        public double TotalPrice { get; set; }

        // Master-data ids are larger than JavaScript's safe integer range, so clients send them as strings.
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long PaymentStatusId { get; set; }

        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long BookingSourceId { get; set; }

        public string? SpecialRequests { get; set; }

        /// <summary>True to confirm the booking (requires complete details); false to just save progress.</summary>
        public bool IsConfirmed { get; set; }

        [Required]
        public UpdateBookingGuestRequest Guest { get; set; } = new();
    }

    public class UpdateBookingDetailsCommand : IRequest<bool>
    {
        public string BookingId { get; }
        public UpdateBookingDetailsRequest Details { get; }

        public UpdateBookingDetailsCommand(string bookingId, UpdateBookingDetailsRequest details)
        {
            BookingId = bookingId;
            Details = details;
        }
    }
}
