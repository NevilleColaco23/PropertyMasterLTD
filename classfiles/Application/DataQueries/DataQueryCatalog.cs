using System.Globalization;
using MongoDB.Bson;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.DataQueries
{
    public enum DataFieldType { Text, Number, Currency, Date, Choice, Boolean }

    /// <summary>What a comparison needs in a condition's values.</summary>
    public enum ComparisonInput { None, One, Two, Days, List }

    public sealed record DataComparison(string Key, string Label, ComparisonInput Input);

    /// <param name="Value">What the database expression gives for this choice. Never sent to the client.</param>
    public sealed record DataChoice(string Key, string Label, BsonValue Value);

    /// <param name="Expression">The database expression. Never sent to the client.</param>
    public sealed record DataField(string Key, string Label, DataFieldType Type, BsonValue Expression)
    {
        public bool CanFilter { get; init; } = true;
        public bool CanSort { get; init; } = true;
        public IReadOnlyList<DataChoice> Choices { get; init; } = Array.Empty<DataChoice>();

        /// <summary>The choices are the user's own hotels, filled in for each request.</summary>
        public bool IsProperty { get; init; }

        /// <summary>The expression gives a guest id; the name is looked up for the rows of the page.</summary>
        public bool IsGuestName { get; init; }

        /// <summary>A page the user must also be able to view, besides the data set's own.</summary>
        public string? RequiredPage { get; init; }
    }

    /// <param name="Page">Route of the page whose view permission opens this data set.</param>
    /// <param name="PropertyIdField">The database field that holds the property id.</param>
    /// <param name="BaseMatch">Which documents of the collection count at all.</param>
    public sealed record DataSetDefinition(
        string Key, string Label, string Collection, string Page, string PropertyIdField, BsonDocument BaseMatch, IReadOnlyList<DataField> Fields);

    /// <summary>
    /// The fixed list of what the Query Builder can read. Everything a client asks for is looked up here by key;
    /// what is not in the list cannot be asked for. Guest contact details, birth details and ID numbers are left out on purpose.
    /// </summary>
    public static class DataQueryCatalog
    {
        public const string QueryBuilderPage = "query-builder";
        public const string BookingsPage = "bookingsReport";
        public const string GuestsPage = "guest-master";
        public const string RoomsPage = "rooms-master";

        /// <summary>The choice for a payment status or source id that is stored but not in the lists below.</summary>
        public const string UnknownKey = "unknown";

        // The ids and labels of bookings.service.ts (PAYMENT_STATUSES, BOOKING_SOURCES)
        private static readonly (long Id, string Key, string Label)[] PaymentStatuses =
        {
            (BookingStatuses.PaidPaymentStatusId, "paid", "Paid"),
            (50000000000000012, "pending", "Pending"),
            (50000000000000011, "cancelled", "Cancelled")
        };

        private static readonly (long Id, string Key, string Label)[] Sources =
        {
            (50000000000000002, "walkin", "Walk-in"),
            (50000000000000003, "phone", "Phone"),
            (50000000000000004, "ota", "OTA")
        };

        private static readonly IReadOnlyList<DataChoice> Statuses = new[]
        {
            Same(BookingStatuses.Confirmed, "Booked"),
            Same(BookingStatuses.CheckedIn, "Checked in"),
            Same(BookingStatuses.CheckedOut, "Checked out"),
            Same(BookingStatuses.Cancelled, "Cancelled")
        };

        public static IReadOnlyList<DataSetDefinition> DataSets { get; } = new[]
        {
            new DataSetDefinition("bookings", "Bookings", MongoCollections.BookingsCollection, BookingsPage, "propertyId", NotDeleted(), new[]
            {
                new DataField("bookingId", "Booking ID", DataFieldType.Text, DataExpressions.Text("bookingId", "_id")),
                Property("propertyId"),
                new DataField("guestName", "Guest name", DataFieldType.Text, DataExpressions.Id("guestId"))
                    { CanFilter = false, CanSort = false, IsGuestName = true, RequiredPage = GuestsPage },
                new DataField("room", "Room", DataFieldType.Text, DataExpressions.Text("roomNumber")),
                new DataField("bookingDate", "Booking date", DataFieldType.Date, DataExpressions.Date("bookingDate")),
                new DataField("checkIn", "Check-in", DataFieldType.Date, DataExpressions.CheckIn()),
                new DataField("checkOut", "Check-out", DataFieldType.Date, DataExpressions.CheckOut()),
                new DataField("nights", "Nights", DataFieldType.Number, DataExpressions.Nights()),
                new DataField("guests", "Guests", DataFieldType.Number, DataExpressions.NumberOrZero("numberOfGuests")),
                new DataField("status", "Status", DataFieldType.Choice, DataExpressions.BookingStatus()) { Choices = Statuses },
                new DataField("confirmed", "Confirmed", DataFieldType.Boolean, DataExpressions.IsTrue("isConfirmed")),
                MasterId("paymentStatus", "Payment status", "paymentStatusId", PaymentStatuses),
                MasterId("source", "Source", "bookingSourceId", Sources),
                new DataField("totalPrice", "Total price", DataFieldType.Currency, DataExpressions.NumberOrZero("totalPrice")),
                new DataField("tax", "Tax", DataFieldType.Currency, DataExpressions.NumberOrZero("taxAmount")),
                new DataField("paid", "Paid", DataFieldType.Currency, DataExpressions.Paid()),
                new DataField("balance", "Unpaid balance", DataFieldType.Currency, DataExpressions.Balance()),
                new DataField("currency", "Currency", DataFieldType.Text, DataExpressions.Text("currency")),
                new DataField("cancelledOn", "Cancelled on", DataFieldType.Date, DataExpressions.CancelledOn()),
                new DataField("cancellationReason", "Cancellation reason", DataFieldType.Text, DataExpressions.Text("cancellationReason"))
            }),
            // Only documents with a guestId are guests, as in GuestScope
            new DataSetDefinition("guests", "Guests", MongoCollections.GuestsCollection, GuestsPage, "propertyId",
                new BsonDocument("guestId", new BsonDocument("$exists", true)), new[]
            {
                new DataField("guestId", "Guest ID", DataFieldType.Text, DataExpressions.IdText("guestId")),
                Property("propertyId"),
                new DataField("firstName", "First name", DataFieldType.Text, DataExpressions.Text("firstName", "FirstName")),
                new DataField("lastName", "Last name", DataFieldType.Text, DataExpressions.Text("lastName", "LastName")),
                new DataField("nationality", "Nationality", DataFieldType.Text, DataExpressions.Text("nationality")),
                new DataField("needsDetails", "Needs details", DataFieldType.Boolean, DataExpressions.IsTrue("needsDetails"))
            }),
            new DataSetDefinition("rooms", "Rooms", MongoCollections.RoomCollection, RoomsPage, "PropertyId", NotDeleted(), new[]
            {
                Property("PropertyId"),
                new DataField("code", "Room code", DataFieldType.Text, DataExpressions.Text("RoomCode")),
                new DataField("name", "Room name", DataFieldType.Text, DataExpressions.Text("RoomName")),
                new DataField("type", "Room type", DataFieldType.Text, DataExpressions.Text("roomType", "RoomType")),
                new DataField("sleeps", "Sleeps", DataFieldType.Number, DataExpressions.Number("capacity", "Capacity")),
                new DataField("nightlyRate", "Nightly rate", DataFieldType.Currency, DataExpressions.Number("pricePerNight", "PricePerNight")),
                new DataField("active", "Active", DataFieldType.Boolean, DataExpressions.IsTrue("Active"))
            })
        };

        private static readonly IReadOnlyList<DataComparison> NumberComparisons = new DataComparison[]
        {
            new("eq", "=", ComparisonInput.One), new("ne", "not =", ComparisonInput.One),
            new("gt", ">", ComparisonInput.One), new("gte", ">=", ComparisonInput.One),
            new("lt", "<", ComparisonInput.One), new("lte", "<=", ComparisonInput.One),
            new("between", "between", ComparisonInput.Two)
        };

        public static IReadOnlyDictionary<DataFieldType, IReadOnlyList<DataComparison>> Comparisons { get; } =
            new Dictionary<DataFieldType, IReadOnlyList<DataComparison>>
            {
                [DataFieldType.Text] = new DataComparison[]
                {
                    new("is", "is", ComparisonInput.One), new("isNot", "is not", ComparisonInput.One),
                    new("contains", "contains", ComparisonInput.One), new("startsWith", "starts with", ComparisonInput.One),
                    new("isEmpty", "is empty", ComparisonInput.None), new("isNotEmpty", "is not empty", ComparisonInput.None)
                },
                [DataFieldType.Number] = NumberComparisons,
                [DataFieldType.Currency] = NumberComparisons,
                [DataFieldType.Date] = new DataComparison[]
                {
                    new("on", "on", ComparisonInput.One), new("before", "before", ComparisonInput.One),
                    new("after", "after", ComparisonInput.One), new("between", "between", ComparisonInput.Two),
                    new("today", "today", ComparisonInput.None), new("thisMonth", "this month", ComparisonInput.None),
                    new("lastDays", "last N days", ComparisonInput.Days), new("nextDays", "next N days", ComparisonInput.Days),
                    new("isEmpty", "is empty", ComparisonInput.None), new("isNotEmpty", "is not empty", ComparisonInput.None)
                },
                [DataFieldType.Choice] = new DataComparison[]
                {
                    new("isAnyOf", "is any of", ComparisonInput.List), new("isNoneOf", "is none of", ComparisonInput.List)
                },
                [DataFieldType.Boolean] = new DataComparison[]
                {
                    new("isYes", "is yes", ComparisonInput.None), new("isNo", "is no", ComparisonInput.None)
                }
            };

        public static DataSetDefinition? Find(string? key) => DataSets.FirstOrDefault(s => s.Key == key);

        /// <summary>The pages that decide what the user gets of a data set: its own and those its fields ask for.</summary>
        public static IEnumerable<string> PagesOf(DataSetDefinition dataSet) =>
            dataSet.Fields.Select(f => f.RequiredPage).OfType<string>().Prepend(dataSet.Page).Distinct();

        /// <summary>
        /// The data set as this user may use it: without the fields they may not see, and with their own hotels as
        /// the property choices. Columns, conditions and sorting are all looked up in the result.
        /// </summary>
        /// <param name="hotels">Names of the user's permitted properties, by id.</param>
        public static DataSetDefinition ForUser(DataSetDefinition dataSet, IReadOnlyCollection<string> viewablePages, IReadOnlyDictionary<int, string> hotels)
        {
            var choices = hotels.OrderBy(h => h.Value, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Key)
                .Select(h => new DataChoice(h.Key.ToString(CultureInfo.InvariantCulture), h.Value, h.Key)).ToList();
            return dataSet with
            {
                Fields = dataSet.Fields
                    .Where(f => f.RequiredPage == null || viewablePages.Contains(f.RequiredPage))
                    .Select(f => f.IsProperty ? f with { Choices = choices } : f)
                    .ToList()
            };
        }

        /// <summary>What the client may know: keys, labels and types, without anything about the database.</summary>
        public static DataCatalogDto Describe(IReadOnlyCollection<string> viewablePages, IReadOnlyDictionary<int, string> hotels) => new(
            DataSets.Where(s => viewablePages.Contains(s.Page)).Select(s => ForUser(s, viewablePages, hotels))
                .Select(s => new DataSetDto(s.Key, s.Label, s.Fields.Select(f => new DataFieldDto(
                    f.Key, f.Label, Name(f.Type), f.CanFilter, f.CanSort,
                    f.Choices.Select(c => new DataChoiceDto(c.Key, c.Label)).ToList())).ToList()))
                .ToList(),
            Comparisons.ToDictionary(c => Name(c.Key), c => (IReadOnlyList<DataComparisonDto>)c.Value
                .Select(x => new DataComparisonDto(x.Key, x.Label, x.Input.ToString().ToLowerInvariant())).ToList()),
            new DataQueryLimitsDto(DataQueryValidator.MaxColumns, DataQueryValidator.MaxConditions, DataQueryValidator.MaxListValues,
                DataQueryValidator.MaxTextLength, DataQueryValidator.MaxPageSize));

        private static string Name(DataFieldType type) => type.ToString().ToLowerInvariant();

        private static BsonDocument NotDeleted() => new("IsDeleted", new BsonDocument("$ne", true));

        private static DataChoice Same(string key, string label) => new(key, label, key);

        private static DataField Property(string databaseField) =>
            new("property", "Property", DataFieldType.Choice, "$" + databaseField) { IsProperty = true };

        private static DataField MasterId(string key, string label, string databaseField, (long Id, string Key, string Label)[] known) =>
            new(key, label, DataFieldType.Choice, DataExpressions.MasterId(databaseField, known.Select(k => (k.Id, k.Key))))
            {
                Choices = known.Select(k => Same(k.Key, k.Label)).Append(Same(UnknownKey, "Unknown")).ToList()
            };
    }
}
