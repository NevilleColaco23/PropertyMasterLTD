using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Bookings;

namespace PropertyMaster.Application.Bookings.Queries
{
    public class BookingEditGuest
    {
        public long GuestId { get; set; }
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Nationality { get; set; } = string.Empty;
        // Collected at check-in
        public string IdType { get; set; } = string.Empty;
        public string IdNumber { get; set; } = string.Empty;
        public DateTime? DateOfBirth { get; set; }
        public string Address { get; set; } = string.Empty;
        public string PlaceOfBirth { get; set; } = string.Empty;
    }

    /// <summary>A booking plus its guest, shaped for the Edit &amp; confirm screen.</summary>
    public class BookingEditResponse
    {
        public string BookingId { get; set; } = string.Empty;
        public int PropertyId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;
        public DateTime CheckInDate { get; set; }
        public DateTime CheckOutDate { get; set; }
        public int NumberOfGuests { get; set; } = 1;
        public double TotalPrice { get; set; }
        // Strings: these ids exceed JavaScript's safe integer range
        public string PaymentStatusId { get; set; } = string.Empty;
        public string BookingSourceId { get; set; } = string.Empty;
        public string SpecialRequests { get; set; } = string.Empty;
        public int Adults { get; set; }
        public int Children { get; set; }
        public int Nights { get; set; }
        public double TaxAmount { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string Remarks { get; set; } = string.Empty;
        public string RoomPreferences { get; set; } = string.Empty;
        public bool IsConfirmed { get; set; }
        /// <summary>"confirmed", "checkedin", "checkedout" or "cancelled" (older bookings have none and read as confirmed).</summary>
        public string Status { get; set; } = "confirmed";
        /// <summary>Money received so far (taken at check-in or check-out).</summary>
        public double AmountPaid { get; set; }
        public string PaymentMethod { get; set; } = string.Empty;
        /// <summary>The booking's history, one readable line per action, oldest first (see BookingLog).</summary>
        public List<string> Log { get; set; } = new();
        public BookingEditGuest Guest { get; set; } = new();
    }

    public class GetBookingForEditQuery : IRequest<BookingEditResponse?>
    {
        public string BookingId { get; }
        public GetBookingForEditQuery(string bookingId) => BookingId = bookingId;
    }

    public class GetBookingForEditQueryHandler : IRequestHandler<GetBookingForEditQuery, BookingEditResponse?>
    {
        private const string GuestsCollection = "Guests";

        private readonly IMongoDatabase _database;

        public GetBookingForEditQueryHandler(IMongoDatabase database) => _database = database;

        public async Task<BookingEditResponse?> Handle(GetBookingForEditQuery request, CancellationToken cancellationToken)
        {
            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            var b = await bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", request.BookingId))
                .FirstOrDefaultAsync(cancellationToken);
            if (b == null) return null;

            var response = new BookingEditResponse
            {
                BookingId = Str(b, "bookingId"),
                PropertyId = (int)Num(b, "propertyId"),
                RoomNumber = Str(b, "roomNumber"),
                CheckInDate = Date(b, "checkInDate"),
                CheckOutDate = Date(b, "checkOutDate"),
                NumberOfGuests = Math.Max(1, (int)Num(b, "numberOfGuests")),
                TotalPrice = b.TryGetValue("totalPrice", out var tp) && tp.IsNumeric ? tp.ToDouble() : 0,
                PaymentStatusId = Id(b, "paymentStatusId"),
                BookingSourceId = Id(b, "bookingSourceId"),
                SpecialRequests = b.TryGetValue("specialRequests", out var sr) && sr.IsBsonArray
                    ? string.Join("; ", sr.AsBsonArray.Select(x => x.ToString()))
                    : string.Empty,
                Adults = (int)Num(b, "adults"),
                Children = (int)Num(b, "children"),
                Nights = (int)Num(b, "nights"),
                TaxAmount = b.TryGetValue("taxAmount", out var tax) && tax.IsNumeric ? tax.ToDouble() : 0,
                Currency = Str(b, "currency"),
                Remarks = Str(b, "remarks"),
                RoomPreferences = Str(b, "roomPreferences"),
                // Documents without the flag (older data) count as confirmed
                IsConfirmed = !b.TryGetValue("isConfirmed", out var ic) || !ic.IsBoolean || ic.AsBoolean,
                Status = b.TryGetValue("status", out var st) && st.IsString && st.AsString.Length > 0 ? st.AsString : "confirmed",
                AmountPaid = b.TryGetValue("amountPaid", out var paid) && paid.IsNumeric ? paid.ToDouble() : 0,
                PaymentMethod = b.TryGetValue("paymentMethod", out var pm) && pm.IsString ? pm.AsString : string.Empty,
                Log = b.TryGetValue(BookingLog.Field, out var lg) && lg.IsBsonArray
                    ? lg.AsBsonArray.Where(x => x.IsString).Select(x => x.AsString).ToList()
                    : new List<string>()
            };

            var guestId = Num(b, "guestId");
            var guests = _database.GetCollection<BsonDocument>(GuestsCollection);
            var g = await guests.Find(Builders<BsonDocument>.Filter.Eq("guestId", BsonValue.Create(guestId)))
                .FirstOrDefaultAsync(cancellationToken);
            response.Guest = new BookingEditGuest
            {
                GuestId = guestId,
                FirstName = g == null ? string.Empty : Str(g, "firstName"),
                LastName = g == null ? string.Empty : Str(g, "lastName"),
                Email = g == null ? string.Empty : Str(g, "email"),
                PhoneNumber = g == null ? string.Empty : Str(g, "phoneNumber"),
                Nationality = g == null ? string.Empty : Str(g, "nationality"),
                IdType = g == null ? string.Empty : Str(g, "idType"),
                IdNumber = g == null ? string.Empty : Str(g, "idNumber"),
                DateOfBirth = g != null && g.TryGetValue("dateOfBirth", out var dob) && dob.IsValidDateTime ? dob.ToUniversalTime() : null,
                Address = g == null ? string.Empty : Str(g, "address"),
                PlaceOfBirth = g == null ? string.Empty : Str(g, "placeOfBirth")
            };

            return response;
        }

        private static string Str(BsonDocument d, string key)
            => d.TryGetValue(key, out var v) && v.IsString ? v.AsString : string.Empty;

        private static long Num(BsonDocument d, string key)
            => d.TryGetValue(key, out var v) && v.IsNumeric ? v.ToInt64() : 0;

        private static string Id(BsonDocument d, string key)
            => d.TryGetValue(key, out var v) && v.IsNumeric ? v.ToInt64().ToString() : string.Empty;

        private static DateTime Date(BsonDocument d, string key)
            => d.TryGetValue(key, out var v) && v.IsValidDateTime ? v.ToUniversalTime() : DateTime.MinValue;
    }
}
