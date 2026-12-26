using MongoDB.Bson;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using System.Data;
using System.Text.RegularExpressions;

namespace PropertyMaster.Application.Common.Bookings.BookingsQuery
{
    public class GetBookingsMongoQuery : INamedQuery
    {
        private readonly string _bookingId;
        private readonly string _filterString;
        private readonly int _pageIndex;
        private readonly int _pageSize;
        private readonly string _orderBy;
        private readonly int _sortDirection;
        private readonly bool _getAllProperties;
        private readonly List<int> _propertyIds;
        private readonly DateTime? _startDate;
        private readonly DateTime? _endDate;
        private readonly bool _onlyUnconfirmed;
        private readonly bool _onlyCancelled;
        private readonly bool _onlyCheckedIn;
        private readonly bool _onlyCheckedOut;
        private readonly bool _onlyArriving;
        private readonly DateTime _today;

        public GetBookingsMongoQuery(string bookingId, string filterString, int pageIndex, int pageSize, string orderBy, int sortDirection
            , List<int> propertyIds = null, bool getAllProperties = false, DateTime? startDate = null, DateTime? endDate = null, string? confirmation = null, DateTime? localDate = null)
        {
            _bookingId = bookingId;
            _filterString = filterString;
            _pageIndex = pageIndex;
            _pageSize = pageSize;
            _orderBy = BookingsCsv.SortField(orderBy);   // only fields the report can sort by
            _sortDirection = sortDirection;
            _propertyIds = propertyIds ?? new List<int>();
            _getAllProperties = getAllProperties;
            _startDate = startDate;
            _endDate = endDate;
            _onlyUnconfirmed = string.Equals(confirmation, "unconfirmed", StringComparison.OrdinalIgnoreCase);
            _onlyCancelled = string.Equals(confirmation, "cancelled", StringComparison.OrdinalIgnoreCase);
            _onlyCheckedIn = string.Equals(confirmation, "checkedin", StringComparison.OrdinalIgnoreCase);
            _onlyCheckedOut = string.Equals(confirmation, "checkedout", StringComparison.OrdinalIgnoreCase);
            _onlyArriving = string.Equals(confirmation, "arriving", StringComparison.OrdinalIgnoreCase);
            // The hotel's date as sent by the browser. Stay dates are stored as UTC midnight, so it is compared as UTC.
            _today = DateTime.SpecifyKind((localDate ?? DateTime.UtcNow).Date, DateTimeKind.Utc);
        }

        public BsonArray? BsonPipeline => GetBookingsPipeline();

        private BsonArray GetBookingsPipeline()
        {
            var pipeline = new BsonArray();

            // Build a single match document with optional conditions
            var matchDoc = new BsonDocument();

            // Conditionally apply propertyIds filter using $in operator for multiple properties
            if (!_getAllProperties && _propertyIds != null && _propertyIds.Any())
            {
                var propertyIdsArray = new BsonArray(_propertyIds.Select(id => new BsonInt32(id)));
                matchDoc.Add("propertyId", new BsonDocument("$in", propertyIdsArray));
            }

            // Conditionally apply text/number search filter
            if (!string.IsNullOrWhiteSpace(_filterString))
            {
                // The typed text is searched for as it is, not as a pattern
                var text = new BsonRegularExpression(Regex.Escape(_filterString), "i");
                var orConditions = new BsonArray
                {
                    new BsonDocument("bookingId", new BsonDocument("$regex", text)),
                    new BsonDocument("roomNumber", new BsonDocument("$regex", text)),
                };

                if (long.TryParse(_filterString, out var guestIdToSearch))
                {
                    orConditions.Add(new BsonDocument("guestId", guestIdToSearch));
                }

                matchDoc.Add("$or", orConditions);
            }

            // Conditionally apply date range filter
            if (_startDate.HasValue || _endDate.HasValue)
            {
                var dateFilter = new BsonDocument();

                if (_startDate.HasValue)
                {
                    // Filter bookings on or after start date (convert to UTC to avoid timezone shifts)
                    var startDateUtc = DateTime.SpecifyKind(_startDate.Value, DateTimeKind.Utc);
                    dateFilter.Add("$gte", new BsonDateTime(startDateUtc));
                }

                if (_endDate.HasValue)
                {
                    // Filter bookings on or before end date (include the entire end day, convert to UTC to avoid timezone shifts)
                    var endOfDay = _endDate.Value.Date.AddDays(1).AddTicks(-1);
                    var endOfDayUtc = DateTime.SpecifyKind(endOfDay, DateTimeKind.Utc);
                    dateFilter.Add("$lte", new BsonDateTime(endOfDayUtc));
                }

                matchDoc.Add("bookingDate", dateFilter);
            }

            // "Needs confirmation": same definition as the dashboard widget, so the counts agree.
            // Not confirmed, not cancelled, and the stay hasn't ended yet.
            if (_onlyUnconfirmed)
            {
                var cancelled = new BsonArray { "cancelled", "Cancelled", "canceled", "Canceled" };
                matchDoc.Add("isConfirmed", false);
                matchDoc.Add("checkOutDate", new BsonDocument("$gte", new BsonDateTime(DateTime.UtcNow.Date)));
                matchDoc.Add("status", new BsonDocument("$nin", cancelled));
                matchDoc.Add("Status", new BsonDocument("$nin", cancelled));
            }

            // Cancelled bookings are kept for history; this filter shows only those
            if (_onlyCancelled)
            {
                matchDoc.Add("status", "cancelled");
            }

            // Guests who have been checked in
            if (_onlyCheckedIn)
            {
                matchDoc.Add("status", "checkedin");
            }

            // Guests who have been checked out
            if (_onlyCheckedOut)
            {
                matchDoc.Add("status", "checkedout");
            }

            // "Arriving today": due today or earlier, still waiting for check-in, and the stay hasn't ended yet
            if (_onlyArriving)
            {
                var tomorrow = new BsonDateTime(_today.AddDays(1));
                var cancelled = new BsonArray { "cancelled", "Cancelled", "canceled", "Canceled" };
                matchDoc.Add("checkInDate", new BsonDocument("$lt", tomorrow));
                matchDoc.Add("checkOutDate", new BsonDocument("$gte", tomorrow));
                matchDoc.Add("status", new BsonDocument("$nin",
                    new BsonArray { "checkedin", "checkin", "checkedout", "checkout" }.AddRange(cancelled)));
                matchDoc.Add("Status", new BsonDocument("$nin", cancelled));
            }

            // Only add $match if we actually have something to match on
            if (matchDoc.ElementCount > 0)
            {
                pipeline.Add(new BsonDocument("$match", matchDoc));
            }

            pipeline.Add(new BsonDocument("$facet", new BsonDocument
            {
                { "results", new BsonArray
                    {
                        new BsonDocument("$sort", new BsonDocument(_orderBy, _sortDirection)),
                        new BsonDocument("$skip", ((_pageIndex - 1) * _pageSize)),
                        new BsonDocument("$limit", _pageSize)
                    }
                },
                { "totalCount", new BsonArray
                    {
                        new BsonDocument("$count", "count")
                    }
                }
            }));

            return pipeline;
        }

        public string QueryStr => string.Empty;

        public CommandType CommandType => CommandType.Text;

        public IReadOnlyList<Common.Dependencies.DataAccess.NamedQueryParameter> Parameters => null;
    }
}
