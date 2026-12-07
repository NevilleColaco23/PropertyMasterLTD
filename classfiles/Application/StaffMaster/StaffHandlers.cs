using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.StaffMaster
{
    // ---------- Staff ----------

    public class SaveStaffRequest
    {
        [Required, StringLength(100)] public string FirstName { get; set; } = "";
        [StringLength(100)] public string? LastName { get; set; }
        [StringLength(200), RegularExpression(@"^$|^[^@\s]+@[^@\s]+$", ErrorMessage = "Enter a valid email address")] public string? Email { get; set; }
        [StringLength(40)] public string? PhoneNumber { get; set; }
        public DateTime? HireDate { get; set; }
        public int? DepartmentId { get; set; }
        public int? PositionId { get; set; }
        [StringLength(40)] public string? Shift { get; set; }
        public bool IsActive { get; set; } = true;

        /// <summary>The editor's properties this person works at (properties the editor can't see are kept as they are).</summary>
        public List<int> PropertyIds { get; set; } = new();

        /// <summary>The app login (user id) this person signs in with, so the Team Feed can show who they are. Null: none.</summary>
        public int? UserId { get; set; }
    }

    /// <param name="UserId">The linked app login, if any; UserName is its username.</param>
    public sealed record StaffListItem(long StaffId, string FirstName, string LastName, string Email, string PhoneNumber,
        int? DepartmentId, string DepartmentName, int? PositionId, string PositionName, string Shift, bool IsActive,
        DateTime? HireDate, List<int> PropertyIds, int OtherPropertyCount, int? UserId, string UserName);

    /// <summary>An app login that can be linked to a staff member: it has access to at least one of the editor's properties.</summary>
    /// <param name="LinkedStaffId">The staff member it is already linked to, if any (each login belongs to one person).</param>
    public sealed record LinkableUser(int Id, string UserName, string Email, List<int> PropertyIds, long? LinkedStaffId, string LinkedStaffName);

    public sealed record GetLinkableUsersQuery(StaffAccess Access) : IRequest<List<LinkableUser>>;

    public sealed record StaffCounts(long All, long Active, long Inactive);

    public sealed record StaffPage(List<StaffListItem> Items, long Total, StaffCounts Counts, bool CanEdit, bool CanEditLists);

    public sealed record GetStaffQuery(StaffAccess Access, string? Search, int? DepartmentId, int? PositionId, string? Status, int Page, int PageSize)
        : IRequest<StaffPage>;
    public sealed record GetStaffMemberQuery(StaffAccess Access, long StaffId) : IRequest<StaffListItem>;
    public sealed record CreateStaffCommand(StaffAccess Access, int UserId, SaveStaffRequest Staff) : IRequest<long>;
    public sealed record UpdateStaffCommand(StaffAccess Access, int UserId, long StaffId, SaveStaffRequest Staff) : IRequest<Unit>;

    // ---------- Departments and positions ----------

    public sealed record StaffListEntry(int Id, string Name, string Description, bool IsActive, long StaffCount);

    /// <summary>Both lists and the shift suggestions, for the staff form and filters.</summary>
    public sealed record StaffOptions(List<StaffListEntry> Departments, List<StaffListEntry> Positions, List<string> Shifts, bool CanEditLists);

    public sealed record GetStaffOptionsQuery(StaffAccess Access) : IRequest<StaffOptions>;

    public class SaveStaffListEntryRequest
    {
        [Required, StringLength(100)] public string Name { get; set; } = "";
        [StringLength(250)] public string? Description { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public sealed record SaveStaffListEntryCommand(StaffAccess Access, int UserId, StaffListKind Kind, int? Id, SaveStaffListEntryRequest Entry) : IRequest<int>;
    public sealed record DeleteStaffListEntryCommand(StaffAccess Access, StaffListKind Kind, int Id) : IRequest<Unit>;

    public class StaffHandlers :
        IRequestHandler<GetStaffQuery, StaffPage>,
        IRequestHandler<GetStaffMemberQuery, StaffListItem>,
        IRequestHandler<CreateStaffCommand, long>,
        IRequestHandler<UpdateStaffCommand, Unit>,
        IRequestHandler<GetStaffOptionsQuery, StaffOptions>,
        IRequestHandler<GetLinkableUsersQuery, List<LinkableUser>>,
        IRequestHandler<SaveStaffListEntryCommand, int>,
        IRequestHandler<DeleteStaffListEntryCommand, Unit>
    {
        private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
        private readonly IMongoDatabase _db;

        public StaffHandlers(IMongoDatabase db) => _db = db;

        private IMongoCollection<BsonDocument> Staff => _db.GetCollection<BsonDocument>(MongoCollections.StaffCollection);
        private IMongoCollection<BsonDocument> Users => _db.GetCollection<BsonDocument>(MongoCollections.UsersCollection);
        private IMongoCollection<BsonDocument> List(StaffListKind kind) => _db.GetCollection<BsonDocument>(StaffLists.Collection(kind));

        // ===== Staff =====

        public async Task<StaffPage> Handle(GetStaffQuery r, CancellationToken ct)
        {
            var scope = StaffRules.Scope(r.Access.PropertyIds);
            var counts = new StaffCounts(
                await Staff.CountDocumentsAsync(scope, cancellationToken: ct),
                await Staff.CountDocumentsAsync(F.And(scope, StaffRules.ListFilter(null, null, null, StaffRules.Active)), cancellationToken: ct),
                await Staff.CountDocumentsAsync(F.And(scope, StaffRules.ListFilter(null, null, null, StaffRules.Inactive)), cancellationToken: ct));

            var filter = F.And(scope, StaffRules.ListFilter(r.Search, r.DepartmentId, r.PositionId, r.Status));
            var size = Math.Clamp(r.PageSize, 1, 100);
            var total = await Staff.CountDocumentsAsync(filter, cancellationToken: ct);
            var docs = await Staff.Find(filter)
                .Sort(Builders<BsonDocument>.Sort.Ascending("firstName").Ascending("lastName").Ascending("_id"))
                .Skip((int)Math.Min((long)Math.Max(r.Page, 0) * size, int.MaxValue)).Limit(size).ToListAsync(ct);

            var names = await NamesAsync(docs, ct);
            return new StaffPage(docs.Select(d => Item(d, names, r.Access)).ToList(), total, counts, r.Access.CanEdit, r.Access.CanEditLists);
        }

        public async Task<StaffListItem> Handle(GetStaffMemberQuery r, CancellationToken ct)
        {
            var doc = await RequireAsync(r.StaffId, r.Access, ct);
            return Item(doc, await NamesAsync(new[] { doc }, ct), r.Access);
        }

        public async Task<long> Handle(CreateStaffCommand r, CancellationToken ct)
        {
            if (!r.Access.CanEdit) throw new InputValidationException(("Staff", "You can't change staff."));
            var fields = await FieldsAsync(r.Staff, null, ct);
            var propertyIds = StaffRules.MergeProperties(Array.Empty<int>(), r.Staff.PropertyIds, r.Access.PropertyIds);
            fields["userId"] = await LoginAsync(r.Staff.UserId, propertyIds, null, ct);

            // Next id = highest existing number + 1, the same as guests. Existing staff keep the number in staffId (which
            // has a unique index) and may have an ObjectId _id, so both fields are looked at.
            async Task<long> Highest(string field) =>
                StaffDoc.Long(await Staff.Find(F.Type(field, "number")).Sort(Builders<BsonDocument>.Sort.Descending(field))
                    .Limit(1).FirstOrDefaultAsync(ct) ?? new BsonDocument(), field);
            var staffId = Math.Max(await Highest("staffId"), await Highest("_id")) + 1;

            // Same kind of _id as the existing staff: the number when they use numbers, otherwise a new ObjectId
            var usesObjectIds = await Staff.Find(F.Type("_id", BsonType.ObjectId)).AnyAsync(ct);

            var now = DateTime.UtcNow;
            var doc = new BsonDocument
            {
                { "_id", usesObjectIds ? ObjectId.GenerateNewId() : (BsonValue)staffId }, { "staffId", staffId },
                { "propertyIds", new BsonArray(propertyIds) },
                { "createdDate", now }, { "createdBy", r.UserId }, { "lastModified", now }, { "lastModifiedBy", r.UserId }
            };
            doc.AddRange(fields);
            await Staff.InsertOneAsync(doc, cancellationToken: ct);
            return staffId;
        }

        public async Task<Unit> Handle(UpdateStaffCommand r, CancellationToken ct)
        {
            if (!r.Access.CanEdit) throw new InputValidationException(("Staff", "You can't change staff."));
            var current = await RequireAsync(r.StaffId, r.Access, ct);

            var set = await FieldsAsync(r.Staff, current, ct);
            var propertyIds = StaffRules.MergeProperties(StaffDoc.PropertyIds(current), r.Staff.PropertyIds, r.Access.PropertyIds);
            set["propertyIds"] = new BsonArray(propertyIds);
            set["userId"] = await LoginAsync(r.Staff.UserId, propertyIds, current, ct);
            set["lastModified"] = DateTime.UtcNow;
            set["lastModifiedBy"] = r.UserId;

            await Staff.UpdateOneAsync(F.Eq("_id", current["_id"]), new BsonDocument("$set", set), cancellationToken: ct);
            return Unit.Value;
        }

        /// <summary>The staff member, if they work at one of the user's properties; otherwise "not found".</summary>
        private async Task<BsonDocument> RequireAsync(long staffId, StaffAccess access, CancellationToken ct) =>
            await Staff.Find(F.And(F.Or(F.Eq("staffId", staffId), F.Eq("_id", staffId)), StaffRules.Scope(access.PropertyIds))).FirstOrDefaultAsync(ct)
            ?? throw new EntityNotFoundException("Staff member", staffId);

        private async Task<BsonDocument> FieldsAsync(SaveStaffRequest s, BsonDocument? current, CancellationToken ct)
        {
            static string T(string? v) => (v ?? "").Trim();
            if (T(s.FirstName).Length == 0) throw new InputValidationException(("FirstName", "First name is required"));
            if (s.HireDate is { } hired && (hired.Date > DateTime.UtcNow.Date.AddYears(1) || hired.Year < 1950))
                throw new InputValidationException(("HireDate", "Enter a valid hire date"));

            var currentDepartment = current == null ? null : StaffDoc.Int(current, "departmentId");
            var currentPosition = current == null ? null : StaffDoc.Int(current, "positionId");
            StaffRules.CheckListChoice(StaffListKind.Departments, s.DepartmentId, currentDepartment, await FindEntryAsync(StaffListKind.Departments, s.DepartmentId, ct));
            StaffRules.CheckListChoice(StaffListKind.Positions, s.PositionId, currentPosition, await FindEntryAsync(StaffListKind.Positions, s.PositionId, ct));

            return new BsonDocument
            {
                { "firstName", T(s.FirstName) }, { "lastName", T(s.LastName) }, { "email", T(s.Email) }, { "phoneNumber", T(s.PhoneNumber) },
                { "hireDate", s.HireDate is { } d ? (BsonValue)new BsonDateTime(DateTime.SpecifyKind(d.Date, DateTimeKind.Utc)) : BsonNull.Value },
                { "departmentId", s.DepartmentId is int dep ? (BsonValue)dep : BsonNull.Value },
                { "positionId", s.PositionId is int pos ? (BsonValue)pos : BsonNull.Value },
                { "shift", T(s.Shift) }, { "isActive", s.IsActive },
            };
        }

        /// <summary>The checked login to store on a staff member (see StaffLogin.Check), or null for none.</summary>
        private async Task<BsonValue> LoginAsync(int? userId, IReadOnlyCollection<int> staffProperties, BsonDocument? current, CancellationToken ct)
        {
            if (userId is not int id || id <= 0) return BsonNull.Value;
            // An unchanged link is kept even if the login has since lost access: the editor didn't touch it
            if (current != null && StaffDoc.Int(current, "userId") == id) return id;

            var user = await Users.Find(F.Eq("_id", id)).FirstOrDefaultAsync(ct);
            var other = await Staff.Find(current == null ? F.Eq("userId", id) : F.And(F.Eq("userId", id), F.Ne("_id", current["_id"])))
                .FirstOrDefaultAsync(ct);
            StaffLogin.Check(id, user, staffProperties, other == null ? null : StaffDoc.FullName(other));
            return id;
        }

        public async Task<List<LinkableUser>> Handle(GetLinkableUsersQuery r, CancellationToken ct)
        {
            if (r.Access.PropertyIds.Count == 0) return new List<LinkableUser>();
            var users = await Users.Find(new BsonDocument("PropertyAccessList", new BsonDocument("$elemMatch",
                    new BsonDocument { { "Id", new BsonDocument("$in", new BsonArray(r.Access.PropertyIds)) }, { "IsActive", true } })))
                .ToListAsync(ct);
            users = users.Where(u => u["_id"].IsNumeric).ToList();

            var ids = users.Select(u => u["_id"].ToInt32()).ToList();
            var linked = (await Staff.Find(F.In("userId", ids)).ToListAsync(ct))
                .Where(s => StaffDoc.Int(s, "userId") is int)
                .GroupBy(s => StaffDoc.Int(s, "userId")!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            return users.Select(u =>
                {
                    var id = u["_id"].ToInt32();
                    var staff = linked.GetValueOrDefault(id);
                    return new LinkableUser(id, StaffDoc.Text(u, "UserName"), StaffDoc.Text(u, "Email"),
                        Common.PropertyAccess.UserPropertyAccess.PropertyIdsOf(u).Where(r.Access.PropertyIds.Contains).ToList(),
                        staff == null ? null : StaffDoc.Id(staff), staff == null ? "" : StaffDoc.FullName(staff));
                })
                .OrderBy(u => u.UserName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private async Task<BsonDocument?> FindEntryAsync(StaffListKind kind, int? id, CancellationToken ct) =>
            id is int value ? await List(kind).Find(F.Eq("_id", value)).FirstOrDefaultAsync(ct) : null;

        private sealed record Names(Dictionary<int, string> Departments, Dictionary<int, string> Positions, Dictionary<int, string> Users);

        /// <summary>Department and position names, and the usernames of the logins linked to the given staff.</summary>
        private async Task<Names> NamesAsync(IEnumerable<BsonDocument> staff, CancellationToken ct)
        {
            async Task<Dictionary<int, string>> Read(StaffListKind kind) =>
                (await List(kind).Find(F.Empty).ToListAsync(ct)).Where(d => d["_id"].IsNumeric)
                    .ToDictionary(d => d["_id"].ToInt32(), d => StaffDoc.Text(d, "name"));

            var userIds = staff.Select(s => StaffDoc.Int(s, "userId")).OfType<int>().Distinct().ToList();
            var users = userIds.Count == 0
                ? new Dictionary<int, string>()
                : (await Users.Find(F.In("_id", userIds)).ToListAsync(ct)).Where(u => u["_id"].IsNumeric)
                    .ToDictionary(u => u["_id"].ToInt32(), u => StaffDoc.Text(u, "UserName"));

            return new Names(await Read(StaffListKind.Departments), await Read(StaffListKind.Positions), users);
        }

        private static StaffListItem Item(BsonDocument d, Names names, StaffAccess access)
        {
            var departmentId = StaffDoc.Int(d, "departmentId");
            var positionId = StaffDoc.Int(d, "positionId");
            var properties = StaffDoc.PropertyIds(d);
            return new StaffListItem(StaffDoc.Id(d), StaffDoc.Text(d, "firstName"), StaffDoc.Text(d, "lastName"),
                StaffDoc.Text(d, "email"), StaffDoc.Text(d, "phoneNumber"),
                departmentId, departmentId is int dep ? names.Departments.GetValueOrDefault(dep, "") : "",
                positionId, positionId is int pos ? names.Positions.GetValueOrDefault(pos, "") : "",
                StaffDoc.Text(d, "shift"), StaffDoc.IsActive(d), StaffDoc.Date(d, "hireDate"),
                // Only the user's own properties are named; the others are just counted
                properties.Where(access.PropertyIds.Contains).ToList(), properties.Count(id => !access.PropertyIds.Contains(id)),
                StaffDoc.Int(d, "userId"), StaffDoc.Int(d, "userId") is int u ? names.Users.GetValueOrDefault(u, "(deleted login)") : "");
        }

        // ===== Departments and positions =====

        public async Task<StaffOptions> Handle(GetStaffOptionsQuery r, CancellationToken ct)
        {
            var staffShifts = await (await Staff.DistinctAsync<BsonValue>("shift", StaffRules.Scope(r.Access.PropertyIds), cancellationToken: ct)).ToListAsync(ct);
            var shifts = StaffRules.DefaultShifts
                .Concat(staffShifts.Where(v => v.IsString).Select(v => v.AsString.Trim()).Where(v => v.Length > 0))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            return new StaffOptions(await EntriesAsync(StaffListKind.Departments, ct), await EntriesAsync(StaffListKind.Positions, ct), shifts, r.Access.CanEditLists);
        }

        private async Task<List<StaffListEntry>> EntriesAsync(StaffListKind kind, CancellationToken ct)
        {
            var field = StaffLists.StaffField(kind);
            var usage = (await Staff.Aggregate()
                    .Match(F.Type(field, "number"))
                    .Group(new BsonDocument { { "_id", "$" + field }, { "count", new BsonDocument("$sum", 1) } })
                    .ToListAsync(ct))
                .ToDictionary(g => g["_id"].ToInt32(), g => g["count"].ToInt64());

            return (await List(kind).Find(F.Empty).ToListAsync(ct))
                .Where(d => d["_id"].IsNumeric)
                .Select(d => new StaffListEntry(d["_id"].ToInt32(), StaffDoc.Text(d, "name"), StaffDoc.Text(d, "description"),
                    StaffDoc.IsActive(d), usage.GetValueOrDefault(d["_id"].ToInt32())))
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public async Task<int> Handle(SaveStaffListEntryCommand r, CancellationToken ct)
        {
            if (!r.Access.CanEditLists) throw new InputValidationException(("Name", "You can't change this list."));
            var label = StaffLists.Singular(r.Kind);
            var name = (r.Entry.Name ?? "").Trim();
            if (name.Length == 0) throw new InputValidationException(("Name", "Name is required"));

            // Names are unique in a list, ignoring case
            var sameName = await List(r.Kind).Find(F.Regex("name", new BsonRegularExpression($"^{System.Text.RegularExpressions.Regex.Escape(name)}$", "i")))
                .ToListAsync(ct);
            if (sameName.Any(d => r.Id is not int id || d["_id"].ToInt32() != id))
                throw new InputValidationException(("Name", $"There is already a {label} called \"{name}\"."));

            var fields = new BsonDocument
            {
                { "name", name }, { "description", (r.Entry.Description ?? "").Trim() }, { "isActive", r.Entry.IsActive },
                { "updatedAt", DateTime.UtcNow }, { "updatedBy", r.UserId }
            };

            if (r.Id is int existing)
            {
                var result = await List(r.Kind).UpdateOneAsync(F.Eq("_id", existing), new BsonDocument("$set", fields), cancellationToken: ct);
                if (result.MatchedCount == 0) throw new EntityNotFoundException(label, existing);
                return existing;
            }

            var last = await List(r.Kind).Find(F.Type("_id", "number")).Sort(Builders<BsonDocument>.Sort.Descending("_id")).Limit(1).FirstOrDefaultAsync(ct);
            var newId = (last == null ? 0 : last["_id"].ToInt32()) + 1;
            fields["_id"] = newId;
            fields["createdAt"] = DateTime.UtcNow;
            fields["createdBy"] = r.UserId;
            await List(r.Kind).InsertOneAsync(fields, cancellationToken: ct);
            return newId;
        }

        public async Task<Unit> Handle(DeleteStaffListEntryCommand r, CancellationToken ct)
        {
            if (!r.Access.CanEditLists) throw new InputValidationException(("Name", "You can't change this list."));
            var label = StaffLists.Singular(r.Kind);

            // Counted over all staff, not just the user's properties: another property's staff may use it
            var inUse = await Staff.CountDocumentsAsync(F.Eq(StaffLists.StaffField(r.Kind), r.Id), cancellationToken: ct);
            if (inUse > 0)
                throw new InputValidationException(("Name", $"{inUse} staff {(inUse == 1 ? "member has" : "members have")} this {label}. " +
                    "Change their " + label + " first, or untick Active to stop offering it."));

            var result = await List(r.Kind).DeleteOneAsync(F.Eq("_id", r.Id), ct);
            if (result.DeletedCount == 0) throw new EntityNotFoundException(label, r.Id);
            return Unit.Value;
        }
    }
}
