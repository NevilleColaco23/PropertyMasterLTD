using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Dashboard.Queries
{
    /// <summary>
    /// Universal widget data query. A widget's check is not coded per widget: its WidgetLibrary document carries a
    /// "DataSource" definition (written in the widget's seed script) and this one handler runs it.
    ///
    /// DataSource = {
    ///   Collection:   "Bookings",
    ///   Match:        { ...mongo filter... },                  // which documents count
    ///   Sort:         { checkInDate: 1 },
    ///   ItemPipeline: [ { $lookup: ... }, { $project: ... } ]  // shapes each returned row (runs after the limit)
    /// }
    ///
    /// Tokens usable as string values anywhere in Match / ItemPipeline:
    ///   "@today"        -> today's date (UTC midnight)
    ///   "@propertyIds"  -> the selected property ids; a condition using it is dropped when none are selected
    /// </summary>
    public class GetWidgetDataQuery : IRequest<WidgetDataResponse?>
    {
        public string WidgetId { get; set; } = string.Empty;
        public int Limit { get; set; } = 10;
        public List<int> PropertyIds { get; set; } = new List<int>();
    }

    public class WidgetDataResponse
    {
        /// <summary>Every document matching the widget's check, not just the rows returned (the list is capped by Limit).</summary>
        public int Total { get; set; }
        public List<Dictionary<string, object?>> Items { get; set; } = new List<Dictionary<string, object?>>();

        /// <summary>The widget's name and icon from the library, so a generic widget can draw its header.</summary>
        public string Name { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;

        /// <summary>
        /// The library entry's optional "Display" block: how the generic data-list widget draws each row (see
        /// Seed-WidgetLibrary.js). Null for widgets that draw their rows themselves.
        /// </summary>
        public Dictionary<string, object?>? Display { get; set; }
    }

    public class GetWidgetDataQueryHandler : IRequestHandler<GetWidgetDataQuery, WidgetDataResponse?>
    {
        private const string TodayToken = "@today";
        private const string PropertyIdsToken = "@propertyIds";

        // Definitions come from the database, so keep them read-only: no writing stages, no server-side JavaScript.
        private static readonly HashSet<string> ForbiddenKeys = new(StringComparer.Ordinal)
        {
            "$out", "$merge", "$function", "$accumulator", "$where"
        };

        private readonly IMongoDatabase _database;

        public GetWidgetDataQueryHandler(IMongoDatabase database) => _database = database;

        public async Task<WidgetDataResponse?> Handle(GetWidgetDataQuery request, CancellationToken cancellationToken)
        {
            var library = _database.GetCollection<BsonDocument>(MongoCollections.WidgetLibraryCollection);
            var widget = await library.Find(Builders<BsonDocument>.Filter.And(
                    Builders<BsonDocument>.Filter.Eq("WidgetId", request.WidgetId),
                    Builders<BsonDocument>.Filter.Ne("IsActive", false)))
                .FirstOrDefaultAsync(cancellationToken);

            if (widget == null || !widget.TryGetValue("DataSource", out var ds) || !ds.IsBsonDocument)
                return null;   // unknown widget, or one with no data definition

            var def = ds.AsBsonDocument;
            var collectionName = def.GetValue("Collection", BsonNull.Value);
            if (!collectionName.IsString || string.IsNullOrWhiteSpace(collectionName.AsString))
                throw new InvalidOperationException($"Widget '{request.WidgetId}' has no DataSource.Collection");

            EnsureReadOnly(def);

            var ctx = new TokenContext(DateTime.UtcNow.Date, request.PropertyIds ?? new List<int>());
            var limit = Math.Clamp(request.Limit, 1, 100);

            var itemStages = new BsonArray { new BsonDocument("$limit", limit) };
            if (def.TryGetValue("ItemPipeline", out var itemPipeline) && itemPipeline.IsBsonArray)
            {
                foreach (var stage in itemPipeline.AsBsonArray)
                    itemStages.Add(Resolve(stage, ctx) ?? new BsonDocument());
            }

            var pipeline = new List<BsonDocument>();
            if (def.TryGetValue("Match", out var match) && match.IsBsonDocument)
            {
                var resolvedMatch = Resolve(match, ctx) as BsonDocument;
                if (resolvedMatch != null && resolvedMatch.ElementCount > 0)
                    pipeline.Add(new BsonDocument("$match", resolvedMatch));
            }
            if (def.TryGetValue("Sort", out var sort) && sort.IsBsonDocument && sort.AsBsonDocument.ElementCount > 0)
                pipeline.Add(new BsonDocument("$sort", sort.AsBsonDocument));

            pipeline.Add(new BsonDocument("$facet", new BsonDocument
            {
                { "items", itemStages },
                { "total", new BsonArray { new BsonDocument("$count", "count") } }
            }));

            var result = await _database.GetCollection<BsonDocument>(collectionName.AsString)
                .Aggregate<BsonDocument>(pipeline)
                .FirstOrDefaultAsync(cancellationToken);

            var response = new WidgetDataResponse
            {
                Name = widget.GetValue("Name", "").IsString ? widget["Name"].AsString : string.Empty,
                Icon = widget.GetValue("Icon", "").IsString ? widget["Icon"].AsString : string.Empty,
                Display = widget.TryGetValue("Display", out var display) && display.IsBsonDocument
                    ? (Dictionary<string, object?>)ToPlain(display)!
                    : null
            };
            if (result == null) return response;

            var total = result["total"].AsBsonArray;
            response.Total = total.Count > 0 ? total[0]["count"].ToInt32() : 0;
            foreach (var item in result["items"].AsBsonArray)
                response.Items.Add((Dictionary<string, object?>)ToPlain(item)!);

            return response;
        }

        private sealed record TokenContext(DateTime Today, List<int> PropertyIds);

        /// <summary>Copy of the value with tokens replaced; conditions that need property ids are dropped when there are none.</summary>
        private static BsonValue? Resolve(BsonValue value, TokenContext ctx)
        {
            switch (value.BsonType)
            {
                case BsonType.String:
                    if (value.AsString == TodayToken) return new BsonDateTime(ctx.Today);
                    if (value.AsString == PropertyIdsToken) return new BsonArray(ctx.PropertyIds.Select(i => new BsonInt32(i)));
                    return value;

                case BsonType.Document:
                    var doc = new BsonDocument();
                    foreach (var el in value.AsBsonDocument)
                    {
                        if (ctx.PropertyIds.Count == 0 && ContainsToken(el.Value, PropertyIdsToken)) continue;
                        doc.Add(el.Name, Resolve(el.Value, ctx));
                    }
                    return doc;

                case BsonType.Array:
                    return new BsonArray(value.AsBsonArray.Select(v => Resolve(v, ctx)));

                default:
                    return value;
            }
        }

        private static bool ContainsToken(BsonValue value, string token) => value.BsonType switch
        {
            BsonType.String => value.AsString == token,
            BsonType.Document => value.AsBsonDocument.Any(e => ContainsToken(e.Value, token)),
            BsonType.Array => value.AsBsonArray.Any(v => ContainsToken(v, token)),
            _ => false
        };

        private static void EnsureReadOnly(BsonValue value)
        {
            if (value.IsBsonDocument)
            {
                foreach (var el in value.AsBsonDocument)
                {
                    if (ForbiddenKeys.Contains(el.Name))
                        throw new InvalidOperationException($"Widget DataSource may not use '{el.Name}'");
                    EnsureReadOnly(el.Value);
                }
            }
            else if (value.IsBsonArray)
            {
                foreach (var v in value.AsBsonArray) EnsureReadOnly(v);
            }
        }

        /// <summary>BSON to plain values so the API serialises dates as ISO strings and ids as text.</summary>
        private static object? ToPlain(BsonValue value) => value.BsonType switch
        {
            BsonType.Document => value.AsBsonDocument.ToDictionary(e => e.Name, e => ToPlain(e.Value)),
            BsonType.Array => value.AsBsonArray.Select(ToPlain).ToList(),
            BsonType.DateTime => value.ToUniversalTime(),
            BsonType.ObjectId => value.AsObjectId.ToString(),
            BsonType.Null => null,
            BsonType.Int32 => value.AsInt32,
            BsonType.Int64 => value.AsInt64,
            BsonType.Double => value.AsDouble,
            BsonType.Decimal128 => (double)value.AsDecimal128,
            BsonType.Boolean => value.AsBoolean,
            BsonType.String => value.AsString,
            _ => value.ToString()
        };
    }
}
