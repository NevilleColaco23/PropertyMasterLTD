using PropertyMaster.Application.Reports;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class ReportCalculatorsTests
    {
        private static readonly IReadOnlyDictionary<long, string> Guests = new Dictionary<long, string> { [1] = "Asha Rao" };

        private static ReportBooking B(string id, string checkIn, string checkOut, double total, double paid = 0,
            string status = "confirmed", string currency = "INR", double tax = 0, string? cancelledAt = null) =>
            new(id, 1, 1, "101", DateTime.Parse(checkIn), DateTime.Parse(checkOut), 2, total, tax, paid, status, currency, 0,
                cancelledAt == null ? null : DateTime.Parse(cancelledAt), null, DateTime.Parse(checkIn));

        private static ReportResult Run(string key, IReadOnlyList<ReportBooking> bookings, string from, string to,
            string? groupBy = null, int rooms = 10) =>
            ReportCalculators.Build(key, DateTime.Parse(from), DateTime.Parse(to), groupBy, bookings, rooms, Guests);

        private static object? Metric(ReportResult r, string label) => r.Summary.Single(m => m.Label == label).Value;

        [Fact]
        public void Revenue_LeavesOutCancelled_AndSumsTheRest()
        {
            var r = Run("revenue", new[]
            {
                B("a", "2026-05-01", "2026-05-03", 200, paid: 200, tax: 20),
                B("b", "2026-05-02", "2026-05-03", 100),
                B("c", "2026-05-02", "2026-05-03", 999, status: "cancelled"),
            }, "2026-05-01", "2026-05-31");

            Assert.Equal(300.0, Metric(r, "Revenue"));
            Assert.Equal(20.0, Metric(r, "Tax"));
            Assert.Equal(200.0, Metric(r, "Received"));
            Assert.Equal(100.0, Metric(r, "Outstanding"));
            Assert.Equal("INR", r.Currency);
            Assert.Equal(2, r.Rows.Count); // grouped by day
        }

        [Fact]
        public void Revenue_GroupsByMonth()
        {
            var r = Run("revenue", new[]
            {
                B("a", "2026-05-01", "2026-05-02", 100), B("b", "2026-05-20", "2026-05-22", 50), B("c", "2026-06-02", "2026-06-03", 10),
            }, "2026-05-01", "2026-06-30", "month");

            Assert.Equal(new[] { "2026-05", "2026-06" }, r.Rows.Select(x => (string)x["period"]!));
            Assert.Equal(150.0, r.Rows[0]["revenue"]);
        }

        [Fact]
        public void Revenue_MixedCurrencies_HaveNoSingleCurrency()
        {
            var r = Run("revenue", new[] { B("a", "2026-05-01", "2026-05-02", 1), B("b", "2026-05-01", "2026-05-02", 1, currency: "USD") },
                "2026-05-01", "2026-05-31");

            Assert.Null(r.Currency);
            Assert.Equal(2, r.Rows.Count);
        }

        [Fact]
        public void Occupancy_CountsNights_NotTheCheckOutDay()
        {
            // Two nights (1st and 2nd) in a 10-room property, total 200 = 100 a night
            var r = Run("occupancy", new[] { B("a", "2026-05-01", "2026-05-03", 200) }, "2026-05-01", "2026-05-03");

            Assert.Equal(new object[] { 1, 1, 0 }, r.Rows.Select(x => x["roomsOccupied"]!));
            Assert.Equal(10.0, r.Rows[0]["occupancy"]);
            Assert.Equal(2, Metric(r, "Room nights sold"));
            Assert.Equal(100.0, Metric(r, "Average daily rate"));
            Assert.Equal(6.7, Metric(r, "Average occupancy")); // 2 of 30 room-nights
        }

        [Fact]
        public void Occupancy_NoRooms_DoesNotDivideByZero()
        {
            var r = Run("occupancy", new[] { B("a", "2026-05-01", "2026-05-03", 200) }, "2026-05-01", "2026-05-03", rooms: 0);
            Assert.Equal(0.0, Metric(r, "Average occupancy"));
        }

        [Fact]
        public void ArrivalsDepartures_ListsBothInDateOrder_WithGuestName()
        {
            var r = Run("arrivals-departures", new[]
            {
                B("a", "2026-05-01", "2026-05-03", 100, paid: 40),
                B("x", "2026-05-01", "2026-05-03", 100, status: "cancelled"),
            }, "2026-05-01", "2026-05-03");

            Assert.Equal(new[] { "Arrival", "Departure" }, r.Rows.Select(x => (string)x["type"]!));
            Assert.Equal("Asha Rao", r.Rows[0]["guest"]);
            Assert.Equal(60.0, r.Rows[0]["balance"]);
        }

        [Fact]
        public void Outstanding_OnlyUnpaid_LargestFirst()
        {
            var r = Run("outstanding-payments", new[]
            {
                B("small", "2026-05-01", "2026-05-02", 100, paid: 90),
                B("big", "2026-05-02", "2026-05-03", 500),
                B("paid", "2026-05-03", "2026-05-04", 100, paid: 100),
                B("over", "2026-05-03", "2026-05-04", 100, paid: 150),
            }, "2026-05-01", "2026-05-31");

            Assert.Equal(new[] { "big", "small" }, r.Rows.Select(x => (string)x["bookingId"]!));
            Assert.Equal(510.0, Metric(r, "Total owed"));
        }

        [Fact]
        public void Cancellations_UsesCancelledAt_AndFallsBackToLastModified()
        {
            var r = Run("cancellations", new[]
            {
                B("in", "2026-07-01", "2026-07-03", 300, status: "cancelled", cancelledAt: "2026-05-10"),
                B("old", "2026-07-01", "2026-07-03", 300, status: "cancelled", cancelledAt: "2026-04-10"),
                B("live", "2026-05-01", "2026-05-03", 300),
            }, "2026-05-01", "2026-05-31");

            Assert.Equal(new[] { "in" }, r.Rows.Select(x => (string)x["bookingId"]!));
            Assert.Equal(300.0, Metric(r, "Value lost"));
        }

        [Fact]
        public void PreviousPeriod_IsTheSameLengthEndingTheDayBefore()
        {
            var (from, to) = ReportCalculators.PreviousPeriod(new DateTime(2026, 5, 1), new DateTime(2026, 5, 31));
            // May 1-31 is 31 days, so the period before is Mar 31 - Apr 30
            Assert.Equal(new DateTime(2026, 3, 31), from);
            Assert.Equal(new DateTime(2026, 4, 30), to);
        }

        [Fact]
        public void AttachPrevious_MatchesByLabel_AndKeepsTheBetterDirection()
        {
            var current = Run("outstanding-payments", new[] { B("a", "2026-05-02", "2026-05-03", 300) }, "2026-05-01", "2026-05-31");
            var before = Run("outstanding-payments", new[] { B("b", "2026-04-02", "2026-04-03", 100) }, "2026-04-01", "2026-04-30");

            ReportCalculators.AttachPrevious(current, before);

            var owed = current.Summary.Single(m => m.Label == "Total owed");
            Assert.Equal(300.0, owed.Value);
            Assert.Equal(100.0, owed.Previous);
            Assert.Equal("lower", owed.Better);
        }

        [Fact]
        public void UnknownReport_Throws() =>
            Assert.Throws<ArgumentException>(() => Run("nope", Array.Empty<ReportBooking>(), "2026-05-01", "2026-05-02"));

        [Fact]
        public void ReversedDates_AreSwapped()
        {
            var r = Run("revenue", new[] { B("a", "2026-05-02", "2026-05-03", 100) }, "2026-05-31", "2026-05-01");
            Assert.Equal(100.0, Metric(r, "Revenue"));
        }
    }
}
