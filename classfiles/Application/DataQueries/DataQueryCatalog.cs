using System.Globalization;
using MongoDB.Bson;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.DataQueries
{
    public enum DataFieldType { Text, Number, Currency, Date, Choice, Boolean }

    /// <summary>What a comparison needs in a condition's values.</summary>
    public enum ComparisonInput { None, One, Two, Days, List }

    /// <param name="Sentence">How it reads after the field's label; {0} and {1} are the values.</param>
    public sealed record DataComparison(string Key, string Label, ComparisonInput Input, string Sentence)
    {
        /// <summary>Leaves out the chosen values instead of asking for them.</summary>
        public bool Excludes { get; init; }
    }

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

        /// <summary>Rows can be put together by this field.</summary>
        public bool CanGroup { get; init; }

        /// <summary>Its sum, average, minimum and maximum mean something. Only for numbers and money.</summary>
        public bool CanTotal { get; init; }

        /// <summary>For a date that rows are put together by: the period of a group.</summary>
        public DataPeriod? Period { get; init; }

        /// <summary>A page the user must also be able to view, besides the data set's own.</summary>
        public string? RequiredPage { get; init; }
    }

    /// <param name="Page">Route of the page whose view permission opens this data set.</param>
    /// <param name="PropertyIdField">The database field that holds the property id.</param>
    /// <param name="BaseMatch">Which documents of the collection count at all.</param>
    public sealed record DataSetDefinition(
        string Key, string Label, string Collection, string Page, string PropertyIdField, BsonDocument BaseMatch, IReadOnlyList<DataField> Fields)
    {
        /// <summary>The field with the currency of the row's amounts; null when the data has none.</summary>
        public string? CurrencyField { get; init; }

        /// <summary>
        /// The field that totals of money are always kept apart by, so different currencies are never added up: the
        /// currency, or the hotel where the data has none.
        /// </summary>
        public string? SplitField { get; init; }

        /// <summary>What to tell the user when the split is not by currency.</summary>
        public string? SplitNote { get; init; }

        /// <summary>The condition that leaves out cancelled rows; null when there are none.</summary>
        public DataDefaultConditionDto? WithoutCancelled { get; init; }

        /// <summary>What the page starts with: the usual columns, one condition at most, and the sort field.</summary>
        public IReadOnlyList<string> DefaultColumns { get; init; } = Array.Empty<string>();
        public IReadOnlyList<DataDefaultConditionDto> DefaultConditions { get; init; } = Array.Empty<DataDefaultConditionDto>();
        public string? DefaultSort { get; init; }

        /// <summary>Sentences the page offers as examples for its plain English box.</summary>
        public IReadOnlyList<string> Examples { get; init; } = Array.Empty<string>();
    }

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
                new DataField("room", "Room", DataFieldType.Text, DataExpressions.Text("roomNumber")) { CanGroup = true },
                new DataField("bookingDate", "Booking date", DataFieldType.Date, DataExpressions.Date("bookingDate")) { CanGroup = true },
                new DataField("checkIn", "Check-in", DataFieldType.Date, DataExpressions.CheckIn()) { CanGroup = true },
                new DataField("checkOut", "Check-out", DataFieldType.Date, DataExpressions.CheckOut()) { CanGroup = true },
                new DataField("nights", "Nights", DataFieldType.Number, DataExpressions.Nights()) { CanGroup = true, CanTotal = true },
                new DataField("guests", "Guests", DataFieldType.Number, DataExpressions.NumberOrZero("numberOfGuests")) { CanGroup = true, CanTotal = true },
                new DataField("status", "Status", DataFieldType.Choice, DataExpressions.BookingStatus()) { Choices = Statuses, CanGroup = true },
                new DataField("confirmed", "Confirmed", DataFieldType.Boolean, DataExpressions.IsTrue("isConfirmed")) { CanGroup = true },
                MasterId("paymentStatus", "Payment status", "paymentStatusId", PaymentStatuses),
                MasterId("source", "Source", "bookingSourceId", Sources),
                new DataField("totalPrice", "Total price", DataFieldType.Currency, DataExpressions.NumberOrZero("totalPrice")) { CanTotal = true },
                new DataField("tax", "Tax", DataFieldType.Currency, DataExpressions.NumberOrZero("taxAmount")) { CanTotal = true },
                new DataField("paid", "Paid", DataFieldType.Currency, DataExpressions.Paid()) { CanTotal = true },
                new DataField("balance", "Unpaid balance", DataFieldType.Currency, DataExpressions.Balance()) { CanTotal = true },
                new DataField("currency", "Currency", DataFieldType.Text, DataExpressions.Text("currency")) { CanGroup = true },
                new DataField("cancelledOn", "Cancelled on", DataFieldType.Date, DataExpressions.CancelledOn()) { CanGroup = true },
                new DataField("cancellationReason", "Cancellation reason", DataFieldType.Text, DataExpressions.Text("cancellationReason")) { CanGroup = true }
            })
            {
                CurrencyField = "currency",
                SplitField = "currency",
                WithoutCancelled = new DataDefaultConditionDto("status", "isNoneOf", new[] { "cancelled" }),
                DefaultColumns = new[] { "bookingId", "guestName", "room", "checkIn", "checkOut", "status", "totalPrice", "balance" },
                DefaultConditions = new[] { new DataDefaultConditionDto("checkIn", "thisMonth", Array.Empty<string>()) },
                DefaultSort = "checkIn",
                Examples = new[] { "Bookings arriving in the next 7 days", "Bookings this month with an unpaid balance over 100" }
            },
            // Only documents with a guestId are guests, as in GuestScope
            new DataSetDefinition("guests", "Guests", MongoCollections.GuestsCollection, GuestsPage, "propertyId",
                new BsonDocument("guestId", new BsonDocument("$exists", true)), new[]
            {
                new DataField("guestId", "Guest ID", DataFieldType.Text, DataExpressions.IdText("guestId")),
                Property("propertyId"),
                new DataField("firstName", "First name", DataFieldType.Text, DataExpressions.Text("firstName", "FirstName")),
                new DataField("lastName", "Last name", DataFieldType.Text, DataExpressions.Text("lastName", "LastName")),
                new DataField("nationality", "Nationality", DataFieldType.Text, DataExpressions.Text("nationality")) { CanGroup = true },
                new DataField("needsDetails", "Needs details", DataFieldType.Boolean, DataExpressions.IsTrue("needsDetails")) { CanGroup = true }
            })
            {
                DefaultColumns = new[] { "property", "firstName", "lastName", "nationality", "needsDetails" },
                DefaultSort = "lastName",
                Examples = new[] { "Guests who still need details" }
            },
            new DataSetDefinition("rooms", "Rooms", MongoCollections.RoomCollection, RoomsPage, "PropertyId", NotDeleted(), new[]
            {
                Property("PropertyId"),
                new DataField("code", "Room code", DataFieldType.Text, DataExpressions.Text("RoomCode")),
                new DataField("name", "Room name", DataFieldType.Text, DataExpressions.Text("RoomName")),
                new DataField("type", "Room type", DataFieldType.Text, DataExpressions.Text("roomType", "RoomType")) { CanGroup = true },
                new DataField("sleeps", "Sleeps", DataFieldType.Number, DataExpressions.Number("capacity", "Capacity")) { CanGroup = true, CanTotal = true },
                new DataField("nightlyRate", "Nightly rate", DataFieldType.Currency, DataExpressions.Number("pricePerNight", "PricePerNight")) { CanTotal = true },
                new DataField("active", "Active", DataFieldType.Boolean, DataExpressions.IsTrue("Active")) { CanGroup = true }
            })
            {
                // Neither a room nor a hotel has a currency in this app: two hotels can mean different ones
                SplitField = "property",
                SplitNote = "Room rates have no currency, so they are shown for each hotel separately.",
                DefaultColumns = new[] { "property", "code", "name", "type", "sleeps", "nightlyRate", "active" },
                DefaultSort = "code",
                Examples = new[] { "Active rooms that sleep 4 or more" }
            }
        };

        private static readonly IReadOnlyList<DataComparison> NumberComparisons = new DataComparison[]
        {
            new("eq", "=", ComparisonInput.One, "is {0}"), new("ne", "not =", ComparisonInput.One, "is not {0}"),
            new("gt", ">", ComparisonInput.One, "is more than {0}"), new("gte", ">=", ComparisonInput.One, "is {0} or more"),
            new("lt", "<", ComparisonInput.One, "is less than {0}"), new("lte", "<=", ComparisonInput.One, "is {0} or less"),
            new("between", "between", ComparisonInput.Two, "is between {0} and {1}")
        };

        public static IReadOnlyDictionary<DataFieldType, IReadOnlyList<DataComparison>> Comparisons { get; } =
            new Dictionary<DataFieldType, IReadOnlyList<DataComparison>>
            {
                [DataFieldType.Text] = new DataComparison[]
                {
                    new("is", "is", ComparisonInput.One, "is {0}"), new("isNot", "is not", ComparisonInput.One, "is not {0}"),
                    new("contains", "contains", ComparisonInput.One, "contains {0}"), new("startsWith", "starts with", ComparisonInput.One, "starts with {0}"),
                    new("isEmpty", "is empty", ComparisonInput.None, "is empty"), new("isNotEmpty", "is not empty", ComparisonInput.None, "is not empty")
                },
                [DataFieldType.Number] = NumberComparisons,
                [DataFieldType.Currency] = NumberComparisons,
                [DataFieldType.Date] = new DataComparison[]
                {
                    new("on", "on", ComparisonInput.One, "is on {0}"), new("before", "before", ComparisonInput.One, "is before {0}"),
                    new("after", "after", ComparisonInput.One, "is after {0}"), new("between", "between", ComparisonInput.Two, "is between {0} and {1}"),
                    new("today", "today", ComparisonInput.None, "is today"), new("thisMonth", "this month", ComparisonInput.None, "is this month"),
                    new("lastDays", "last N days", ComparisonInput.Days, "is in the last {0} days"), new("nextDays", "next N days", ComparisonInput.Days, "is in the next {0} days"),
                    new("isEmpty", "is empty", ComparisonInput.None, "is empty"), new("isNotEmpty", "is not empty", ComparisonInput.None, "is not empty")
                },
                [DataFieldType.Choice] = new DataComparison[]
                {
                    new("isAnyOf", "is any of", ComparisonInput.List, "is {0}"), new("isNoneOf", "is none of", ComparisonInput.List, "is not {0}") { Excludes = true }
                },
                [DataFieldType.Boolean] = new DataComparison[]
                {
                    new("isYes", "is yes", ComparisonInput.None, "is yes"), new("isNo", "is no", ComparisonInput.None, "is no")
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
                    f.Key, f.Label, Name(f.Type), f.CanFilter, f.CanSort, f.CanGroup, f.CanTotal, f.IsProperty,
                    f.Choices.Select(c => new DataChoiceDto(c.Key, c.Label)).ToList())).ToList(), s.CurrencyField, s.SplitField, s.SplitNote,
                    s.WithoutCancelled, Defaults(s), s.Examples))
                .ToList(),
            Comparisons.ToDictionary(c => Name(c.Key), c => (IReadOnlyList<DataComparisonDto>)c.Value
                .Select(x => new DataComparisonDto(x.Key, x.Label, x.Input.ToString().ToLowerInvariant(), x.Sentence, x.Excludes)).ToList()),
            Enum.GetValues<DataTotalKind>().Select(k => new DataChoiceDto(DataGrouping.Key(k), DataGrouping.Label(k))).ToList(),
            Enum.GetValues<DataPeriod>().Select(p => new DataChoiceDto(DataGrouping.Key(p), p.ToString())).ToList(),
            new DataQueryLimitsDto(DataQueryValidator.MaxColumns, DataQueryValidator.MaxConditions, DataQueryValidator.MaxListValues,
                DataQueryValidator.MaxTextLength, DataQueryValidator.MaxPageSize, DataGrouping.MaxFields, DataGrouping.MaxTotals, DataGrouping.MaxGroups,
                DataQueryValidator.MaxLimit));

        /// <summary>The defaults that are left of a data set from <see cref="ForUser"/>: a field the user may not see is not in it.</summary>
        private static DataSetDefaultsDto Defaults(DataSetDefinition dataSet) => new(
            dataSet.DefaultColumns.Where(key => dataSet.Fields.Any(f => f.Key == key)).ToList(),
            dataSet.DefaultConditions.Where(c => dataSet.Fields.Any(f => f.Key == c.Field && f.CanFilter)).ToList(),
            dataSet.Fields.FirstOrDefault(f => f.Key == dataSet.DefaultSort && f.CanSort)?.Key, "asc");

        private static string Name(DataFieldType type) => type.ToString().ToLowerInvariant();

        private static BsonDocument NotDeleted() => new("IsDeleted", new BsonDocument("$ne", true));

        private static DataChoice Same(string key, string label) => new(key, label, key);

        private static DataField Property(string databaseField) =>
            new("property", "Property", DataFieldType.Choice, "$" + databaseField) { IsProperty = true, CanGroup = true };

        private static DataField MasterId(string key, string label, string databaseField, (long Id, string Key, string Label)[] known) =>
            new(key, label, DataFieldType.Choice, DataExpressions.MasterId(databaseField, known.Select(k => (k.Id, k.Key))))
            {
                CanGroup = true,
                Choices = known.Select(k => Same(k.Key, k.Label)).Append(Same(UnknownKey, "Unknown")).ToList()
            };
    }
}
