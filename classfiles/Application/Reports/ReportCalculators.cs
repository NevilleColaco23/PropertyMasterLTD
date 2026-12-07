using System.Globalization;

namespace PropertyMaster.Application.Reports
{
    /// <summary>
    /// The report maths, kept free of the database so it can be unit tested.
    /// <paramref name="from"/> and <paramref name="to"/> are whole days, both included.
    /// </summary>
    public static class ReportCalculators
    {
        public const int MaxOccupancyDays = 366;

        public static readonly IReadOnlyDictionary<string, (string Title, string Description)> Catalog =
            new Dictionary<string, (string, string)>
            {
                ["revenue"] = ("Revenue", "Booked revenue, tax and payments received, by the stay's check-in date. Cancelled bookings are left out."),
                ["occupancy"] = ("Occupancy", "Rooms occupied each night against the rooms you have, with the average daily rate. Cancelled bookings are left out."),
                ["arrivals-departures"] = ("Arrivals & departures", "Guests due to check in or out in the period, with what they still owe. Cancelled bookings are left out."),
                ["outstanding-payments"] = ("Outstanding payments", "Bookings checking in during the period that are not fully paid, largest balance first."),
                ["cancellations"] = ("Cancellations", "Bookings cancelled during the period, with the reason and the value lost."),
            };

        /// <summary>The path of the report's own navigation menu (see scripts/mongo/seed/Add-Reports-MenuItems.js).</summary>
        public static string MenuPath(string reportKey) => "/propertyLanding/reports/" + reportKey;

        public static ReportResult Build(string key, DateTime from, DateTime to, string? groupBy,
            IReadOnlyList<ReportBooking> bookings, int roomCount,
            IReadOnlyDictionary<long, string> guestNames)
        {
            from = from.Date;
            to = to.Date;
            if (to < from) (from, to) = (to, from);

            return key switch
            {
                "revenue" => Revenue(bookings, from, to, groupBy),
                "occupancy" => Occupancy(bookings, from, to, roomCount),
                "arrivals-departures" => ArrivalsDepartures(bookings, from, to, guestNames),
                "outstanding-payments" => Outstanding(bookings, from, to, guestNames),
                "cancellations" => Cancellations(bookings, from, to, guestNames),
                _ => throw new ArgumentException($"Unknown report '{key}'.", nameof(key))
            };
        }

        /// <summary>The period of the same length that ends the day before <paramref name="from"/>.</summary>
        public static (DateTime From, DateTime To) PreviousPeriod(DateTime from, DateTime to)
        {
            from = from.Date;
            to = to.Date;
            if (to < from) (from, to) = (to, from);
            var days = (to - from).Days + 1;
            return (from.AddDays(-days), from.AddDays(-1));
        }

        /// <summary>Puts each figure of the previous period next to the matching figure of the current one (matched by label).</summary>
        public static void AttachPrevious(ReportResult current, ReportResult previous)
        {
            for (var i = 0; i < current.Summary.Count; i++)
            {
                var before = previous.Summary.FirstOrDefault(m => m.Label == current.Summary[i].Label);
                if (before != null && current.Summary[i].Format != "text")
                    current.Summary[i] = current.Summary[i] with { Previous = before.Value };
            }
        }

        // ---------- Revenue ----------

        public static ReportResult Revenue(IReadOnlyList<ReportBooking> bookings, DateTime from, DateTime to, string? groupBy)
        {
            var mode = (groupBy ?? "day").ToLowerInvariant();
            var inRange = bookings.Where(b => !b.IsCancelled && InRange(b.CheckIn, from, to)).ToList();

            var rows = inRange
                .GroupBy(b => (Period: PeriodStart(b.CheckIn, mode), b.Currency))
                .OrderBy(g => g.Key.Period).ThenBy(g => g.Key.Currency)
                .Select(g => new Dictionary<string, object?>
                {
                    ["period"] = PeriodLabel(g.Key.Period, mode),
                    ["currency"] = g.Key.Currency,
                    ["bookings"] = g.Count(),
                    ["nights"] = g.Sum(b => b.Nights),
                    ["revenue"] = Money(g.Sum(b => b.Total)),
                    ["tax"] = Money(g.Sum(b => b.Tax)),
                    ["paid"] = Money(g.Sum(b => b.Paid)),
                    ["outstanding"] = Money(g.Sum(b => b.Balance)),
                }).ToList();

            var currency = SingleCurrency(inRange);
            return Result("revenue", currency,
                new List<ReportMetric>
                {
                    new("Revenue", Money(inRange.Sum(b => b.Total)), MoneyFormat(currency)),
                    new("Tax", Money(inRange.Sum(b => b.Tax)), MoneyFormat(currency)),
                    new("Received", Money(inRange.Sum(b => b.Paid)), MoneyFormat(currency)),
                    new("Outstanding", Money(inRange.Sum(b => b.Balance)), MoneyFormat(currency), Better: "lower"),
                    new("Bookings", inRange.Count),
                },
                new List<ReportColumn>
                {
                    new("period", mode == "month" ? "Month" : mode == "week" ? "Week starting" : "Date"),
                    new("bookings", "Bookings", "number", true), new("nights", "Nights", "number", true),
                    new("revenue", "Revenue", "currency", true), new("tax", "Tax", "currency", true),
                    new("paid", "Received", "currency", true), new("outstanding", "Outstanding", "currency", true),
                },
                rows);
        }

        // ---------- Occupancy ----------

        public static ReportResult Occupancy(IReadOnlyList<ReportBooking> bookings, DateTime from, DateTime to, int roomCount)
        {
            if ((to - from).Days + 1 > MaxOccupancyDays) to = from.AddDays(MaxOccupancyDays - 1);

            var live = bookings.Where(b => !b.IsCancelled).ToList();
            var rows = new List<Dictionary<string, object?>>();
            int roomNights = 0;
            double nightlyRevenue = 0;

            for (var day = from; day <= to; day = day.AddDays(1))
            {
                // A guest occupies the room on each night from check-in up to (not including) check-out
                var occupied = live.Where(b => b.CheckIn.Date <= day && day < b.CheckIn.Date.AddDays(b.Nights)).ToList();
                var revenue = occupied.Sum(b => b.Total / b.Nights);
                roomNights += occupied.Count;
                nightlyRevenue += revenue;
                rows.Add(new Dictionary<string, object?>
                {
                    ["date"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["roomsOccupied"] = occupied.Count,
                    ["roomsTotal"] = roomCount,
                    ["occupancy"] = roomCount == 0 ? 0 : Math.Round(100.0 * occupied.Count / roomCount, 1),
                    ["adr"] = occupied.Count == 0 ? 0 : Money(revenue / occupied.Count),
                    ["revenue"] = Money(revenue),
                });
            }

            var days = rows.Count;
            var currency = SingleCurrency(live);
            var avgOccupancy = roomCount == 0 || days == 0 ? 0 : Math.Round(100.0 * roomNights / ((double)roomCount * days), 1);
            return Result("occupancy", currency,
                new List<ReportMetric>
                {
                    new("Average occupancy", avgOccupancy, "percent"),
                    new("Room nights sold", roomNights),
                    new("Average daily rate", roomNights == 0 ? 0 : Money(nightlyRevenue / roomNights), MoneyFormat(currency)),
                    new("Rooms", roomCount),
                },
                new List<ReportColumn>
                {
                    new("date", "Date", "date"), new("roomsOccupied", "Occupied", "number"), new("roomsTotal", "Rooms", "number"),
                    new("occupancy", "Occupancy", "percent"), new("adr", "Avg daily rate", "currency"), new("revenue", "Room revenue", "currency", true),
                },
                rows);
        }

        // ---------- Arrivals & departures ----------

        public static ReportResult ArrivalsDepartures(IReadOnlyList<ReportBooking> bookings, DateTime from, DateTime to,
            IReadOnlyDictionary<long, string> guestNames)
        {
            var live = bookings.Where(b => !b.IsCancelled).ToList();
            var arrivals = live.Where(b => InRange(b.CheckIn, from, to)).Select(b => (Date: b.CheckIn.Date, Type: "Arrival", Booking: b));
            var departures = live.Where(b => InRange(b.CheckOut, from, to)).Select(b => (Date: b.CheckOut.Date, Type: "Departure", Booking: b));

            var all = arrivals.Concat(departures)
                .OrderBy(x => x.Date).ThenBy(x => x.Type).ThenBy(x => x.Booking.Room, StringComparer.OrdinalIgnoreCase).ToList();

            var rows = all.Select(x => new Dictionary<string, object?>
            {
                ["date"] = x.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["type"] = x.Type,
                ["bookingId"] = x.Booking.BookingId,
                ["guest"] = GuestName(guestNames, x.Booking.GuestId),
                ["room"] = x.Booking.Room,
                ["guests"] = x.Booking.Guests,
                ["status"] = StatusLabel(x.Booking.Status),
                ["balance"] = Money(x.Booking.Balance),
                ["currency"] = x.Booking.Currency,
            }).ToList();

            return Result("arrivals-departures", SingleCurrency(live),
                new List<ReportMetric>
                {
                    new("Arrivals", all.Count(x => x.Type == "Arrival")),
                    new("Departures", all.Count(x => x.Type == "Departure")),
                    new("Guests arriving", all.Where(x => x.Type == "Arrival").Sum(x => x.Booking.Guests)),
                },
                new List<ReportColumn>
                {
                    new("date", "Date", "date"), new("type", "Type"), new("bookingId", "Booking"), new("guest", "Guest"),
                    new("room", "Room"), new("guests", "Guests", "number"), new("status", "Status"), new("balance", "Balance due", "currency", true),
                },
                rows);
        }

        // ---------- Outstanding payments ----------

        public static ReportResult Outstanding(IReadOnlyList<ReportBooking> bookings, DateTime from, DateTime to,
            IReadOnlyDictionary<long, string> guestNames)
        {
            var due = bookings.Where(b => !b.IsCancelled && b.Balance > 0 && InRange(b.CheckIn, from, to))
                .OrderByDescending(b => b.Balance).ThenBy(b => b.CheckIn).ToList();

            var rows = due.Select(b => new Dictionary<string, object?>
            {
                ["bookingId"] = b.BookingId,
                ["guest"] = GuestName(guestNames, b.GuestId),
                ["room"] = b.Room,
                ["checkIn"] = b.CheckIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["checkOut"] = b.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["status"] = StatusLabel(b.Status),
                ["total"] = Money(b.Total),
                ["paid"] = Money(b.Paid),
                ["balance"] = Money(b.Balance),
                ["currency"] = b.Currency,
            }).ToList();

            var currency = SingleCurrency(due);
            return Result("outstanding-payments", currency,
                new List<ReportMetric>
                {
                    new("Total owed", Money(due.Sum(b => b.Balance)), MoneyFormat(currency), Better: "lower"),
                    new("Bookings with a balance", due.Count, Better: "lower"),
                    new("Largest balance", due.Count == 0 ? 0 : Money(due.Max(b => b.Balance)), MoneyFormat(currency), Better: "lower"),
                },
                new List<ReportColumn>
                {
                    new("bookingId", "Booking"), new("guest", "Guest"), new("room", "Room"),
                    new("checkIn", "Check-in", "date"), new("checkOut", "Check-out", "date"), new("status", "Status"),
                    new("total", "Total", "currency", true), new("paid", "Paid", "currency", true), new("balance", "Balance due", "currency", true),
                },
                rows);
        }

        // ---------- Cancellations ----------

        public static ReportResult Cancellations(IReadOnlyList<ReportBooking> bookings, DateTime from, DateTime to,
            IReadOnlyDictionary<long, string> guestNames)
        {
            // Older cancellations may have no cancelledAt, so fall back to the last time the booking changed
            DateTime CancelledOn(ReportBooking b) => (b.CancelledAt ?? b.LastModified).Date;

            var cancelled = bookings.Where(b => b.IsCancelled && InRange(CancelledOn(b), from, to))
                .OrderByDescending(CancelledOn).ToList();

            var rows = cancelled.Select(b => new Dictionary<string, object?>
            {
                ["cancelledOn"] = CancelledOn(b).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["bookingId"] = b.BookingId,
                ["guest"] = GuestName(guestNames, b.GuestId),
                ["room"] = b.Room,
                ["checkIn"] = b.CheckIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["checkOut"] = b.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["reason"] = b.CancellationReason ?? "",
                ["value"] = Money(b.Total),
                ["currency"] = b.Currency,
            }).ToList();

            var currency = SingleCurrency(cancelled);
            return Result("cancellations", currency,
                new List<ReportMetric>
                {
                    new("Cancellations", cancelled.Count, Better: "lower"),
                    new("Value lost", Money(cancelled.Sum(b => b.Total)), MoneyFormat(currency), Better: "lower"),
                    new("Nights freed", cancelled.Sum(b => b.Nights), Better: "lower"),
                },
                new List<ReportColumn>
                {
                    new("cancelledOn", "Cancelled on", "date"), new("bookingId", "Booking"), new("guest", "Guest"), new("room", "Room"),
                    new("checkIn", "Check-in", "date"), new("checkOut", "Check-out", "date"), new("reason", "Reason"), new("value", "Value lost", "currency", true),
                },
                rows);
        }

        // ---------- helpers ----------

        private static ReportResult Result(string key, string? currency, List<ReportMetric> summary, List<ReportColumn> columns,
            List<Dictionary<string, object?>> rows) => new()
        {
            Key = key,
            Title = Catalog[key].Title,
            Description = Catalog[key].Description,
            Currency = currency,
            Summary = summary,
            Columns = columns,
            Rows = rows,
        };

        private static bool InRange(DateTime value, DateTime from, DateTime to) => value.Date >= from && value.Date <= to;

        private static double Money(double value) => Math.Round(value, 2);

        private static string MoneyFormat(string? currency) => currency == null ? "number" : "currency";

        /// <summary>The one currency used by these bookings; null when they use several, or none is recorded.</summary>
        private static string? SingleCurrency(IEnumerable<ReportBooking> bookings)
        {
            var codes = bookings.Select(b => b.Currency).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Take(2).ToList();
            return codes.Count == 1 ? codes[0] : null;
        }

        private static DateTime PeriodStart(DateTime date, string mode) => mode switch
        {
            "month" => new DateTime(date.Year, date.Month, 1),
            "week" => date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7)), // Monday
            _ => date.Date,
        };

        private static string PeriodLabel(DateTime start, string mode) =>
            mode == "month" ? start.ToString("yyyy-MM", CultureInfo.InvariantCulture) : start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string GuestName(IReadOnlyDictionary<long, string> names, long guestId) =>
            names.TryGetValue(guestId, out var n) && !string.IsNullOrWhiteSpace(n) ? n : "Guest " + guestId;

        private static string StatusLabel(string status) => status switch
        {
            "checkedin" or "checkin" => "Checked in",
            "checkedout" or "checkout" => "Checked out",
            "cancelled" => "Cancelled",
            _ => "Confirmed",
        };
    }
}
