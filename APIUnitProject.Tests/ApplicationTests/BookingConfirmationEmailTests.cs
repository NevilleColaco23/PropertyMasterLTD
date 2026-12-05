using PropertyMaster.Application.Bookings.Queries;
using PropertyMaster.WebApi.Email;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class BookingConfirmationEmailTests
    {
        private static BookingEditResponse Sample() => new()
        {
            BookingId = "AB12CD34EF",
            RoomNumber = "101",
            CheckInDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            CheckOutDate = new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc),
            Adults = 2,
            Children = 1,
            Nights = 3,
            TotalPrice = 300,
            TaxAmount = 36,
            Currency = "INR",
            Guest = new BookingEditGuest { FirstName = "Liam", LastName = "O'Connor", Email = "liam@example.com" }
        };

        [Fact]
        public void Build_IncludesKeyBookingDetails()
        {
            var html = BookingConfirmationEmail.Build(Sample());

            Assert.Contains("AB12CD34EF", html);
            Assert.Contains("2 adults, 1 child", html);
            Assert.Contains("INR 336.00", html); // price + tax
            Assert.Equal("Your booking AB12CD34EF", BookingConfirmationEmail.Subject(Sample()));
        }

        [Fact]
        public void Build_HtmlEncodesUserText()
        {
            var b = Sample();
            b.SpecialRequests = "<script>alert(1)</script>";

            var html = BookingConfirmationEmail.Build(b);

            Assert.DoesNotContain("<script>", html);
            Assert.Contains("&lt;script&gt;", html);
        }

        [Fact]
        public void Build_OmitsBlankOptionalRows()
        {
            var b = Sample();
            b.TaxAmount = 0;

            var html = BookingConfirmationEmail.Build(b);

            Assert.DoesNotContain(">Tax<", html);
            Assert.DoesNotContain("Room preferences", html);
        }
    }
}
