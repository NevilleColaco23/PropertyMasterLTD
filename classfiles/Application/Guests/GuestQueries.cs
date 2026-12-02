using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using MyWarehouse.Application.Common.Exceptions;

namespace MyWarehouse.Application.Guests
{
    public sealed record GuestListItem(long GuestId, string FirstName, string LastName, string Email, string PhoneNumber,
        string Nationality, bool NeedsDetails, string? PhotoId, bool HasIdDocument);

    /// <summary>How many of the user's guests fall under each filter chip (search not applied).</summary>
    public sealed record GuestCounts(long All, long NeedsDetails, long NoIdDocument);

    public sealed record GuestList(List<GuestListItem> Items, long Total, bool CanEdit, GuestCounts Counts);

    /// <summary>The list's filter chips and search box, as a Mongo filter. Kept apart from the database so it can be tested.</summary>
    public static class GuestListFilter
    {
        public const string NeedsDetails = "needsDetails";
        public const string NoIdDocument = "noIdDocument";

        public static FilterDefinition<BsonDocument> Chip(string? chip, IEnumerable<BsonValue> guestsWithIdDocument)
        {
            var f = Builders<BsonDocument>.Filter;
            return chip switch
            {
                NeedsDetails => f.Eq("needsDetails", true),
                NoIdDocument => f.Nin("guestId", guestsWithIdDocument),
                _ => f.Empty,
            };
        }

        /// <summary>Each word must match somewhere, so "jane doe" finds first name Jane + last name Doe. Typed text is never a pattern.</summary>
        public static FilterDefinition<BsonDocument> Search(string? search)
        {
            var f = Builders<BsonDocument>.Filter;
            var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5)
                .Select(w => new BsonRegularExpression(Regex.Escape(w), "i"))
                .Select(p => f.Or(new[] { "firstName", "lastName", "email", "phoneNumber", "nationality" }.Select(name => f.Regex(name, p))))
                .ToList();
            return words.Count == 0 ? f.Empty : f.And(words);
        }
    }

    public sealed record GuestFileInfo(string Id, string Type, string FileName, string ContentType, long Size, DateTime UploadedAt);

    public sealed record GuestStay(string BookingId, string RoomNumber, DateTime? CheckIn, DateTime? CheckOut, string Status);

    public class GuestDetails
    {
        public long GuestId { get; init; }
        public string FirstName { get; init; } = "";
        public string LastName { get; init; } = "";
        public string Email { get; init; } = "";
        public string PhoneNumber { get; init; } = "";
        public string Nationality { get; init; } = "";
        public string Address { get; init; } = "";
        public string PlaceOfBirth { get; init; } = "";
        public string? DateOfBirth { get; init; }
        public string IdType { get; init; } = "";
        public string IdNumber { get; init; } = "";
        public string? PhotoId { get; init; }
        public bool CanEdit { get; init; }
        public List<GuestFileInfo> Documents { get; init; } = new();
        public List<GuestStay> Stays { get; init; } = new();
    }

    public sealed record GuestFileContent(byte[] Data, string ContentType, string FileName);

    public sealed record GetGuestsQuery(GuestAccess Access, string? Search, string? Filter, int Page, int PageSize) : IRequest<GuestList>;
    public sealed record GetGuestDetailsQuery(GuestAccess Access, long GuestId) : IRequest<GuestDetails>;
    public sealed record GetGuestFileQuery(GuestAccess Access, long GuestId, string FileId, string Kind) : IRequest<GuestFileContent>;

    public class GuestQueryHandlers :
        IRequestHandler<GetGuestsQuery, GuestList>,
        IRequestHandler<GetGuestDetailsQuery, GuestDetails>,
        IRequestHandler<GetGuestFileQuery, GuestFileContent>
    {
        private readonly IMongoDatabase _db;

        public GuestQueryHandlers(IMongoDatabase db) => _db = db;

        public async Task<GuestList> Handle(GetGuestsQuery r, CancellationToken ct)
        {
            var f = Builders<BsonDocument>.Filter;
            var scope = await GuestScope.Filter(_db, r.Access.PropertyIds, ct);

            // Guests that have an identity document uploaded (passport, national ID, driving licence)
            var withId = await (await _db.GetCollection<BsonDocument>(MongoCollections.GuestFilesCollection)
                .DistinctAsync<BsonValue>("guestId", f.And(f.Eq("kind", GuestFileRules.Document), f.In("type", GuestFileRules.IdDocumentTypes)),
                    cancellationToken: ct)).ToListAsync(ct);
            var withIdSet = withId.Where(v => v.IsNumeric).Select(v => v.ToInt64()).ToHashSet();

            var guests = _db.GetCollection<BsonDocument>(MongoCollections.GuestsCollection);
            var counts = new GuestCounts(
                await guests.CountDocumentsAsync(scope, cancellationToken: ct),
                await guests.CountDocumentsAsync(f.And(scope, GuestListFilter.Chip(GuestListFilter.NeedsDetails, withId)), cancellationToken: ct),
                await guests.CountDocumentsAsync(f.And(scope, GuestListFilter.Chip(GuestListFilter.NoIdDocument, withId)), cancellationToken: ct));

            var filter = f.And(scope, GuestListFilter.Chip(r.Filter, withId), GuestListFilter.Search(r.Search));
            var size = Math.Clamp(r.PageSize, 1, 100);
            var total = await guests.CountDocumentsAsync(filter, cancellationToken: ct);
            var docs = await guests.Find(filter)
                .Sort(Builders<BsonDocument>.Sort.Ascending("firstName").Ascending("lastName").Ascending("guestId"))
                .Skip((int)Math.Min((long)Math.Max(r.Page, 0) * size, int.MaxValue)).Limit(size).ToListAsync(ct);

            return new GuestList(docs.Select(d => new GuestListItem(
                GuestDoc.Long(d, "guestId"), GuestDoc.Text(d, "firstName"), GuestDoc.Text(d, "lastName"), GuestDoc.Text(d, "email"),
                GuestDoc.Text(d, "phoneNumber"), GuestDoc.Text(d, "nationality"),
                d.TryGetValue("needsDetails", out var n) && n.IsBoolean && n.AsBoolean, GuestDoc.PhotoId(d),
                withIdSet.Contains(GuestDoc.Long(d, "guestId")))).ToList(), total, r.Access.CanEdit, counts);
        }

        public async Task<GuestDetails> Handle(GetGuestDetailsQuery r, CancellationToken ct)
        {
            var g = await GuestScope.Find(_db, r.GuestId, r.Access.PropertyIds, ct) ?? throw new EntityNotFoundException("Guest", r.GuestId);
            var f = Builders<BsonDocument>.Filter;

            var files = await _db.GetCollection<BsonDocument>(MongoCollections.GuestFilesCollection)
                .Find(f.And(f.Eq("guestId", r.GuestId), f.Eq("kind", GuestFileRules.Document)))
                .Project(Builders<BsonDocument>.Projection.Exclude("data"))
                .Sort(Builders<BsonDocument>.Sort.Descending("uploadedAt")).ToListAsync(ct);

            var stays = await _db.GetCollection<BsonDocument>(MongoCollections.BookingsCollection)
                .Find(f.And(f.Eq("guestId", r.GuestId), f.In("propertyId", r.Access.PropertyIds)))
                .Sort(Builders<BsonDocument>.Sort.Descending("checkInDate")).Limit(10).ToListAsync(ct);

            return new GuestDetails
            {
                GuestId = r.GuestId,
                FirstName = GuestDoc.Text(g, "firstName"), LastName = GuestDoc.Text(g, "lastName"),
                Email = GuestDoc.Text(g, "email"), PhoneNumber = GuestDoc.Text(g, "phoneNumber"),
                Nationality = GuestDoc.Text(g, "nationality"), Address = GuestDoc.Text(g, "address"),
                PlaceOfBirth = GuestDoc.Text(g, "placeOfBirth"),
                DateOfBirth = GuestDoc.Date(g, "dateOfBirth")?.ToString("yyyy-MM-dd"),
                IdType = GuestDoc.IdType(g), IdNumber = GuestDoc.IdNumber(g),
                PhotoId = GuestDoc.PhotoId(g), CanEdit = r.Access.CanEdit,
                Documents = files.Select(GuestDoc.FileInfo).ToList(),
                Stays = stays.Select(b => new GuestStay(GuestDoc.Text(b, "bookingId"), GuestDoc.Text(b, "roomNumber"),
                    GuestDoc.Date(b, "checkInDate"), GuestDoc.Date(b, "checkOutDate"),
                    GuestDoc.Text(b, "status") is { Length: > 0 } s ? s : "confirmed")).ToList(),
            };
        }

        public async Task<GuestFileContent> Handle(GetGuestFileQuery r, CancellationToken ct)
        {
            var missing = new EntityNotFoundException("Guest file", (object)r.FileId);
            if (!ObjectId.TryParse(r.FileId, out var id) || await GuestScope.Find(_db, r.GuestId, r.Access.PropertyIds, ct) == null) throw missing;

            // Matching on guestId too, so a file id can't be read through another guest; and on kind, so a
            // document can't be fetched through the photo address, which isn't activity-logged
            var f = Builders<BsonDocument>.Filter;
            var file = await _db.GetCollection<BsonDocument>(MongoCollections.GuestFilesCollection)
                .Find(f.And(f.Eq("_id", id), f.Eq("guestId", r.GuestId), f.Eq("kind", r.Kind))).FirstOrDefaultAsync(ct) ?? throw missing;
            return new GuestFileContent(file["data"].AsByteArray, GuestDoc.Text(file, "contentType"), GuestDoc.Text(file, "fileName"));
        }
    }

    /// <summary>Reads guest documents tolerantly: seeded and older guests have missing or differently typed fields.</summary>
    internal static class GuestDoc
    {
        public static string Text(BsonDocument d, string name) =>
            d.TryGetValue(name, out var v) && !v.IsBsonNull ? v.ToString() ?? "" : "";

        public static long Long(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToInt64() : 0;

        public static DateTime? Date(BsonDocument d, string name) =>
            d.TryGetValue(name, out var v) && v.IsValidDateTime ? v.ToUniversalTime() : null;

        public static string? PhotoId(BsonDocument d) => Text(d, "photoFileId") is { Length: > 0 } id ? id : null;

        // Seeded guests carry passportNumber instead of idType + idNumber
        public static string IdNumber(BsonDocument d) => Text(d, "idNumber") is { Length: > 0 } n ? n : Text(d, "passportNumber");

        public static string IdType(BsonDocument d) => Text(d, "idType") is { Length: > 0 } t ? t
            : Text(d, "idNumber").Length == 0 && Text(d, "passportNumber").Length > 0 ? "Passport" : "";

        public static GuestFileInfo FileInfo(BsonDocument d) => new(Text(d, "_id"), Text(d, "type"), Text(d, "fileName"),
            Text(d, "contentType"), Long(d, "size"), Date(d, "uploadedAt") ?? DateTime.MinValue);
    }
}
