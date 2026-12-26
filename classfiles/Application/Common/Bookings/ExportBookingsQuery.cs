using System.Globalization;
using System.Text;
using PropertyMaster.Application.Common.Bookings.BookingsQuery;
using PropertyMaster.Application.Common.Dependencies.DataAccess;

namespace PropertyMaster.Application.Common.Bookings
{
    /// <summary>
    /// Every booking that matches the Bookings Report filters (not just one page), as CSV with the chosen columns.
    /// Takes the same filters as <see cref="GetBookingsListQuery"/>.
    /// </summary>
    public class ExportBookingsQuery : IRequest<string>
    {
        public string SearchItem { get; init; } = "";
        public List<int> PropertyIds { get; init; } = new();
        public DateTime? StartDate { get; init; }
        public DateTime? EndDate { get; init; }
        public string? Confirmation { get; init; }

        /// <summary>The hotel's local date (yyyy-MM-dd), sent by the browser: "today" for the "arriving" filter.</summary>
        public DateTime? LocalDate { get; init; }

        public string OrderBy { get; init; } = "lastModified";
        public int ActiveSortDirection { get; init; } = -1;

        /// <summary>Column keys in the order wanted (see <see cref="BookingsCsv.Columns"/>). Empty means all of them.</summary>
        public List<string> Columns { get; init; } = new();
    }

    public class ExportBookingsQueryHandler : IRequestHandler<ExportBookingsQuery, string>
    {
        /// <summary>A safety limit so one export can't pull the whole collection into memory.</summary>
        public const int MaxRows = 50000;

        private readonly IUnitOfWork _unitOfWork;

        public ExportBookingsQueryHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

        public Task<string> Handle(ExportBookingsQuery request, CancellationToken cancellationToken)
        {
            var mongoQuery = new GetBookingsMongoQuery(
                bookingId: "",
                filterString: request.SearchItem ?? "",
                pageIndex: 1,
                pageSize: MaxRows,
                orderBy: request.OrderBy,
                sortDirection: request.ActiveSortDirection == 1 ? 1 : -1,
                propertyIds: request.PropertyIds,
                getAllProperties: false,
                startDate: request.StartDate,
                endDate: request.EndDate,
                confirmation: request.Confirmation,
                localDate: request.LocalDate);

            var page = _unitOfWork.Bookings!.GetPagedListBy<GetBookingsListDTO>(MongoCollections.BookingsCollection, mongoQuery);
            return Task.FromResult(BookingsCsv.Build(page.results ?? new List<GetBookingsListDTO>(), request.Columns));
        }
    }

    /// <summary>Builds the Bookings Report CSV. Kept apart from the database so it can be unit tested.</summary>
    public static class BookingsCsv
    {
        /// <summary>The columns the report can export, keyed the way the screen names them.</summary>
        public static readonly IReadOnlyDictionary<string, (string Header, Func<GetBookingsListDTO, int, string> Value)> Columns =
            new Dictionary<string, (string, Func<GetBookingsListDTO, int, string>)>
            {
                ["srNo"] = ("#", (_, n) => n.ToString(CultureInfo.InvariantCulture)),
                ["bookingId"] = ("Booking ID", (b, _) => b.bookingId),
                ["guestId"] = ("Guest ID", (b, _) => b.guestId.ToString(CultureInfo.InvariantCulture)),
                ["roomNumber"] = ("Room", (b, _) => b.roomNumber),
                ["bookingDate"] = ("Booking date", (b, _) => Date(b.bookingDate)),
                ["checkInDate"] = ("Check-in", (b, _) => Date(b.CheckInDate)),
                ["checkOutDate"] = ("Check-out", (b, _) => Date(b.CheckOutDate)),
                ["numberOfGuests"] = ("Guests", (b, _) => b.numberOfGuests.ToString(CultureInfo.InvariantCulture)),
                ["totalPrice"] = ("Rate", (b, _) => b.totalPrice.ToString("0.00", CultureInfo.InvariantCulture)),
                ["isConfirmed"] = ("Status", (b, _) => StatusLabel(b)),
            };

        private static readonly HashSet<string> SortFields = new(StringComparer.OrdinalIgnoreCase)
        {
            "bookingId", "guestId", "roomNumber", "bookingDate", "totalPrice", "isConfirmed", "lastModified", "checkInDate", "checkOutDate"
        };

        /// <summary>A sort field the report and its export accept; anything else falls back to most recently changed.</summary>
        public static string SortField(string? requested) =>
            SortFields.FirstOrDefault(f => string.Equals(f, requested, StringComparison.OrdinalIgnoreCase)) ?? "lastModified";

        public static string Build(IEnumerable<GetBookingsListDTO> bookings, IEnumerable<string>? requestedColumns)
        {
            var keys = (requestedColumns ?? Array.Empty<string>()).Where(Columns.ContainsKey).Distinct().ToList();
            if (keys.Count == 0) keys = Columns.Keys.ToList();

            var sb = new StringBuilder();
            sb.Append(string.Join(",", keys.Select(k => Cell(Columns[k].Header)))).Append("\r\n");

            var n = 0;
            foreach (var booking in bookings)
            {
                n++;
                sb.Append(string.Join(",", keys.Select(k => Cell(Columns[k].Value(booking, n))))).Append("\r\n");
            }
            return sb.ToString();
        }

        private static string Date(DateTime d) => d == default ? "" : d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string StatusLabel(GetBookingsListDTO b) => (b.status ?? "").Trim().ToLowerInvariant() switch
        {
            "cancelled" or "canceled" => "Cancelled",
            "checkedin" or "checkin" => "Checked in",
            "checkedout" or "checkout" => "Checked out",
            _ => b.isConfirmed ? "Confirmed" : "Unconfirmed",
        };

        /// <summary>
        /// Quotes a value for CSV. A text value that starts with = + - or @ would be run as a formula by Excel
        /// (the booking id and room are typed in by staff), so it is prefixed with an apostrophe.
        /// </summary>
        private static string Cell(string? value)
        {
            value ??= "";
            if (value.Length > 0 && "=+-@\t\r".Contains(value[0]) && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                value = "'" + value;
            return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
