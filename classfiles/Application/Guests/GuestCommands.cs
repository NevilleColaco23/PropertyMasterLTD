using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.Guests
{
    public class SaveGuestRequest
    {
        [Required, StringLength(100)] public string FirstName { get; set; } = "";
        [StringLength(100)] public string? LastName { get; set; }
        [StringLength(200), RegularExpression(@"^$|^[^@\s]+@[^@\s]+$", ErrorMessage = "Enter a valid email address")] public string? Email { get; set; }
        [StringLength(40)] public string? PhoneNumber { get; set; }
        [StringLength(80)] public string? Nationality { get; set; }
        [StringLength(500)] public string? Address { get; set; }
        [StringLength(100)] public string? PlaceOfBirth { get; set; }
        public DateTime? DateOfBirth { get; set; }
        [StringLength(40)] public string? IdType { get; set; }
        [StringLength(60)] public string? IdNumber { get; set; }

        /// <summary>New guests only: the property the guest is added to. Must be one the user has access to.</summary>
        public int? PropertyId { get; set; }
    }

    public sealed record CreateGuestCommand(GuestAccess Access, int UserId, SaveGuestRequest Guest) : IRequest<long>;
    public sealed record UpdateGuestCommand(GuestAccess Access, int UserId, long GuestId, SaveGuestRequest Guest) : IRequest<Unit>;
    public sealed record AddGuestFileCommand(GuestAccess Access, int UserId, long GuestId, string Kind, string Type, string FileName, byte[] Data) : IRequest<string>;
    public sealed record DeleteGuestFileCommand(GuestAccess Access, int UserId, long GuestId, string FileId) : IRequest<Unit>;

    /// <summary>What may be stored. The type is decided from the bytes, never from the name or type the browser claims.</summary>
    public static class GuestFileRules
    {
        public const string Photo = "photo";
        public const string Document = "document";
        public const int MaxBytes = 5 * 1024 * 1024;
        public const int MaxDocuments = 20;

        public static readonly string[] DocumentTypes = { "Passport", "National ID", "Driving licence", "Visa", "Booking voucher", "Payment proof", "Other" };

        /// <summary>The document types that prove who the guest is (the "No ID document" filter looks for these).</summary>
        public static readonly string[] IdDocumentTypes = { "Passport", "National ID", "Driving licence" };

        public static string? DetectContentType(byte[] b)
        {
            bool At(int offset, params byte[] sig) => b.Length >= offset + sig.Length && b.AsSpan(offset, sig.Length).SequenceEqual(sig);
            if (At(0, 0xFF, 0xD8, 0xFF)) return "image/jpeg";
            if (At(0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)) return "image/png";
            if (At(0, 0x52, 0x49, 0x46, 0x46) && At(8, 0x57, 0x45, 0x42, 0x50)) return "image/webp";
            if (At(0, 0x25, 0x50, 0x44, 0x46, 0x2D)) return "application/pdf";
            return null;
        }

        /// <summary>The content type to store, or an error the user can act on.</summary>
        public static (string? ContentType, string? Error) Check(string kind, string type, byte[] data)
        {
            if (data.Length == 0) return (null, "The file is empty");
            if (data.Length > MaxBytes) return (null, "The file is larger than 5 MB");
            var detected = DetectContentType(data);
            if (detected == null) return (null, "Only JPEG, PNG, WebP or PDF files can be uploaded");
            if (kind == Photo && detected == "application/pdf") return (null, "The photo must be an image");
            if (kind == Document && !DocumentTypes.Contains(type)) return (null, "Choose a document type");
            return (detected, null);
        }

        /// <summary>The bare file name, without any path or control characters.</summary>
        public static string SafeName(string? name)
        {
            var bare = (name ?? "").Split('/', '\\').Last();
            bare = new string(bare.Where(c => !char.IsControl(c) && c != '"').ToArray()).Trim();
            if (bare.Length == 0) bare = "file";
            return bare.Length > 120 ? bare[^120..] : bare; // keeps the extension
        }
    }

    public class GuestCommandHandlers :
        IRequestHandler<CreateGuestCommand, long>,
        IRequestHandler<UpdateGuestCommand, Unit>,
        IRequestHandler<AddGuestFileCommand, string>,
        IRequestHandler<DeleteGuestFileCommand, Unit>
    {
        private readonly IMongoDatabase _db;

        public GuestCommandHandlers(IMongoDatabase db) => _db = db;

        private IMongoCollection<BsonDocument> Guests => _db.GetCollection<BsonDocument>(MongoCollections.GuestsCollection);
        private IMongoCollection<BsonDocument> Files => _db.GetCollection<BsonDocument>(MongoCollections.GuestFilesCollection);

        public async Task<long> Handle(CreateGuestCommand r, CancellationToken ct)
        {
            if (r.Guest.PropertyId is not int propertyId || !r.Access.PropertyIds.Contains(propertyId))
                throw new InputValidationException(("PropertyId", "Choose a property you have access to"));
            var fields = Fields(r.Guest);

            // Next guestId = highest existing + 1, the same as quick guests
            var last = await Guests.Find(Builders<BsonDocument>.Filter.Type("guestId", "number"))
                .Sort(Builders<BsonDocument>.Sort.Descending("guestId")).Limit(1).FirstOrDefaultAsync(ct);
            var guestId = (last == null ? 0 : GuestDoc.Long(last, "guestId")) + 1;

            var now = DateTime.UtcNow;
            var doc = new BsonDocument
            {
                { "guestId", guestId }, { "propertyId", propertyId }, { "isActive", true }, { "needsDetails", false },
                { "createdDate", now }, { "createdBy", r.UserId }, { "lastModified", now }, { "lastModifiedBy", r.UserId }
            };
            doc.AddRange(fields);
            await Guests.InsertOneAsync(doc, cancellationToken: ct);
            return guestId;
        }

        public async Task<Unit> Handle(UpdateGuestCommand r, CancellationToken ct)
        {
            var guest = await Require(r.GuestId, r.Access, ct);
            var set = Fields(r.Guest);
            set["needsDetails"] = false;
            Stamp(set, r.UserId);
            await Guests.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", guest["_id"]), new BsonDocument("$set", set), cancellationToken: ct);
            return Unit.Value;
        }

        public async Task<string> Handle(AddGuestFileCommand r, CancellationToken ct)
        {
            var guest = await Require(r.GuestId, r.Access, ct);
            var (contentType, error) = GuestFileRules.Check(r.Kind, r.Type, r.Data);
            if (error != null) throw new InputValidationException(("File", error));

            var f = Builders<BsonDocument>.Filter;
            var sameKind = f.And(f.Eq("guestId", r.GuestId), f.Eq("kind", r.Kind));
            if (r.Kind == GuestFileRules.Document && await Files.CountDocumentsAsync(sameKind, cancellationToken: ct) >= GuestFileRules.MaxDocuments)
                throw new InputValidationException(("File", $"A guest can have at most {GuestFileRules.MaxDocuments} documents"));

            var id = ObjectId.GenerateNewId();
            await Files.InsertOneAsync(new BsonDocument
            {
                { "_id", id }, { "guestId", r.GuestId }, { "kind", r.Kind }, { "type", r.Type }, { "fileName", GuestFileRules.SafeName(r.FileName) },
                { "contentType", contentType! }, { "size", r.Data.Length }, { "data", new BsonBinaryData(r.Data) },
                { "uploadedAt", DateTime.UtcNow }, { "uploadedBy", r.UserId }
            }, cancellationToken: ct);

            if (r.Kind == GuestFileRules.Photo)
            {
                // Point the guest at the new photo first, then drop the old ones, so there is never a missing photo
                var set = new BsonDocument("photoFileId", id.ToString());
                Stamp(set, r.UserId);
                await Guests.UpdateOneAsync(f.Eq("_id", guest["_id"]), new BsonDocument("$set", set), cancellationToken: ct);
                await Files.DeleteManyAsync(f.And(sameKind, f.Ne("_id", id)), ct);
            }
            return id.ToString();
        }

        public async Task<Unit> Handle(DeleteGuestFileCommand r, CancellationToken ct)
        {
            var guest = await Require(r.GuestId, r.Access, ct);
            var missing = new EntityNotFoundException("Guest file", (object)r.FileId);
            if (!ObjectId.TryParse(r.FileId, out var id)) throw missing;

            var f = Builders<BsonDocument>.Filter;
            var result = await Files.DeleteOneAsync(f.And(f.Eq("_id", id), f.Eq("guestId", r.GuestId)), ct);
            if (result.DeletedCount == 0) throw missing;

            await Guests.UpdateOneAsync(f.And(f.Eq("_id", guest["_id"]), f.Eq("photoFileId", r.FileId)),
                Builders<BsonDocument>.Update.Unset("photoFileId"), cancellationToken: ct);
            return Unit.Value;
        }

        private async Task<BsonDocument> Require(long guestId, GuestAccess access, CancellationToken ct) =>
            await GuestScope.Find(_db, guestId, access.PropertyIds, ct) ?? throw new EntityNotFoundException("Guest", guestId);

        private static void Stamp(BsonDocument set, int userId)
        {
            set["lastModified"] = DateTime.UtcNow;
            set["lastModifiedBy"] = userId;
        }

        private static BsonDocument Fields(SaveGuestRequest g)
        {
            static string T(string? s) => (s ?? "").Trim();
            if (T(g.FirstName).Length == 0) throw new InputValidationException(("FirstName", "First name is required"));
            if (g.DateOfBirth is { } dob && (dob.Date > DateTime.UtcNow.Date || dob.Year < 1900))
                throw new InputValidationException(("DateOfBirth", "Enter a valid date of birth"));

            return new BsonDocument
            {
                { "firstName", T(g.FirstName) }, { "lastName", T(g.LastName) }, { "email", T(g.Email) }, { "phoneNumber", T(g.PhoneNumber) },
                { "nationality", T(g.Nationality) }, { "address", T(g.Address) }, { "placeOfBirth", T(g.PlaceOfBirth) },
                { "idType", T(g.IdType) }, { "idNumber", T(g.IdNumber) },
                // The old seed-only field is replaced by idNumber; left in place, clearing the ID would show it again
                { "passportNumber", "" },
                { "dateOfBirth", g.DateOfBirth is { } d ? (BsonValue)new BsonDateTime(DateTime.SpecifyKind(d.Date, DateTimeKind.Utc)) : BsonNull.Value },
            };
        }
    }
}
