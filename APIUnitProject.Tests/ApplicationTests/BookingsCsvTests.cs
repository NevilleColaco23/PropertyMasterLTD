using PropertyMaster.Application.Common.Bookings;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class BookingsCsvTests
    {
        private static GetBookingsListDTO Booking(string id = "B1", string room = "101", string? status = null, bool confirmed = true) => new()
        {
            bookingId = id, guestId = 7, roomNumber = room, bookingDate = new DateTime(2026, 5, 3),
            totalPrice = 1234.5, isConfirmed = confirmed, status = status,
        };

        private static string[] Lines(string csv) => csv.TrimEnd('\r', '\n').Split("\r\n");

        [Fact]
        public void Build_UsesTheRequestedColumns_InTheRequestedOrder()
        {
            var csv = BookingsCsv.Build(new[] { Booking() }, new[] { "roomNumber", "bookingId", "totalPrice" });

            Assert.Equal(new[] { "Room,Booking ID,Rate", "101,B1,1234.50" }, Lines(csv));
        }

        [Fact]
        public void Build_NoColumnsOrOnlyUnknownOnes_ExportsEveryColumn()
        {
            var header = Lines(BookingsCsv.Build(new[] { Booking() }, new[] { "nope" }))[0];
            Assert.Equal(BookingsCsv.Columns.Count, header.Split(',').Length);
        }

        [Fact]
        public void Build_NumbersRowsFromOne_AndFormatsDates()
        {
            var csv = BookingsCsv.Build(new[] { Booking("A"), Booking("B") }, new[] { "srNo", "bookingId", "bookingDate" });
            Assert.Equal(new[] { "#,Booking ID,Booking date", "1,A,2026-05-03", "2,B,2026-05-03" }, Lines(csv));
        }

        [Theory]
        [InlineData("cancelled", true, "Cancelled")]
        [InlineData("checkedin", true, "Checked in")]
        [InlineData("checkedout", true, "Checked out")]
        [InlineData(null, true, "Confirmed")]
        [InlineData("confirmed", false, "Unconfirmed")]
        public void Build_StatusMatchesTheScreen(string? status, bool confirmed, string expected)
        {
            var row = Lines(BookingsCsv.Build(new[] { Booking(status: status, confirmed: confirmed) }, new[] { "isConfirmed" }))[1];
            Assert.Equal(expected, row);
        }

        [Fact]
        public void Build_QuotesCommasAndQuotes()
        {
            var row = Lines(BookingsCsv.Build(new[] { Booking(room: "Suite, \"Sea\"") }, new[] { "roomNumber" }))[1];
            Assert.Equal("\"Suite, \"\"Sea\"\"\"", row);
        }

        [Theory]
        [InlineData("=1+1", "'=1+1")]
        [InlineData("@SUM(A1)", "'@SUM(A1)")]
        [InlineData("+cmd", "'+cmd")]
        public void Build_NeutralisesSpreadsheetFormulas(string typed, string expected)
        {
            var row = Lines(BookingsCsv.Build(new[] { Booking(id: typed) }, new[] { "bookingId" }))[1];
            Assert.Equal(expected, row);
        }

        [Fact]
        public void SortField_OnlyAcceptsKnownFields()
        {
            Assert.Equal("bookingId", BookingsCsv.SortField("BOOKINGID"));
            Assert.Equal("lastModified", BookingsCsv.SortField("$where"));
            Assert.Equal("lastModified", BookingsCsv.SortField(null));
        }
    }
}
