using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Request body for creating a new booking
    /// </summary>
    public class CreateBookingRequest
    {
        public int? PropertyId { get; set; }

        [Required(ErrorMessage = "Guest is required")]
        public long GuestId { get; set; }

        [Required(ErrorMessage = "Room number is required")]
        public string RoomNumber { get; set; }

        [Required(ErrorMessage = "Check-in date is required")]
        public DateTime CheckInDate { get; set; }

        [Required(ErrorMessage = "Check-out date is required")]
        public DateTime CheckOutDate { get; set; }

        [Range(1, 20, ErrorMessage = "Number of guests must be between 1 and 20")]
        public int NumberOfGuests { get; set; } = 1;

        [Range(0, double.MaxValue, ErrorMessage = "Total price must be a positive value")]
        public double TotalPrice { get; set; }

        // Master-data ids are larger than JavaScript's safe integer range (2^53), so clients
        // send them as strings; sending them as numbers silently rounds them.
        [Required(ErrorMessage = "Payment status is required")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long PaymentStatusId { get; set; }

        [Required(ErrorMessage = "Booking source is required")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long BookingSourceId { get; set; }

        public string? SpecialRequests { get; set; }

        [Range(1, 20, ErrorMessage = "Adults must be between 1 and 20")]
        public int Adults { get; set; } = 1;

        [Range(0, 20, ErrorMessage = "Children must be between 0 and 20")]
        public int Children { get; set; }

        /// <summary>Internal staff remarks about the booking.</summary>
        public string? Remarks { get; set; }

        /// <summary>Free-text room preferences (floor, view, bed type, ...).</summary>
        public string? RoomPreferences { get; set; }

        [Range(0, double.MaxValue, ErrorMessage = "Tax must be a positive value")]
        public double TaxAmount { get; set; }

        /// <summary>ISO currency code, e.g. INR, USD.</summary>
        [StringLength(3, MinimumLength = 3, ErrorMessage = "Currency must be a 3-letter code")]
        public string? Currency { get; set; }

        /// <summary>
        /// Contact and profile details for the guest; blank details never erase what the guest record has. Optional:
        /// a quick booking (room planner) is saved unconfirmed with just a name, and staff add the details later.
        /// The New Booking form asks for them itself.
        /// </summary>
        public BookingGuestDetails? Guest { get; set; }

        public bool IsConfirmed { get; set; } = true;

        /// <summary>
        /// User ID performing the action (for activity logging)
        /// </summary>
        public int UserId { get; set; }
    }

    /// <summary>Guest profile details captured while booking.</summary>
    public class BookingGuestDetails
    {
        /// <summary>Optional; checked to be a valid address when given.</summary>
        [EmailAddress(ErrorMessage = "Enter a valid email address")]
        public string? Email { get; set; }

        public string? PhoneNumber { get; set; }
        public string? Nationality { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? PlaceOfBirth { get; set; }
        public string? Address { get; set; }
    }
}
