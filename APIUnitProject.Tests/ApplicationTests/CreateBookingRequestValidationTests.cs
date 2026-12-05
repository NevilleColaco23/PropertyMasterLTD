using System.ComponentModel.DataAnnotations;
using PropertyMaster.Application.Bookings.Commands;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// A quick booking (room planner) sends only a guest id, no guest details: it must pass validation.
    /// It was rejected with 400 when guest details and email became required for every booking.
    /// </summary>
    public class CreateBookingRequestValidationTests
    {
        private static List<ValidationResult> Validate(object o)
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(o, new ValidationContext(o), results, validateAllProperties: true);
            return results;
        }

        private static CreateBookingRequest QuickBooking() => new()
        {
            PropertyId = -1, GuestId = 5, RoomNumber = "R101",
            CheckInDate = new DateTime(2026, 12, 3), CheckOutDate = new DateTime(2026, 12, 4),
            NumberOfGuests = 1, PaymentStatusId = 1, BookingSourceId = 1, IsConfirmed = false
        };

        [Fact]
        public void QuickBooking_WithoutGuestDetails_IsValid()
        {
            Assert.Empty(Validate(QuickBooking()));
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("ann@example.com", true)]
        [InlineData("not-an-email", false)]
        public void GuestEmail_IsOptional_ButMustBeValidWhenGiven(string? email, bool valid)
        {
            Assert.Equal(valid, Validate(new BookingGuestDetails { Email = email }).Count == 0);
        }
    }
}
