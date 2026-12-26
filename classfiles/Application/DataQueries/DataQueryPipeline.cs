using System.Text.RegularExpressions;
using MongoDB.Bson;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>
    /// Builds the pipeline of a checked query. The first stage is always the property scope. The user's conditions are
    /// in a later $match of their own, so "match any" can only choose among documents the scope let through.
    /// </summary>
    public static class DataQueryPipeline
    {
        public const string RowsKey = "rows";
        public const string TotalKey = "total";
        private const string SortKey = "_sort";

        /// <summary>One page of rows and the total, in one document.</summary>
        /// <param name="propertyIds">The permitted properties. Must not be empty: with none, the database is not asked at all.</param>
        public static List<BsonDocument> Build(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds)
        {
            var (stages, sort) = Matching(plan, propertyIds);
            stages.Add(new BsonDocument("$facet", new BsonDocument
            {
                { RowsKey, new BsonArray
                    {
                        new BsonDocument("$sort", sort),
                        new BsonDocument("$skip", (plan.Page - 1L) * plan.PageSize),
                        new BsonDocument("$limit", plan.PageSize)
                    }
                },
                { TotalKey, new BsonArray { new BsonDocument("$count", "n") } }
            }));
            return stages;
        }

        /// <summary>The first rows of the same query, each as a document of its own: so many do not fit in one (16 MB).</summary>
        public static List<BsonDocument> BuildRows(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds, int limit)
        {
            var (stages, sort) = Matching(plan, propertyIds);
            stages.Add(new BsonDocument("$sort", sort));
            stages.Add(new BsonDocument("$limit", limit));
            return stages;
        }

        /// <summary>The stages that find the rows, and the order to put them in.</summary>
        private static (List<BsonDocument> Stages, BsonDocument Sort) Matching(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds)
        {
            if (propertyIds.Count == 0) throw new ArgumentException("A data query needs at least one permitted property.", nameof(propertyIds));

            var stages = new List<BsonDocument>
            {
                new("$match", new BsonDocument(plan.DataSet.PropertyIdField, new BsonDocument("$in", new BsonArray(propertyIds)))),
                new("$match", plan.DataSet.BaseMatch),
                new("$project", Fields(plan))
            };

            if (plan.Conditions.Count > 0)
                stages.Add(new BsonDocument("$match", new BsonDocument(plan.MatchAny ? "$or" : "$and",
                    new BsonArray(plan.Conditions.Select(c => Condition(c, plan.Today))))));

            var sort = new BsonDocument();
            if (plan.Sort is { } by)
            {
                var key = by.Key;
                if (by.Type == DataFieldType.Choice && by.Choices.Count > 0)
                {
                    stages.Add(new BsonDocument("$addFields", new BsonDocument(SortKey, LabelOf(by))));
                    key = SortKey;
                }
                sort.Add(key, plan.Descending ? -1 : 1);
                sort.Add("_id", 1);
            }
            else sort.Add("_id", -1);   // newest first

            return (stages, sort);
        }

        /// <summary>Only the fields the query uses, under their catalog keys.</summary>
        private static BsonDocument Fields(DataQueryPlan plan)
        {
            var project = new BsonDocument("_id", 1);
            var used = plan.Columns.Concat(plan.Conditions.Select(c => c.Field));
            if (plan.Sort != null) used = used.Append(plan.Sort);
            if (plan.RowCurrency != null) used = used.Append(plan.RowCurrency);
            foreach (var field in used.DistinctBy(f => f.Key)) project.Add(field.Key, field.Expression);
            return project;
        }

        /// <summary>Choices sort by what the user reads. $literal: a hotel's name may start with "$".</summary>
        private static BsonDocument LabelOf(DataField field) => new("$switch", new BsonDocument
        {
            { "branches", new BsonArray(field.Choices.Select(c => new BsonDocument
                {
                    { "case", new BsonDocument("$eq", new BsonArray { "$" + field.Key, c.Value }) },
                    { "then", new BsonDocument("$literal", c.Label) }
                }))
            },
            { "default", "$" + field.Key }
        });

        private static BsonDocument Condition(PlannedCondition condition, DateTime today)
        {
            var values = condition.Values;
            BsonDocument Is(BsonValue test) => new(condition.Field.Key, test);
            BsonDocument Op(string name, BsonValue value) => Is(new BsonDocument(name, value));
            BsonDocument Days(DateTime first, DateTime last) =>
                Is(new BsonDocument { { "$gte", first }, { "$lt", last.AddDays(1) } });
            DateTime Day(int index) => values[index].ToUniversalTime();

            switch (condition.Field.Type)
            {
                case DataFieldType.Text:
                    var blank = new BsonArray { BsonNull.Value, "" };
                    return condition.Comparison switch
                    {
                        "is" => Is(Pattern("^", values[0], "\\z")),
                        "isNot" => Op("$not", Pattern("^", values[0], "\\z")),
                        "contains" => Is(Pattern("", values[0], "")),
                        "startsWith" => Is(Pattern("^", values[0], "")),
                        "isEmpty" => Op("$in", blank),
                        "isNotEmpty" => Op("$nin", blank),
                        _ => throw Unsupported(condition)
                    };

                case DataFieldType.Number or DataFieldType.Currency:
                    return condition.Comparison switch
                    {
                        "eq" or "ne" or "gt" or "gte" or "lt" or "lte" => Op("$" + condition.Comparison, values[0]),
                        "between" => Is(new BsonDocument { { "$gte", values[0] }, { "$lte", values[1] } }),
                        _ => throw Unsupported(condition)
                    };

                case DataFieldType.Date:
                    var month = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                    return condition.Comparison switch
                    {
                        "on" => Days(Day(0), Day(0)),
                        "before" => Op("$lt", Day(0)),
                        "after" => Op("$gte", Day(0).AddDays(1)),
                        "between" => Days(Day(0), Day(1)),
                        "today" => Days(today, today),
                        "thisMonth" => Days(month, month.AddMonths(1).AddDays(-1)),
                        // Both count today as one of the N days
                        "lastDays" => Days(today.AddDays(1 - values[0].AsInt32), today),
                        "nextDays" => Days(today, today.AddDays(values[0].AsInt32 - 1)),
                        "isEmpty" => Op("$eq", BsonNull.Value),
                        "isNotEmpty" => Op("$ne", BsonNull.Value),
                        _ => throw Unsupported(condition)
                    };

                case DataFieldType.Choice:
                    return condition.Comparison switch
                    {
                        "isAnyOf" => Op("$in", new BsonArray(values)),
                        "isNoneOf" => Op("$nin", new BsonArray(values)),
                        _ => throw Unsupported(condition)
                    };

                default:
                    return condition.Comparison switch
                    {
                        "isYes" => Op("$eq", true),
                        "isNo" => Op("$ne", true),
                        _ => throw Unsupported(condition)
                    };
            }
        }

        /// <summary>Typed text is searched for as it is, never as a pattern; upper and lower case are the same.</summary>
        private static BsonRegularExpression Pattern(string before, BsonValue typed, string after) =>
            new(before + Regex.Escape(typed.AsString) + after, "i");

        private static InvalidOperationException Unsupported(PlannedCondition condition) =>
            new($"Comparison '{condition.Comparison}' is in the catalog but not in the pipeline builder.");
    }
}
