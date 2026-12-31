using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.StaffMaster;

namespace PropertyMaster.Application.DataQueries
{
    /// <param name="ViewablePages">From <see cref="IDataQueryAccess"/>.</param>
    /// <param name="PermittedPropertyIds">Every property the user may read, from the server.</param>
    public sealed record GetDataCatalogQuery(IReadOnlyCollection<string> ViewablePages, IReadOnlyList<int> PermittedPropertyIds) : IRequest<DataCatalogDto>;

    /// <param name="PermittedPropertyIds">Every property the user may read, from the server: the choices of the Property field.</param>
    /// <param name="ScopePropertyIds">The permitted ones this query is about. Empty means no data, never every property.</param>
    public sealed record RunDataQuery(
        DataQueryRequest Request, IReadOnlyCollection<string> ViewablePages, IReadOnlyList<int> PermittedPropertyIds,
        IReadOnlyList<int> ScopePropertyIds) : IRequest<DataQueryResult>;

    /// <summary>Every row of the query as CSV, up to <see cref="DataQueryHandlers.MaxExportRows"/>, or every group up to <see cref="DataGrouping.MaxGroups"/>. Page and page size are ignored.</summary>
    /// <param name="Query">The query as it would be run: the same rights and properties apply.</param>
    public sealed record ExportDataQuery(RunDataQuery Query) : IRequest<DataQueryExport>;

    /// <param name="HasMore">The file has only the first rows; there are more.</param>
    /// <param name="Limit">The most rows a file of this query can have.</param>
    public sealed record DataQueryExport(string DataSet, string Label, string Csv, int Rows, bool HasMore, int Limit = DataQueryHandlers.MaxExportRows)
    {
        /// <summary>The kinds of private data among the columns of a file that has rows.</summary>
        public IReadOnlyList<PrivateData> Private { get; init; } = Array.Empty<PrivateData>();

        /// <summary>The response header that tells the page the file is not the whole answer. Its value is the row limit.</summary>
        public const string LimitedHeader = "X-Export-Limited";
    }

    public class DataQueryHandlers : IRequestHandler<GetDataCatalogQuery, DataCatalogDto>, IRequestHandler<RunDataQuery, DataQueryResult>,
        IRequestHandler<ExportDataQuery, DataQueryExport>
    {
        public const int MaxExportRows = 10_000;
        public const string TimeoutMessage = "This query took too long. Add a condition to narrow it.";
        public static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(10);

        // Sorts "2" before "10" and ignores case, like Rooms Master
        private static readonly Collation Collation = new("en", strength: CollationStrength.Secondary, numericOrdering: true);

        private readonly IMongoDatabase _database;

        private readonly TimeProvider _clock;

        private readonly IAdminQueryData? _adminData;

        public DataQueryHandlers(IMongoDatabase database, TimeProvider? clock = null, IAdminQueryData? adminData = null)
        {
            _database = database;
            _adminData = adminData;
            _clock = clock ?? TimeProvider.System;
        }

        public async Task<DataCatalogDto> Handle(GetDataCatalogQuery request, CancellationToken ct) =>
            DataQueryCatalog.Describe(request.ViewablePages, await HotelNames(_database, request.PermittedPropertyIds, ct), await StaffLists(_database, request.ViewablePages, ct),
                await AdminLists(_adminData, request.ViewablePages, AdminNeeds.Hotels, ct));

        public async Task<DataQueryResult> Handle(RunDataQuery query, CancellationToken ct)
        {
            var (plan, scope) = await Check(query, ct);
            var result = HasNoHotel(plan, scope) ? Result(plan, new List<Dictionary<string, object?>>(), 0) : await Guarded(plan, () => Run(plan, scope, ct));
            return plan.Period is not { } days ? result : result with
            {
                // When no day is left, the last one is before the first
                Days = new(DayText(days.From), DayText(days.Before.AddDays(-1))), AddedCondition = days.Added
            };
        }

        private static string DayText(DateTime day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>No permitted hotel means no data, except for data that is not about hotels.</summary>
        private static bool HasNoHotel(DataQueryPlan plan, List<int> scope) => scope.Count == 0 && !plan.DataSet.WholeSystem;

        public async Task<DataQueryExport> Handle(ExportDataQuery export, CancellationToken ct)
        {
            var (plan, scope) = await Check(export.Query, ct);
            return HasNoHotel(plan, scope) ? Export(plan, new List<BsonDocument>(), new Dictionary<long, string>()) : await Guarded(plan, () => Export(plan, scope, ct));
        }

        /// <summary>The checked query, and the properties it may read.</summary>
        private async Task<(DataQueryPlan Plan, List<int> Scope)> Check(RunDataQuery query, CancellationToken ct)
        {
            var dataSet = DataQueryCatalog.Find(query.Request.DataSet) is { } found && query.ViewablePages.Contains(found.Page)
                ? found : throw new InputValidationException(("dataSet", "The data set is not available."));

            if (dataSet.WholeSystem)
            {
                var lists = await AdminLists(_adminData, query.ViewablePages, dataSet.Needs | AdminNeeds.Hotels, ct);
                var own = DataQueryCatalog.ForUser(dataSet, query.ViewablePages, lists.Hotels, adminLists: lists);
                return (DataQueryValidator.Validate(query.Request, own, Now()), lists.Hotels.Keys.ToList());
            }

            // The controller already narrowed the scope; a property outside the permitted ones never gets through here either
            var scope = query.ScopePropertyIds.Where(query.PermittedPropertyIds.Contains).Distinct().ToList();

            // With no property the request is still checked, but the database is not asked for anything
            var hotels = scope.Count == 0
                ? query.PermittedPropertyIds.Distinct().ToDictionary(id => id, NameOf)
                : await HotelNames(_database, query.PermittedPropertyIds, ct);
            var staff = dataSet.Fields.Any(f => f.StaffList != null) ? await StaffLists(_database, query.ViewablePages, ct) : StaffListNames.None;
            return (DataQueryValidator.Validate(query.Request, DataQueryCatalog.ForUser(dataSet, query.ViewablePages, hotels, staff), Now()).WithReason(), scope);
        }

        private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

        /// <summary>Turns an error of the database into one that can be shown and logged.</summary>
        private static async Task<T> Guarded<T>(DataQueryPlan plan, Func<Task<T>> read)
        {
            try
            {
                return await read();
            }
            catch (MongoExecutionTimeoutException)
            {
                throw new InputValidationException(("query", TimeoutMessage));
            }
            catch (MongoException e)
            {
                // The original is left out on purpose: its text can hold the whole command, with the typed values, and gets logged
                var code = e is MongoCommandException command ? command.Code.ToString() : e.GetType().Name;
                throw new InvalidOperationException($"The data query on '{plan.DataSet.Key}' failed in the database ({code}).");
            }
        }

        private async Task<DataQueryResult> Run(DataQueryPlan plan, List<int> scope, CancellationToken ct)
        {
            var time = new QueryTime(_clock);
            plan = await DataQueryAvailability.WithRooms(_database, plan, scope, time.Left, ct);
            if (plan.Limit != null) return await RunFirst(plan, scope, time, ct);
            if (plan.Grouping != null) return await RunGroups(plan, scope, time, ct);

            var answer = (await Read(plan, DataQueryPipeline.Build(plan, scope), time, ct)).Single();   // $facet always gives one document

            var documents = answer[DataQueryPipeline.RowsKey].AsBsonArray.Select(d => d.AsBsonDocument).ToList();
            var total = answer[DataQueryPipeline.TotalKey].AsBsonArray.FirstOrDefault()?["n"].ToInt64() ?? 0;

            var names = await GuestNames(plan, documents, scope, ct);
            return Result(plan, documents.Select(d => DataQueryRows.Row(plan, d, names)).ToList(), total);
        }

        /// <summary>All groups in one answer: the page's chart needs them all.</summary>
        private async Task<DataQueryResult> RunGroups(DataQueryPlan plan, List<int> scope, QueryTime time, CancellationToken ct)
        {
            var documents = await Read(plan, DataQueryPipeline.BuildRows(plan, scope, DataGrouping.MaxGroups + 1), time, ct);
            var rows = documents.Take(DataGrouping.MaxGroups).Select(d => DataQueryRows.Row(plan, d, new Dictionary<long, string>())).ToList();
            return new(DataQueryRows.Columns(plan), rows, rows.Count, 1, DataGrouping.MaxGroups, documents.Count > DataGrouping.MaxGroups);
        }

        /// <summary>One page of the first rows, or all of the first groups.</summary>
        private async Task<DataQueryResult> RunFirst(DataQueryPlan plan, List<int> scope, QueryTime time, CancellationToken ct)
        {
            var grouped = plan.Grouping != null;
            var first = grouped ? await First(plan, scope, 0, DataGrouping.MaxGroups, time, ct) : await First(plan, scope, (plan.Page - 1L) * plan.PageSize, plan.PageSize, time, ct);
            var names = await GuestNames(plan, first.Documents, scope, ct);
            var rows = first.Documents.Select(d => DataQueryRows.Row(plan, d, names)).ToList();
            var result = grouped
                ? new DataQueryResult(DataQueryRows.Columns(plan), rows, rows.Count, 1, DataGrouping.MaxGroups, first.Total > rows.Count)
                : Result(plan, rows, first.Total);
            return result with { Matching = first.Matching, LimitedPer = first.Parts > 1 ? plan.LimitSplit!.Key : null };
        }

        /// <summary>The time that all reads of one query have together. It starts with the first read.</summary>
        private sealed class QueryTime
        {
            private readonly TimeProvider _clock;
            private long? _started;

            public QueryTime(TimeProvider clock) => _clock = clock;

            /// <summary>What the next read may take. With nothing left the user gets the usual message, never a part of the rows.</summary>
            public TimeSpan Left()
            {
                if (_started is not { } started)
                {
                    _started = _clock.GetTimestamp();
                    return MaxTime;
                }
                var left = MaxTime - _clock.GetElapsedTime(started);
                return left >= TimeSpan.FromMilliseconds(1) ? left : throw new InputValidationException(("query", TimeoutMessage));   // 0 would mean no limit
            }
        }

        /// <param name="Total">How many the limit allows, not only the documents here.</param>
        /// <param name="Matching">How many there are without the limit.</param>
        /// <param name="Parts">How many currencies (or hotels) the limit counts for one by one.</param>
        private sealed record FirstRows(List<BsonDocument> Documents, long Total, long Matching, int Parts);

        /// <summary>
        /// Reads from the rows or groups that the limit allows. All reads together have the time of one query. Where the
        /// limit counts for each currency, those stay together: by name, the blank one last.
        /// </summary>
        private async Task<FirstRows> First(DataQueryPlan plan, List<int> scope, long skip, int take, QueryTime time, CancellationToken ct)
        {
            var limit = plan.Limit!.Value;
            if (plan.LimitSplit is not { } split)
            {
                var answer = (await Read(plan, DataQueryPipeline.BuildFirst(plan, scope, skip, take), time, ct)).Single();
                var matching = answer[DataQueryPipeline.TotalKey].AsBsonArray.FirstOrDefault()?["n"].ToInt64() ?? 0;
                return new(answer[DataQueryPipeline.RowsKey].AsBsonArray.Select(d => d.AsBsonDocument).ToList(), Math.Min(limit, matching), matching, 1);
            }

            var parts = (await Read(plan, DataQueryPipeline.BuildPartCounts(plan, scope), time, ct))
                .Select(d => (Value: d["_id"], Count: d["n"].ToInt64(), Name: split.Choices.FirstOrDefault(c => c.Value == d["_id"])?.Label ?? d["_id"].ToString()!))
                .OrderBy(p => p.Value.IsBsonNull).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Value).ToList();

            var documents = new List<BsonDocument>();
            long before = 0;   // rows of the currencies before this one
            foreach (var part in parts)
            {
                var allowed = Math.Min(limit, part.Count);
                var from = Math.Max(0, skip - before);
                var count = Math.Min(allowed - from, take - documents.Count);
                before += allowed;
                if (count <= 0) continue;
                documents.AddRange(await Read(plan, DataQueryPipeline.BuildPart(plan, scope, part.Value, from, (int)count), time, ct));
            }
            return new(documents, before, parts.Sum(p => p.Count), parts.Count);
        }

        /// <summary>The most rows of a file.</summary>
        private static int ExportLimit(DataQueryPlan plan) => plan.Grouping == null ? MaxExportRows : DataGrouping.MaxGroups;

        /// <summary>Reads every row before anything is sent, so an error on the way can never leave a file that is only a part.</summary>
        private async Task<DataQueryExport> Export(DataQueryPlan plan, List<int> scope, CancellationToken ct)
        {
            var time = new QueryTime(_clock);
            plan = await DataQueryAvailability.WithRooms(_database, plan, scope, time.Left, ct);
            if (plan.Limit != null)
            {
                var first = await First(plan, scope, 0, ExportLimit(plan) + 1, time, ct);
                return Export(plan, first.Documents, await GuestNames(plan, first.Documents, scope, ct));
            }

            // One more than fits tells whether there are more
            var documents = await Read(plan, DataQueryPipeline.BuildRows(plan, scope, ExportLimit(plan) + 1), time, ct);
            return Export(plan, documents, await GuestNames(plan, documents, scope, ct));
        }

        private static DataQueryExport Export(DataQueryPlan plan, List<BsonDocument> documents, IReadOnlyDictionary<long, string> guestNames)
        {
            var limit = ExportLimit(plan);
            var rows = documents.Take(limit).ToList();
            return new(plan.DataSet.Key, plan.DataSet.Label, DataQueryCsv.Build(plan, rows, guestNames), rows.Count, documents.Count > limit, limit)
            {
                Private = rows.Count == 0 ? Array.Empty<PrivateData>() : plan.Columns.Select(c => c.Private).Where(p => p != PrivateData.None).Distinct().Order().ToList()
            };
        }

        private async Task<List<BsonDocument>> Read(DataQueryPlan plan, List<BsonDocument> pipeline, QueryTime time, CancellationToken ct)
        {
            using var cursor = await _database.GetCollection<BsonDocument>(plan.DataSet.Collection).AggregateAsync(
                PipelineDefinition<BsonDocument, BsonDocument>.Create(pipeline), new AggregateOptions { MaxTime = time.Left(), Collation = Collation }, ct);
            return await cursor.ToListAsync(ct);
        }

        private static DataQueryResult Result(DataQueryPlan plan, List<Dictionary<string, object?>> rows, long total) =>
            new(DataQueryRows.Columns(plan), rows, total, plan.Page, plan.PageSize, Matching: plan.Limit == null ? null : total);

        /// <summary>Names of the guests in these rows, only of guests that belong to the same permitted properties.</summary>
        private async Task<Dictionary<long, string>> GuestNames(DataQueryPlan plan, List<BsonDocument> documents, List<int> scope, CancellationToken ct)
        {
            var names = new Dictionary<long, string>();
            if (plan.Columns.FirstOrDefault(c => c.IsGuestName) is not { } column) return names;

            var ids = documents.Select(d => d.GetValue(column.Key, BsonNull.Value)).Where(v => v.IsNumeric).Select(v => v.ToInt64()).Distinct().ToList();
            if (ids.Count == 0) return names;

            var filter = GuestNamesFilter(ids, scope);
            using var cursor = await _database.GetCollection<BsonDocument>(MongoCollections.GuestsCollection)
                .FindAsync(filter, new FindOptions<BsonDocument> { MaxTime = MaxTime }, ct);
            foreach (var guest in await cursor.ToListAsync(ct))
                names[guest["guestId"].ToInt64()] = $"{Text(guest, "firstName", "FirstName")} {Text(guest, "lastName", "LastName")}".Trim();
            return names;
        }

        public static FilterDefinition<BsonDocument> GuestNamesFilter(IEnumerable<long> guestIds, IReadOnlyList<int> propertyIds)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.And(Guests.GuestScope.Filter(propertyIds), f.In("guestId", guestIds));
        }

        /// <summary>Names of exactly the given properties, by id.</summary>
        internal static async Task<Dictionary<int, string>> HotelNames(IMongoDatabase database, IReadOnlyList<int> propertyIds, CancellationToken ct)
        {
            var hotels = propertyIds.Distinct().ToDictionary(id => id, NameOf);
            if (hotels.Count == 0) return hotels;

            using var cursor = await database.GetCollection<BsonDocument>(MongoCollections.PropertyCollection)
                .FindAsync(Builders<BsonDocument>.Filter.In("_id", hotels.Keys), cancellationToken: ct);
            foreach (var property in await cursor.ToListAsync(ct))
                if (Text(property, "Name") is { Length: > 0 } name && hotels.ContainsKey(property["_id"].ToInt32()))
                    hotels[property["_id"].ToInt32()] = name;
            return hotels;
        }

        /// <summary>The departments and positions, also inactive ones that staff can still have. Read only for users who may use the staff data.</summary>
        internal static async Task<StaffListNames> StaffLists(IMongoDatabase database, IReadOnlyCollection<string> viewablePages, CancellationToken ct)
        {
            if (!viewablePages.Contains(DataQueryCatalog.StaffPage)) return StaffListNames.None;

            async Task<Dictionary<int, string>> Names(StaffListKind kind)
            {
                using var cursor = await database.GetCollection<BsonDocument>(StaffMaster.StaffLists.Collection(kind))
                    .FindAsync(Builders<BsonDocument>.Filter.Empty, cancellationToken: ct);
                return (await cursor.ToListAsync(ct)).Where(d => d["_id"].IsNumeric && Text(d, "name").Length > 0)
                    .ToDictionary(d => d["_id"].ToInt32(), d => Text(d, "name"));
            }
            return new(await Names(StaffListKind.Departments), await Names(StaffListKind.Positions));
        }

        /// <summary>
        /// The lists for the data of system admins. Read only for them; for everyone else there are none. An error is not
        /// caught here: without the lists nothing can be shown.
        /// </summary>
        internal static async Task<AdminLists> AdminLists(IAdminQueryData? data, IReadOnlyCollection<string> viewablePages, AdminNeeds needs, CancellationToken ct)
        {
            if (!viewablePages.Contains(DataQueryCatalog.SystemAdminsOnly)) return DataQueries.AdminLists.None;
            return await (data ?? throw new InvalidOperationException("The data of system admins cannot be read here.")).ReadAsync(needs, ct);
        }

        private static string NameOf(int propertyId) => $"Property {propertyId}";

        private static string Text(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && !v.IsBsonNull) return v.ToString() ?? "";
            return "";
        }
    }
}
