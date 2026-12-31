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
        private const string SplitKey = "_split";
        private const string PartKey = "_part";
        private const string BlankKey = "_blank";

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

        /// <summary>The first rows, or groups, of the same query, each as a document of its own: so many do not fit in one (16 MB).</summary>
        public static List<BsonDocument> BuildRows(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds, int limit)
        {
            var (stages, sort) = Matching(plan, propertyIds);
            stages.Add(new BsonDocument("$sort", sort));
            stages.Add(new BsonDocument("$limit", limit));
            return stages;
        }

        /// <summary>A part of the rows or groups that the plan's limit allows, and how many there are without it, in one document.</summary>
        public static List<BsonDocument> BuildFirst(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds, long skip, int take)
        {
            var (stages, sort) = Matching(plan, propertyIds);
            stages.Add(new BsonDocument("$facet", new BsonDocument
            {
                { RowsKey, new BsonArray
                    {
                        new BsonDocument("$sort", sort),
                        new BsonDocument("$limit", plan.Limit!.Value),
                        new BsonDocument("$skip", skip),
                        new BsonDocument("$limit", take)
                    }
                },
                { TotalKey, new BsonArray { new BsonDocument("$count", "n") } }
            }));
            return stages;
        }

        /// <summary>
        /// How many rows or groups there are for each value of the plan's LimitSplit: "_id" and "n". The first ones of
        /// each are read one after another, because $setWindowFields needs MongoDB 5.
        /// </summary>
        public static List<BsonDocument> BuildPartCounts(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds)
        {
            var (stages, _) = Matching(plan, propertyIds);
            stages.Add(Part(plan));
            stages.Add(new BsonDocument("$group", new BsonDocument { { "_id", "$" + PartKey }, { "n", new BsonDocument("$sum", 1) } }));
            return stages;
        }

        /// <summary>Some rows or groups of one value of LimitSplit, in the plan's order.</summary>
        public static List<BsonDocument> BuildPart(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds, BsonValue part, long skip, int take)
        {
            var (stages, sort) = Matching(plan, propertyIds);
            stages.Add(Part(plan));
            stages.Add(new BsonDocument("$match", new BsonDocument(PartKey, new BsonDocument("$in", new BsonArray { part }))));
            stages.Add(new BsonDocument("$sort", sort));
            stages.Add(new BsonDocument("$skip", skip));
            stages.Add(new BsonDocument("$limit", take));
            return stages;
        }

        /// <summary>As in groups: spaces around a currency make no difference, and an empty one is blank.</summary>
        private static BsonDocument Part(DataQueryPlan plan)
        {
            var split = plan.LimitSplit!;
            BsonValue value = "$" + split.Key;
            return new BsonDocument("$addFields", new BsonDocument(PartKey, split.Type == DataFieldType.Text ? DataExpressions.Trimmed(value) : value));
        }

        /// <summary>The stages that find the rows, and the order to put them in.</summary>
        private static (List<BsonDocument> Stages, BsonDocument Sort) Matching(DataQueryPlan plan, IReadOnlyCollection<int> propertyIds)
        {
            if (propertyIds.Count == 0 && !plan.DataSet.WholeSystem) throw new ArgumentException("A data query needs at least one permitted property.", nameof(propertyIds));

            var stages = new List<BsonDocument>
            {
                // First, and on the stored field: only here can the database use an index
                new("$match", Period(plan) ?? plan.DataSet.Scope(propertyIds)),
                new("$match", plan.DataSet.BaseMatch)
            };
            var fields = Used(plan);
            stages.AddRange(fields.Select(f => f.Lookup).OfType<BsonDocument>().Distinct());
            stages.Add(new BsonDocument("$project", Project(fields, propertyIds)));

            if (plan.Conditions.Count > 0)
                stages.Add(new BsonDocument("$match", new BsonDocument(plan.MatchAny ? "$or" : "$and",
                    new BsonArray(plan.Conditions.Select(c => Condition(c, plan.Today))))));

            if (plan.Grouping is { } grouping)
            {
                foreach (var many in grouping.Keys.Where(k => k.IsManyProperties)) OneRowForEach(many, stages, plan);
                return (stages, Group(stages, plan, grouping));
            }

            var sort = new BsonDocument();
            if (plan.Sort is { } by)
            {
                var key = by.Key;
                if (by.Type == DataFieldType.Choice && by.Choices.Count > 0)
                {
                    stages.Add(new BsonDocument("$addFields", new BsonDocument(SortKey, LabelOf(by))));
                    key = SortKey;
                }
                BlanksLast(stages, plan, sort, key, plan.Descending);
                sort.Add(key, plan.Descending ? -1 : 1);
                sort.Add("_id", 1);
            }
            else sort.Add("_id", -1);   // newest first

            return (stages, sort);
        }

        /// <summary>The days to read, for data that is never read without them. All conditions on that field are in it.</summary>
        private static BsonDocument? Period(DataQueryPlan plan)
        {
            if (plan.DataSet.Period is not { } rule) return null;
            var days = plan.Period ?? throw new InvalidOperationException($"The data '{plan.DataSet.Key}' cannot be read without a period.");
            return new BsonDocument(rule.StoredField, new BsonDocument { { "$gte", days.From }, { "$lt", days.Before } });
        }

        /// <summary>
        /// One row for each hotel of a person. A condition on the hotels is checked again for each of them, so that "staff
        /// of Sea View by hotel" has no group for the other hotels of the same people.
        /// </summary>
        private static void OneRowForEach(DataField many, List<BsonDocument> stages, DataQueryPlan plan)
        {
            stages.Add(new BsonDocument("$unwind", new BsonDocument { { "path", "$" + many.Key }, { "preserveNullAndEmptyArrays", true } }));
            var again = plan.MatchAny ? new() : plan.Conditions.Where(c => c.Field.Key == many.Key).Select(c => Condition(c, plan.Today)).ToList();
            if (again.Count > 0) stages.Add(new BsonDocument("$match", new BsonDocument("$and", new BsonArray(again))));
        }

        /// <summary>
        /// Puts the rows that are left into groups and gives the order of the groups. After it a document has the same
        /// keys as the columns. The field that keeps money apart is always part of the group.
        /// </summary>
        private static BsonDocument Group(List<BsonDocument> stages, DataQueryPlan plan, DataGrouping grouping)
        {
            var id = new BsonDocument(grouping.Keys.Select(f => new BsonElement(f.Key, f switch
            {
                { Period: { } period } => DataExpressions.PeriodStart("$" + f.Key, period),
                { Type: DataFieldType.Text } => DataExpressions.Trimmed("$" + f.Key),
                _ => "$" + f.Key
            })));
            var group = new BsonDocument("_id", id);
            var shape = new BsonDocument("_id", 1);
            foreach (var key in grouping.Keys) shape.Add(key.Key, "$_id." + key.Key);
            foreach (var total in grouping.Totals)
            {
                group.Add(total.Key, total.Kind switch
                {
                    DataTotalKind.Count => new BsonDocument("$sum", 1),
                    DataTotalKind.Sum => new BsonDocument("$sum", "$" + total.Field!.Key),
                    DataTotalKind.Average => new BsonDocument("$avg", "$" + total.Field!.Key),
                    DataTotalKind.Minimum => new BsonDocument("$min", "$" + total.Field!.Key),
                    DataTotalKind.Maximum => new BsonDocument("$max", "$" + total.Field!.Key),
                    _ => throw new InvalidOperationException($"Total '{total.Kind}' is in the catalog but not in the pipeline builder.")
                });
                // Rounded here, so the table, the chart, the file and the order all use the same amount
                shape.Add(total.Key, new BsonDocument("$round", new BsonArray { "$" + total.Key, 2 }));
            }
            stages.Add(new BsonDocument("$group", group));
            stages.Add(new BsonDocument("$project", shape));

            var (by, descending) = plan.Sort is { } chosen ? (chosen, plan.Descending) : grouping.DefaultSort;
            var sort = new BsonDocument();
            // 10,000 INR is not more than 500 EUR: amounts are only compared within one currency (or hotel)
            if (by.Type == DataFieldType.Currency) sort.Add(SortKeyOf(grouping.Split!, SplitKey), 1);
            var sortKey = SortKeyOf(by, SortKey);
            BlanksLast(stages, plan, sort, sortKey, descending);
            sort.Add(sortKey, descending ? -1 : 1);
            sort.Add("_id", 1);
            return sort;

            string SortKeyOf(DataField field, string labelKey)
            {
                if (field.Type != DataFieldType.Choice || field.Choices.Count == 0) return field.Key;
                stages.Add(new BsonDocument("$addFields", new BsonDocument(labelKey, LabelOf(field))));
                return labelKey;
            }
        }

        /// <summary>"The 3 lowest" are not three without a value, which the database puts first. Only with a limit: a full list keeps its order.</summary>
        private static void BlanksLast(List<BsonDocument> stages, DataQueryPlan plan, BsonDocument sort, string key, bool descending)
        {
            if (plan.Limit == null || descending) return;
            stages.Add(new BsonDocument("$addFields", new BsonDocument(BlankKey, new BsonDocument("$in", new BsonArray
            {
                new BsonDocument("$ifNull", new BsonArray { "$" + key, BsonNull.Value }), new BsonArray { BsonNull.Value, "" }
            }))));
            sort.Add(BlankKey, 1);
        }

        /// <summary>Only these fields, under their catalog keys. Of a list of hotels only those of the query are left.</summary>
        private static BsonDocument Project(List<DataField> fields, IReadOnlyCollection<int> propertyIds)
        {
            var project = new BsonDocument("_id", 1);
            foreach (var field in fields)
                project.Add(field.Key, field.IsManyProperties ? DataExpressions.Only(field.Expression, propertyIds) : field.Expression);
            return project;
        }

        /// <summary>The fields the query uses.</summary>
        private static List<DataField> Used(DataQueryPlan plan)
        {
            var used = plan.Conditions.Select(c => c.Field);
            if (plan.Grouping is { } grouping)
                used = grouping.Keys.Concat(grouping.Totals.Select(t => t.Field).OfType<DataField>()).Concat(used);
            else
            {
                used = plan.Columns.Concat(used);
                if (plan.Sort != null) used = used.Append(plan.Sort);
                if (plan.RowCurrency != null) used = used.Append(plan.RowCurrency);
                if (plan.LimitSplit != null) used = used.Append(plan.LimitSplit);
            }
            return used.DistinctBy(f => f.Key).ToList();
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
                    if (condition.Comparison is "isEmpty") return Op("$eq", BsonNull.Value);
                    if (condition.Comparison is "isNotEmpty") return Op("$ne", BsonNull.Value);
                    var (first, before) = DaysOf(condition, today);
                    var range = new BsonDocument();
                    if (first != null) range.Add("$gte", first.Value);
                    if (before != null) range.Add("$lt", before.Value);
                    return Is(range);

                case DataFieldType.Choice:
                    return condition.Comparison switch
                    {
                        "isAnyOf" => Op("$in", new BsonArray(values)),
                        "isNoneOf" => Op("$nin", new BsonArray(values)),
                        _ => throw Unsupported(condition)
                    };

                case DataFieldType.Availability:
                    // The ids of rooms of the permitted hotels only, worked out before. Without them it must never run
                    return Op("$in", new BsonArray(condition.RoomIds ?? throw new InvalidOperationException("The free rooms were not worked out.")));

                default:
                    return condition.Comparison switch
                    {
                        "isYes" => Op("$eq", true),
                        "isNo" => Op("$ne", true),
                        _ => throw Unsupported(condition)
                    };
            }
        }

        /// <summary>The days of a comparison with a date: from the first one to the one after the last. Null: no limit on that side.</summary>
        internal static (DateTime? From, DateTime? Before) DaysOf(PlannedCondition condition, DateTime today)
        {
            var values = condition.Values;
            DateTime Day(int index) => values[index].ToUniversalTime();
            (DateTime?, DateTime?) Days(DateTime first, DateTime last) => (first, last.AddDays(1));
            var month = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            return condition.Comparison switch
            {
                "on" => Days(Day(0), Day(0)),
                "before" => (null, Day(0)),
                "after" => (Day(0).AddDays(1), null),
                "between" => Days(Day(0), Day(1)),
                "today" => Days(today, today),
                "thisMonth" => Days(month, month.AddMonths(1).AddDays(-1)),
                // Both count today as one of the N days
                "lastDays" => Days(today.AddDays(1 - values[0].AsInt32), today),
                "nextDays" => Days(today, today.AddDays(values[0].AsInt32 - 1)),
                "isNotEmpty" => (null, null),
                _ => throw Unsupported(condition)
            };
        }

        /// <summary>Typed text is searched for as it is, never as a pattern; upper and lower case are the same.</summary>
        private static BsonRegularExpression Pattern(string before, BsonValue typed, string after) =>
            new(before + Regex.Escape(typed.AsString) + after, "i");

        private static InvalidOperationException Unsupported(PlannedCondition condition) =>
            new($"Comparison '{condition.Comparison}' is in the catalog but not in the pipeline builder.");
    }
}
