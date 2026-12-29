using MongoDB.Bson;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>
    /// The MongoDB expressions behind the catalog's fields. The booking ones follow the rules of
    /// <see cref="Reports.ReportBooking"/>, so a booking reads the same here as in the reports.
    /// </summary>
    internal static class DataExpressions
    {
        private const long DayMs = 24L * 60 * 60 * 1000;
        private static readonly BsonDateTime Epoch = new(0L);

        private static BsonDocument Op(string name, BsonValue argument) => new(name, argument);
        private static BsonDocument Op(string name, params BsonValue[] arguments) => new(name, new BsonArray(arguments));
        private static BsonDocument Cond(BsonValue test, BsonValue yes, BsonValue no) => Op("$cond", test, yes, no);
        private static BsonValue Path(string name) => "$" + name;
        private static BsonDocument Convert(BsonValue input, string to) =>
            Op("$convert", new BsonDocument { { "input", input }, { "to", to }, { "onError", BsonNull.Value }, { "onNull", BsonNull.Value } });

        /// <summary>The first of the names that has a value (older documents may use another spelling).</summary>
        private static BsonValue FirstOf(params string[] names) =>
            names.Reverse().Skip(1).Aggregate(Path(names[^1]), (rest, name) => Op("$ifNull", Path(name), rest));

        public static BsonValue Text(params string[] names) => Convert(FirstOf(names), "string");

        /// <summary>
        /// One text or a list of texts, as one text: "a; b", as the Edit booking screen shows it. Anything else in the
        /// list that has no text is left out.
        /// </summary>
        public static BsonValue TextOrList(string name)
        {
            var next = Op("$ifNull", Convert("$$this", "string"), "");
            var joined = Op("$reduce", new BsonDocument
            {
                { "input", Path(name) },
                { "initialValue", "" },
                { "in", Cond(Op("$eq", next, ""), "$$value", Cond(Op("$eq", "$$value", ""), next, Op("$concat", "$$value", "; ", next))) }
            });
            return Cond(Op("$isArray", Path(name)), joined, Text(name));
        }

        /// <summary>The values of a list of ids that are among the given ones, each once. Not a list: none.</summary>
        public static BsonValue Only(BsonValue list, IEnumerable<int> ids) =>
            Op("$setIntersection", Cond(Op("$isArray", list), list, new BsonArray()), new BsonArray(ids));

        /// <summary>The id when it is one of the known ones; otherwise blank.</summary>
        public static BsonValue Known(BsonValue id, IEnumerable<int> known) => Cond(Op("$in", id, new BsonArray(known)), id, BsonNull.Value);

        /// <summary>How many documents a lookup found.</summary>
        public static BsonValue SizeOf(string name) => Op("$size", Path(name));

        /// <summary>A whole-number id as text: ids can be too large for JavaScript numbers.</summary>
        public static BsonValue IdText(string name) => Convert(Id(name), "string");

        public static BsonValue Id(string name) => Convert(Path(name), "long");

        /// <summary>The number, or 0 when there is none.</summary>
        public static BsonValue NumberOrZero(string name) => NumberOr(Path(name), 0.0);

        /// <summary>The number, or blank when there is none.</summary>
        public static BsonValue Number(params string[] names) => NumberOr(FirstOf(names), BsonNull.Value);

        private static BsonValue NumberOr(BsonValue value, BsonValue fallback) =>
            Cond(Op("$isNumber", value), Op("$toDouble", value), fallback);

        public static BsonValue Date(params string[] names) =>
            names.Reverse().Aggregate((BsonValue)BsonNull.Value,
                (rest, name) => Cond(IsDate(Path(name)), Path(name), rest));

        private static BsonValue IsDate(BsonValue value) => Op("$eq", Op("$type", value), "date");

        /// <summary>
        /// The first day of the date's period, as the Revenue report's PeriodStart: weeks start on Monday. Worked out by
        /// hand because $dateTrunc needs MongoDB 5.
        /// </summary>
        public static BsonValue PeriodStart(BsonValue date, DataPeriod period)
        {
            BsonValue Steps(int firstDay, long days)
            {
                var origin = new BsonDateTime(firstDay * DayMs);
                return Op("$add", origin, Op("$multiply", Op("$floor", Op("$divide", Op("$subtract", date, origin), days * DayMs)), days * DayMs));
            }
            return Cond(Op("$eq", Op("$ifNull", date, BsonNull.Value), BsonNull.Value), BsonNull.Value, period switch
            {
                DataPeriod.Month => Op("$dateFromParts", new BsonDocument { { "year", Op("$year", date) }, { "month", Op("$month", date) } }),
                DataPeriod.Week => Steps(-3, 7),   // 1970-01-01 was a Thursday, so the Monday before it is day -3
                _ => Steps(0, 1)
            });
        }

        /// <summary>Text to put rows together by: spaces around it make no difference, and empty text is blank.</summary>
        public static BsonValue Trimmed(BsonValue text)
        {
            var trimmed = Op("$trim", new BsonDocument("input", text));
            return Cond(Op("$in", Op("$ifNull", trimmed, ""), new BsonArray { "" }), BsonNull.Value, trimmed);
        }

        /// <summary>True only when the stored value is true.</summary>
        public static BsonValue IsTrue(string name) => Op("$eq", Path(name), true);

        /// <summary>False only when the stored value is false, as Staff Master reads "active".</summary>
        public static BsonValue IsNotFalse(string name) => Op("$ne", Path(name), false);

        /// <summary>One of two choices: the first when the stored text is that, anything else is the other.</summary>
        public static BsonValue IsOrElse(string name, string value, string otherwise) => Cond(Op("$eq", Path(name), value), value, otherwise);

        // ----- Bookings -----

        /// <summary>
        /// The status name without old spellings; none reads as confirmed (as BookingStatuses.IdOf). Unlike IdOf,
        /// a status it does not know is not an error: it stays as stored.
        /// </summary>
        public static BsonValue BookingStatus()
        {
            var stored = Text("status", "Status");
            var name = Op("$toLower", Op("$trim", new BsonDocument("input", stored)));
            BsonDocument Case(string from, string to) => new() { { "case", Op("$eq", name, from) }, { "then", to } };
            return Op("$switch", new BsonDocument
            {
                { "branches", new BsonArray
                    {
                        Case("", BookingStatuses.Confirmed),
                        Case("confirmed", BookingStatuses.Confirmed),
                        Case("checkedin", BookingStatuses.CheckedIn),
                        Case("checkin", BookingStatuses.CheckedIn),
                        Case("checkedout", BookingStatuses.CheckedOut),
                        Case("checkout", BookingStatuses.CheckedOut),
                        Case("cancelled", BookingStatuses.Cancelled),
                        Case("canceled", BookingStatuses.Cancelled)
                    }
                },
                { "default", stored }
            });
        }

        /// <summary>
        /// A master-data id as its choice key. An id that is not in the list gives <see cref="DataQueryCatalog.UnknownKey"/>;
        /// no id (missing, null, or the 0 of a booking saved without one) gives blank.
        /// </summary>
        public static BsonValue MasterId(string name, IEnumerable<(long Id, string Key)> known)
        {
            var branches = new BsonArray
            {
                new BsonDocument
                {
                    { "case", Op("$in", Op("$ifNull", Path(name), 0), new BsonArray { 0 }) },
                    { "then", BsonNull.Value }
                }
            };
            foreach (var (id, key) in known)
                branches.Add(new BsonDocument { { "case", Op("$eq", Path(name), id) }, { "then", key } });
            return Op("$switch", new BsonDocument { { "branches", branches }, { "default", DataQueryCatalog.UnknownKey } });
        }

        /// <summary>Whole nights between the two dates, never less than one. Blank when a date is missing.</summary>
        public static BsonValue Nights() => Nights(CheckIn(), CheckOut());

        public static BsonValue Nights(BsonValue checkIn, BsonValue checkOut)
        {
            BsonValue Day(BsonValue date) => Op("$floor", Op("$divide", Op("$subtract", date, Epoch), DayMs));
            return Cond(
                Op("$and", Op("$ne", checkIn, BsonNull.Value), Op("$ne", checkOut, BsonNull.Value)),
                Op("$max", 1, Op("$subtract", Day(checkOut), Day(checkIn))),
                BsonNull.Value);
        }

        public static BsonValue CheckIn() => Date("checkInDate", "checkinDate");
        public static BsonValue CheckOut() => Date("checkOutDate", "checkoutDate");

        /// <summary>A booking marked Paid with no amount recorded counts as fully paid.</summary>
        public static BsonValue Paid() => Cond(
            Op("$and",
                Op("$eq", Op("$type", Path("amountPaid")), "missing"),
                Op("$eq", Path("paymentStatusId"), BookingStatuses.PaidPaymentStatusId)),
            NumberOrZero("totalPrice"),
            NumberOrZero("amountPaid"));

        /// <summary>Rounded to cents, so that "= 50.10" finds a balance worked out as 50.0999999.</summary>
        public static BsonValue Balance() =>
            Op("$round", Op("$max", 0.0, Op("$subtract", NumberOrZero("totalPrice"), Paid())), 2);

        /// <summary>
        /// As the Cancellations report: older cancellations may have no cancelledAt, so the last time the booking
        /// changed. Blank for a booking that is not cancelled.
        /// </summary>
        public static BsonValue CancelledOn() =>
            Cond(Op("$eq", BookingStatus(), BookingStatuses.Cancelled), Date("cancelledAt", "lastModified"), BsonNull.Value);
    }
}
