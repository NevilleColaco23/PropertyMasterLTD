using System.Globalization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Property.PropertyQueries;
using PropertyMaster.Application.StaffMaster;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.DataQueries
{
    public enum DataFieldType { Text, Number, Currency, Date, Choice, Boolean, Availability }

    /// <summary>
    /// Personal details that need more care than other fields: never for the demo guest, no grouping, and an export says
    /// that it has them. Contact is an email, phone or address; Notes is free text that can hold anything; Messages are
    /// those of the activity log, which can name guests.
    /// </summary>
    public enum PrivateData { None, Contact, Notes, Messages }

    /// <summary>What a comparison needs in a condition's values.</summary>
    public enum ComparisonInput { None, One, Two, Days, List }

    /// <param name="Sentence">How it reads after the field's label; {0} and {1} are the values. For the availability see <see cref="DataQueryAvailability"/>.</param>
    public sealed record DataComparison(string Key, string Label, ComparisonInput Input, string Sentence)
    {
        /// <summary>Leaves out the chosen values instead of asking for them.</summary>
        public bool Excludes { get; init; }

        /// <summary>What the rows are that it finds, where that has a name: "free rooms".</summary>
        public string? Finds { get; init; }
    }

    /// <param name="Value">What the database expression gives for this choice. Never sent to the client.</param>
    public sealed record DataChoice(string Key, string Label, BsonValue Value);

    /// <param name="Expression">The database expression. Never sent to the client.</param>
    public sealed record DataField(string Key, string Label, DataFieldType Type, BsonValue Expression)
    {
        public bool CanFilter { get; init; } = true;
        public bool CanSort { get; init; } = true;

        /// <summary>It can be a column. False for a field that is only a condition.</summary>
        public bool CanShow { get; init; } = true;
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

        public PrivateData Private { get; init; }

        /// <summary>The demo guest never gets it. Always so for private data.</summary>
        public bool HiddenFromDemoGuest { get; init; }

        /// <summary>
        /// The expression gives a list of property ids. The pipeline cuts it to the hotels of the query before anything
        /// else sees it. Grouping by it counts a row once for each of its hotels.
        /// </summary>
        public bool IsManyProperties { get; init; }

        /// <summary>The choices are the names of this shared staff list, filled in for each request.</summary>
        public StaffListKind? StaffList { get; init; }

        /// <summary>A stage the expression needs, put after the scope and only when the field is used.</summary>
        public BsonDocument? Lookup { get; init; }

        /// <summary>What to tell the user about groups by this field; null when it needs no explanation.</summary>
        public string? GroupNote { get; init; }

        /// <summary>The label of a group where the field's own is a plural: a group has one hotel. Null: the same label.</summary>
        public string? GroupLabel { get; init; }

        /// <summary>A moment, shown with hours and minutes. Conditions and groups are still about whole days.</summary>
        public bool HasTime { get; init; }

        /// <summary>For data of system admins: gives the expression for the lists of the request. Expression is the one without any.</summary>
        public Func<AdminLists, BsonValue>? FromAdminLists { get; init; }
    }

    /// <summary>Data that is only ever read for a period, because there is so much of it.</summary>
    /// <param name="Field">The date field of the catalog that the period is about.</param>
    /// <param name="StoredField">The database field behind it: the period is the first stage, where an index on it can help.</param>
    /// <param name="DefaultDays">Without a period, the server adds "is in the last N days".</param>
    public sealed record PeriodRule(string Field, string StoredField, int MaxDays, int DefaultDays);

    /// <summary>The names of the shared staff lists, by id. Empty for a user who may not use the staff data.</summary>
    public sealed record StaffListNames(IReadOnlyDictionary<int, string> Departments, IReadOnlyDictionary<int, string> Positions)
    {
        public static readonly StaffListNames None = new(new Dictionary<int, string>(), new Dictionary<int, string>());
        public IReadOnlyDictionary<int, string> Of(StaffListKind kind) => kind == StaffListKind.Departments ? Departments : Positions;
    }

    /// <param name="Rows">What the rows are that a question leaves out unless it mentions them: "Cancelled bookings".</param>
    /// <param name="Condition">The condition that leaves them out.</param>
    public sealed record LeftOutRows(string Rows, string RowsInGerman, DataDefaultConditionDto Condition);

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

        /// <summary>Rows such as cancelled bookings that a question leaves out unless it mentions them; null when there are none.</summary>
        public LeftOutRows? LeftOut { get; init; }

        /// <summary>The scope stage's filter where the data has a rule of its own. Null: the property id is one of the permitted ones.</summary>
        public Func<IReadOnlyCollection<int>, BsonDocument>? OwnScope { get; init; }

        /// <summary>
        /// Not about the selected hotels: the data covers the whole system. Only for data that needs
        /// <see cref="DataQueryCatalog.SystemAdminsOnly"/>. DataQueryAdminDataTests checks that no other data has it.
        /// </summary>
        public bool WholeSystem => ScopeNote != null;

        /// <summary>What to tell the user about that. Null: the selected hotels decide.</summary>
        public string? ScopeNote { get; init; }

        /// <summary>The lists the fields need, besides the hotels for the choices.</summary>
        public AdminNeeds Needs { get; init; }

        /// <summary>The scope stage's filter that needs the lists of the request.</summary>
        public Func<AdminLists, BsonDocument>? FromAdminLists { get; init; }

        /// <summary>Null: the data can be read without a period.</summary>
        public PeriodRule? Period { get; init; }

        public BsonDocument Scope(IReadOnlyCollection<int> propertyIds) =>
            WholeSystem ? OwnScope?.Invoke(propertyIds) ?? new BsonDocument() : OwnScope?.Invoke(propertyIds) ?? new BsonDocument(PropertyIdField, new BsonDocument("$in", new BsonArray(propertyIds)));

        /// <summary>A short description for the AI; null when the labels say enough.</summary>
        public string? About { get; init; }

        /// <summary>What the page starts with: the usual columns, one condition at most, and the sort field.</summary>
        public IReadOnlyList<string> DefaultColumns { get; init; } = Array.Empty<string>();
        public IReadOnlyList<DataDefaultConditionDto> DefaultConditions { get; init; } = Array.Empty<DataDefaultConditionDto>();
        public string? DefaultSort { get; init; }
        public bool DefaultDescending { get; init; }
        public string DefaultDirection => DefaultDescending ? "desc" : "asc";

        /// <summary>Sentences the page offers as examples for its plain English box.</summary>
        public IReadOnlyList<string> Examples { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// The fixed list of what the Query Builder can read. Everything a client asks for is looked up here by key;
    /// what is not in the list cannot be asked for. Never add birth details, ID numbers, passwords, keys, tokens, IP addresses, browser
    /// or session details, metadata, stack traces, files, private posts or settings: DataQueryPrivacyTests fails then.
    /// </summary>
    public static class DataQueryCatalog
    {
        public const string QueryBuilderPage = "query-builder";
        public const string BookingsPage = "bookingsReport";
        public const string GuestsPage = "guest-master";
        public const string RoomsPage = "rooms-master";
        public const string StaffPage = "staff-master";
        public const string PropertiesPage = "property-master";

        /// <summary>Not a page: a right that everyone but the demo guest has. Without it private fields do not exist.</summary>
        public const string NotTheDemoGuest = "not-the-demo-guest";

        /// <summary>Not a page: the right of a system admin, checked as the admin pages do. Never given to the demo guest.</summary>
        public const string SystemAdminsOnly = "system-admins-only";

        private const string WholeSystemNote = "This data covers the whole system. The selected hotels do not narrow it.";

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

        private const string RemovedBlock = RoomBlocks.RoomBlockAvailability.Removed;
        private const string ActiveBlock = "active";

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
                new DataField("cancellationReason", "Cancellation reason", DataFieldType.Text, DataExpressions.Text("cancellationReason")) { CanGroup = true },
                new DataField("adults", "Adults", DataFieldType.Number, DataExpressions.Number("adults")) { CanGroup = true, CanTotal = true },
                new DataField("children", "Children", DataFieldType.Number, DataExpressions.Number("children")) { CanGroup = true, CanTotal = true },
                new DataField("paymentMethod", "Payment method", DataFieldType.Text, DataExpressions.Text("paymentMethod")) { CanGroup = true },
                new DataField("checkedInOn", "Checked in on", DataFieldType.Date, DataExpressions.Date("checkedInAt")) { CanGroup = true },
                new DataField("checkedOutOn", "Checked out on", DataFieldType.Date, DataExpressions.Date("checkedOutAt")) { CanGroup = true },
                // Only stored when a guest left early
                new DataField("originalCheckOut", "Original check-out", DataFieldType.Date, DataExpressions.Date("scheduledCheckOutDate")) { CanGroup = true },
                new DataField("lastChanged", "Last changed", DataFieldType.Date, DataExpressions.Date("lastModified")) { CanGroup = true },
                Notes("specialRequests", "Special requests", DataExpressions.TextOrList("specialRequests")),
                Notes("remarks", "Remarks", DataExpressions.Text("remarks")),
                Notes("roomPreferences", "Room preferences", DataExpressions.Text("roomPreferences")),
                Notes("checkOutNotes", "Check-out notes", DataExpressions.Text("checkOutNotes"))
            })
            {
                CurrencyField = "currency",
                SplitField = "currency",
                LeftOut = new LeftOutRows("Cancelled bookings", "Stornierte Buchungen", new DataDefaultConditionDto("status", "isNoneOf", new[] { "cancelled" })),
                About = "originalCheckOut is filled only when a guest left early. adults and children can be empty; guests is the number of people.",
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
                new DataField("needsDetails", "Needs details", DataFieldType.Boolean, DataExpressions.IsTrue("needsDetails")) { CanGroup = true },
                Contact("email", "Email", "email"),
                Contact("phone", "Phone", "phoneNumber"),
                Contact("address", "Address", "address")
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
                new DataField("active", "Active", DataFieldType.Boolean, DataExpressions.IsTrue("Active")) { CanGroup = true },
                // Whether a room is free is worked out from the bookings and blocks: the condition then compares the room's id
                new DataField(DataQueryAvailability.Field, "Availability", DataFieldType.Availability, "$_id") { CanShow = false, CanSort = false, RequiredPage = BookingsPage }
            })
            {
                // Neither a room nor a hotel has a currency in this app: two hotels can mean different ones
                SplitField = "property",
                SplitNote = "Room rates have no currency, so they are shown for each hotel separately.",
                DefaultColumns = new[] { "property", "code", "name", "type", "sleeps", "nightlyRate", "active" },
                DefaultSort = "code",
                Examples = new[] { "Active rooms that sleep 4 or more" }
            },
            // The scope is Staff Master's own. Which other hotels a person works in is never shown, not even how many
            new DataSetDefinition("staff", "Staff", MongoCollections.StaffCollection, StaffPage, "propertyIds", new BsonDocument(), new[]
            {
                new DataField("firstName", "First name", DataFieldType.Text, DataExpressions.Text("firstName")),
                new DataField("lastName", "Last name", DataFieldType.Text, DataExpressions.Text("lastName")),
                Contact("email", "Email", "email"),
                Contact("phone", "Phone", "phoneNumber"),
                new DataField("department", "Department", DataFieldType.Choice, "$departmentId") { StaffList = StaffListKind.Departments, CanGroup = true },
                new DataField("position", "Position", DataFieldType.Choice, "$positionId") { StaffList = StaffListKind.Positions, CanGroup = true },
                new DataField("shift", "Shift", DataFieldType.Text, DataExpressions.Text("shift")) { CanGroup = true },
                new DataField("hireDate", "Hire date", DataFieldType.Date, DataExpressions.Date("hireDate")) { CanGroup = true },
                new DataField("active", "Active", DataFieldType.Boolean, DataExpressions.IsNotFalse("isActive")) { CanGroup = true },
                Property("propertyIds") with
                {
                    Label = "Properties", GroupLabel = "Property", IsManyProperties = true, CanSort = false,
                    GroupNote = "A person who works in more than one of these hotels is counted in each of them."
                }
            })
            {
                OwnScope = ids => StaffRules.Scope(ids).Render(BsonSerializer.SerializerRegistry.GetSerializer<BsonDocument>(), BsonSerializer.SerializerRegistry),
                DefaultColumns = new[] { "firstName", "lastName", "department", "position", "shift", "active", "property" },
                DefaultSort = "lastName",
                Examples = new[] { "Active staff by department" },
                About = "People who work in the hotels (employees, not guests). property lists the hotels a person works in. There is nothing about pay or working hours."
            },
            new DataSetDefinition("roomBlocks", "Room blocks", MongoCollections.RoomBlocksCollection, BookingsPage, "propertyId", new BsonDocument(), new[]
            {
                Property("propertyId"),
                new DataField("room", "Room", DataFieldType.Text, DataExpressions.Text("roomNumber")) { CanGroup = true },
                new DataField("start", "Start", DataFieldType.Date, DataExpressions.Date("startDate")) { CanGroup = true },
                new DataField("end", "End", DataFieldType.Date, DataExpressions.Date("endDate")) { CanGroup = true },
                new DataField("nights", "Nights", DataFieldType.Number, DataExpressions.Nights(DataExpressions.Date("startDate"), DataExpressions.Date("endDate"))) { CanGroup = true, CanTotal = true },
                new DataField("reason", "Reason", DataFieldType.Text, DataExpressions.Text("reason")) { CanGroup = true },
                // As the API of the blocks: everything that is not removed is active
                new DataField("status", "Status", DataFieldType.Choice, DataExpressions.IsOrElse("status", RemovedBlock, ActiveBlock))
                    { Choices = new[] { Same(ActiveBlock, "Active"), Same(RemovedBlock, "Removed") }, CanGroup = true }
            })
            {
                LeftOut = new LeftOutRows("Removed room blocks", "Entfernte Zimmersperren", new DataDefaultConditionDto("status", "isAnyOf", new[] { ActiveBlock })),
                DefaultColumns = new[] { "property", "room", "start", "end", "nights", "reason", "status" },
                DefaultConditions = new[] { new DataDefaultConditionDto("status", "isAnyOf", new[] { ActiveBlock }) },
                DefaultSort = "start",
                Examples = new[] { "Rooms blocked in the next 30 days" },
                About = "Periods in which a room cannot be booked, for example for repairs. end is the day the room is free again. A period without saying which date means start."
            },
            // Property Master itself lists every hotel; here only the user's own
            new DataSetDefinition("properties", "Properties", MongoCollections.PropertyCollection, PropertiesPage, "_id", NotDeleted(), new[]
            {
                Property("_id") with { Label = "Name" },
                // People ask for access to a hotel with its code
                new DataField("code", "Code", DataFieldType.Text, DataExpressions.Text("PropertyCode")) { HiddenFromDemoGuest = true },
                new DataField("active", "Active", DataFieldType.Boolean, DataExpressions.IsTrue("Active")) { CanGroup = true },
                new DataField("createdOn", "Created on", DataFieldType.Date, DataExpressions.Date("CreatedAt")) { CanGroup = true },
                new DataField("rooms", "Rooms", DataFieldType.Number, DataExpressions.SizeOf("Rooms")) { CanGroup = true, CanTotal = true, Lookup = PropertyRoomsLookup.Stage() }
            })
            {
                DefaultColumns = new[] { "property", "code", "active", "createdOn", "rooms" },
                DefaultSort = "property",
                Examples = new[] { "Hotels with more than 20 rooms" },
                About = "The hotels themselves. rooms is the number of active rooms."
            },

            // ----- For system admins only, about the whole system as their own pages -----

            new DataSetDefinition("users", "Users", MongoCollections.UsersCollection, SystemAdminsOnly, "", new BsonDocument(), new[]
            {
                new DataField("userName", "User name", DataFieldType.Text, DataExpressions.Text("UserName")),
                new DataField("alias", "Alias", DataFieldType.Text, DataExpressions.Text("Alias")),
                Contact("email", "Email", "Email"),
                new DataField("emailConfirmed", "Email confirmed", DataFieldType.Boolean, DataExpressions.IsTrue("EmailConfirmed")) { CanGroup = true },
                FromLists("twoStepLogin", "Two-step login on", DataFieldType.Boolean, lists => AdminExpressions.IsAmong("_id", lists.TwoStepLogins)) with { CanGroup = true },
                new DataField("createdOn", "Created on", DataFieldType.Date, DataExpressions.Date("CreatedOn")) { CanGroup = true },
                new DataField("property", "Hotels", DataFieldType.Choice, AdminExpressions.ActiveHotels("PropertyAccessList"))
                {
                    GroupLabel = "Hotel", IsProperty = true, IsManyProperties = true, CanGroup = true, CanSort = false,
                    GroupNote = "A user who may use more than one hotel is counted in each of them."
                }
            })
            {
                ScopeNote = WholeSystemNote,
                Needs = AdminNeeds.TwoStepLogins,
                DefaultColumns = new[] { "userName", "alias", "emailConfirmed", "twoStepLogin", "createdOn", "property" },
                DefaultSort = "userName",
                Examples = new[] { "Users without two-step login" },
                About = "The accounts people log in with, not staff. property lists the hotels an account may use."
            },
            new DataSetDefinition("menuAccess", "Menu access", MongoCollections.MenuPermissionsCollection, SystemAdminsOnly, "", new BsonDocument(), new[]
            {
                FromLists("user", "User", DataFieldType.Text, AdminExpressions.PermissionUser) with { CanGroup = true },
                FromLists("menu", "Menu", DataFieldType.Text, AdminExpressions.PermissionMenu) with { CanGroup = true },
                new DataField("accessLevel", "Access level", DataFieldType.Choice, AdminExpressions.AccessLevel())
                {
                    CanGroup = true,
                    Choices = new[]
                    {
                        Same(UserAccessReport.AccessLevels.Write, "Read & write"), Same(UserAccessReport.AccessLevels.Read, "Read only"), Same(UserAccessReport.AccessLevels.Hidden, "Hidden")
                    }
                },
                new DataField("from", "From", DataFieldType.Date, MenuPermissionRule.DateExpression("From", "from")) { CanGroup = true },
                new DataField("to", "To", DataFieldType.Date, MenuPermissionRule.DateExpression("To", "to")) { CanGroup = true },
                FromLists("countsToday", "Counts today", DataFieldType.Boolean, AdminExpressions.CountsToday) with { CanGroup = true }
            })
            {
                ScopeNote = WholeSystemNote,
                Needs = AdminNeeds.Accounts | AdminNeeds.Menus | AdminNeeds.SystemAdmins,
                FromAdminLists = AdminExpressions.KnownPermissions,
                DefaultColumns = new[] { "user", "menu", "accessLevel", "from", "to", "countsToday" },
                DefaultSort = "user",
                Examples = new[] { "Menu access that does not count today" },
                About = "The menus an account may open, one row for each permission. countsToday: it is switched on and today is within its dates."
            },
            new DataSetDefinition("activity", "Activity", MongoCollections.UserActivityLogsCollection, SystemAdminsOnly, "", new BsonDocument(), new[]
            {
                new DataField("time", "Time (UTC)", DataFieldType.Date, DataExpressions.Date("Timestamp")) { CanGroup = true, HasTime = true },
                FromLists("user", "User", DataFieldType.Text, AdminExpressions.ActivityUser) with { CanGroup = true },
                new DataField("action", "Action", DataFieldType.Choice, AdminExpressions.Action()) { Choices = AdminExpressions.Actions, CanGroup = true },
                new DataField("module", "Module", DataFieldType.Text, DataExpressions.Text("Module")) { CanGroup = true },
                FromLists("property", "Property", DataFieldType.Choice, AdminExpressions.Hotel) with { IsProperty = true, CanGroup = true },
                // Older records without the value count as done, as in the Access Report
                new DataField("success", "Success", DataFieldType.Boolean, DataExpressions.IsNotFalse("IsSuccess")) { CanGroup = true },
                FromLists("message", "Message", DataFieldType.Text, AdminExpressions.ActivityMessage) with { Private = PrivateData.Messages }
            })
            {
                ScopeNote = WholeSystemNote,
                Needs = AdminNeeds.Accounts,
                Period = new PeriodRule("time", "Timestamp", MaxDays: 90, DefaultDays: 7),
                DefaultColumns = new[] { "time", "user", "action", "module", "property", "success" },
                DefaultConditions = new[] { new DataDefaultConditionDto("time", "lastDays", new[] { "7" }) },
                DefaultSort = "time",
                DefaultDescending = true,
                Examples = new[] { "Failed activity in the last 7 days" },
                About = "What users did in the app. A period of at most 90 days; when the sentence has none, add no condition on time. "
                    + "A sign-in is action create with module Account; the message of a failed one is \"" + AdminExpressions.FailedSignIn + "\"."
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
                },
                [DataFieldType.Availability] = DataQueryAvailability.Comparisons
            };

        public static DataSetDefinition? Find(string? key) => DataSets.FirstOrDefault(s => s.Key == key);

        /// <summary>The pages that decide what the user gets of a data set: its own and those its fields ask for.</summary>
        public static IEnumerable<string> PagesOf(DataSetDefinition dataSet) =>
            dataSet.Fields.Select(f => f.RequiredPage).OfType<string>().Prepend(dataSet.Page).Append(NotTheDemoGuest).Distinct();

        /// <summary>
        /// The data set as this user may use it: without the fields they may not see, and with their own hotels as
        /// the property choices. Columns, conditions and sorting are all looked up in the result.
        /// </summary>
        /// <param name="hotels">Names of the user's permitted properties, by id.</param>
        /// <param name="staffLists">Needed for the departments and positions of the staff data.</param>
        /// <param name="adminLists">Needed for the data of system admins. Its hotels are the choices there.</param>
        public static DataSetDefinition ForUser(DataSetDefinition dataSet, IReadOnlyCollection<string> viewablePages, IReadOnlyDictionary<int, string> hotels,
            StaffListNames? staffLists = null, AdminLists? adminLists = null)
        {
            var admin = adminLists ?? AdminLists.None;
            static List<DataChoice> Named(IReadOnlyDictionary<int, string> names) => names.OrderBy(h => h.Value, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Key)
                .Select(h => new DataChoice(h.Key.ToString(CultureInfo.InvariantCulture), h.Value, h.Key)).ToList();
            var choices = Named(dataSet.WholeSystem ? admin.Hotels : hotels);
            DataField FromList(DataField field, IReadOnlyDictionary<int, string> names) =>
                field with { Choices = Named(names), Expression = DataExpressions.Known(field.Expression, names.Keys) };
            return dataSet with
            {
                OwnScope = dataSet.FromAdminLists is { } scope ? _ => scope(admin) : dataSet.OwnScope,
                Fields = dataSet.Fields
                    .Where(f => f.RequiredPage == null || viewablePages.Contains(f.RequiredPage))
                    .Where(f => (f.Private == PrivateData.None && !f.HiddenFromDemoGuest) || viewablePages.Contains(NotTheDemoGuest))
                    .Select(f => f.FromAdminLists is { } from ? f with { Expression = from(admin) } : f)
                    .Select(f => f.IsProperty ? f with { Choices = choices } : f.StaffList is { } list ? FromList(f, (staffLists ?? StaffListNames.None).Of(list)) : f)
                    .ToList()
            };
        }

        /// <summary>What the client may know: keys, labels and types, without anything about the database.</summary>
        public static DataCatalogDto Describe(IReadOnlyCollection<string> viewablePages, IReadOnlyDictionary<int, string> hotels, StaffListNames? staffLists = null,
            AdminLists? adminLists = null)
        {
            var own = DataSets.Where(s => viewablePages.Contains(s.Page)).Select(s => ForUser(s, viewablePages, hotels, staffLists, adminLists)).ToList();
            return new(
                own.Select(s => new DataSetDto(s.Key, s.Label, s.Fields.Select(f => new DataFieldDto(
                    f.Key, f.Label, Name(f.Type), f.CanFilter, f.CanSort, f.CanGroup, f.CanTotal, f.IsProperty,
                    f.Choices.Select(c => new DataChoiceDto(c.Key, c.Label)).ToList(), f.GroupNote, f.GroupLabel, f.CanShow)).ToList(), s.CurrencyField, s.SplitField, s.SplitNote,
                    s.LeftOut?.Condition, Defaults(s), s.Examples, s.LeftOut?.Rows, s.About, s.ScopeNote, s.Period?.Field))
                .ToList(),
            // Who has no availability is not told about it either
            Comparisons.Where(c => c.Key != DataFieldType.Availability || own.Any(s => s.Fields.Any(f => f.Type == c.Key))).ToDictionary(c => Name(c.Key), c => (IReadOnlyList<DataComparisonDto>)c.Value
                .Select(x => new DataComparisonDto(x.Key, x.Label, x.Input.ToString().ToLowerInvariant(), x.Sentence, x.Excludes, x.Finds)).ToList()),
            Enum.GetValues<DataTotalKind>().Select(k => new DataChoiceDto(DataGrouping.Key(k), DataGrouping.Label(k))).ToList(),
            Enum.GetValues<DataPeriod>().Select(p => new DataChoiceDto(DataGrouping.Key(p), p.ToString())).ToList(),
            new DataQueryLimitsDto(DataQueryValidator.MaxColumns, DataQueryValidator.MaxConditions, DataQueryValidator.MaxListValues,
                DataQueryValidator.MaxTextLength, DataQueryValidator.MaxPageSize, DataGrouping.MaxFields, DataGrouping.MaxTotals, DataGrouping.MaxGroups,
                DataQueryValidator.MaxLimit));
        }

        /// <summary>The defaults that are left of a data set from <see cref="ForUser"/>: a field the user may not see is not in it.</summary>
        private static DataSetDefaultsDto Defaults(DataSetDefinition dataSet) => new(
            dataSet.DefaultColumns.Where(key => dataSet.Fields.Any(f => f.Key == key)).ToList(),
            dataSet.DefaultConditions.Where(c => dataSet.Fields.Any(f => f.Key == c.Field && f.CanFilter)).ToList(),
            dataSet.Fields.FirstOrDefault(f => f.Key == dataSet.DefaultSort && f.CanSort)?.Key, dataSet.DefaultDirection);

        private static string Name(DataFieldType type) => type.ToString().ToLowerInvariant();

        private static BsonDocument NotDeleted() => new("IsDeleted", new BsonDocument("$ne", true));

        private static DataChoice Same(string key, string label) => new(key, label, key);

        private static DataField Property(string databaseField) =>
            new("property", "Property", DataFieldType.Choice, "$" + databaseField) { IsProperty = true, CanGroup = true };

        /// <summary>A field that is worked out with the lists of the request.</summary>
        private static DataField FromLists(string key, string label, DataFieldType type, Func<AdminLists, BsonValue> expression) =>
            new(key, label, type, expression(AdminLists.None)) { FromAdminLists = expression };

        private static DataField Contact(string key, string label, string databaseField) =>
            new(key, label, DataFieldType.Text, DataExpressions.Text(databaseField)) { Private = PrivateData.Contact };

        /// <summary>Free text about a guest, so it also needs the page with the guests' details.</summary>
        private static DataField Notes(string key, string label, BsonValue expression) =>
            new(key, label, DataFieldType.Text, expression) { Private = PrivateData.Notes, RequiredPage = GuestsPage };

        private static DataField MasterId(string key, string label, string databaseField, (long Id, string Key, string Label)[] known) =>
            new(key, label, DataFieldType.Choice, DataExpressions.MasterId(databaseField, known.Select(k => (k.Id, k.Key))))
            {
                CanGroup = true,
                Choices = known.Select(k => Same(k.Key, k.Label)).Append(Same(UnknownKey, "Unknown")).ToList()
            };
    }
}
