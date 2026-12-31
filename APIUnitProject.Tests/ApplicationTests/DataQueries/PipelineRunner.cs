using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>
    /// Runs the stages the Query Builder makes for groups over documents in memory, so the amounts can be checked
    /// without a database. Not a full MongoDB: a stage or operator it does not know throws.
    /// </summary>
    internal static class PipelineRunner
    {
        /// <param name="collections">Where a $lookup finds its documents.</param>
        public static List<BsonDocument> Run(IEnumerable<BsonDocument> pipeline, IEnumerable<BsonDocument> documents, Func<string, IEnumerable<BsonDocument>>? collections = null)
        {
            foreach (var stage in pipeline)
            {
                var (name, arg) = (stage.GetElement(0).Name, stage.GetElement(0).Value);
                documents = (name switch
                {
                    "$match" => documents.Where(d => Matches(arg.AsBsonDocument, d)),
                    "$project" => documents.Select(d => new BsonDocument(arg.AsBsonDocument
                        .Select(f => (f.Name, Value: f.Name == "_id" ? d.GetValue("_id", BsonNull.Value) : ExpressionEvaluator.Eval(f.Value, d)))
                        .Where(f => f.Value != null).Select(f => new BsonElement(f.Name, f.Value)))),
                    "$addFields" => documents.Select(d => new BsonDocument(d).AddRange(arg.AsBsonDocument.Select(f => new BsonElement(f.Name, ExpressionEvaluator.Eval(f.Value, d) ?? BsonNull.Value)))),
                    "$group" when arg["_id"].IsString => documents.GroupBy(d => ExpressionEvaluator.Eval(arg["_id"], d) ?? BsonNull.Value)
                        .Select(g => new BsonDocument { { "_id", g.Key }, { "n", Total(arg["n"].AsBsonDocument, g.ToList()) } }),
                    "$group" => documents.GroupBy(d => new BsonDocument(arg["_id"].AsBsonDocument.Select(f => new BsonElement(f.Name, ExpressionEvaluator.Eval(f.Value, d) ?? BsonNull.Value))))
                        .Select(g => new BsonDocument(arg.AsBsonDocument.Select(f => f.Name == "_id" ? new BsonElement("_id", g.Key) : new BsonElement(f.Name, Total(f.Value.AsBsonDocument, g.ToList()))))),
                    "$sort" => Sorted(documents, arg.AsBsonDocument),
                    "$limit" => documents.Take(arg.ToInt32()),
                    "$skip" => documents.Skip(arg.ToInt32()),
                    "$count" => documents.Any() ? new[] { new BsonDocument(arg.AsString, documents.Count()) } : Array.Empty<BsonDocument>(),
                    "$facet" => new[] { new BsonDocument(arg.AsBsonDocument.Select(f => new BsonElement(f.Name, new BsonArray(Run(f.Value.AsBsonArray.Select(s => s.AsBsonDocument), documents, collections))))) },
                    // The variables of "let" are found as fields named "$name", which is what "$$name" asks for
                    "$lookup" => documents.Select(d =>
                    {
                        var variables = arg["let"].AsBsonDocument.Select(v => new BsonElement("$" + v.Name, ExpressionEvaluator.Eval(v.Value, d) ?? BsonNull.Value)).ToList();
                        var from = collections!(arg["from"].AsString).Select(x => new BsonDocument(x).AddRange(variables));
                        return new BsonDocument(d).Set(arg["as"].AsString, new BsonArray(Run(arg["pipeline"].AsBsonArray.Select(s => s.AsBsonDocument), from, collections)));
                    }),
                    "$unwind" when arg["preserveNullAndEmptyArrays"].AsBoolean => documents.SelectMany(d =>
                    {
                        var name = arg["path"].AsString[1..];
                        return d.GetValue(name, BsonNull.Value) is not BsonArray list ? new[] { d }
                            : list.Count == 0 ? new[] { new BsonDocument(d.Where(e => e.Name != name)) } : list.Select(v => new BsonDocument(d).Set(name, v));
                    }),
                    _ => throw new NotSupportedException(name)
                }).ToList();
            }
            return documents.ToList();
        }

        /// <summary>A database whose bookings and rooms are these documents, with hotels 5 and 7.</summary>
        public static IMongoDatabase Database(params BsonDocument[] documents) => Database(null, documents);

        /// <param name="asked">Gets the pipeline and the options of every read.</param>
        public static IMongoDatabase Database(Action<List<BsonDocument>, AggregateOptions>? asked, params BsonDocument[] documents)
        {
            var data = new Mock<IMongoCollection<BsonDocument>>();
            data.Setup(c => c.AggregateAsync(It.IsAny<PipelineDefinition<BsonDocument, BsonDocument>>(), It.IsAny<AggregateOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((PipelineDefinition<BsonDocument, BsonDocument> p, AggregateOptions options, CancellationToken _) =>
                {
                    var registry = MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry;
                    var stages = p.Render(registry.GetSerializer<BsonDocument>(), registry).Documents.ToList();
                    asked?.Invoke(stages, options);
                    return Cursor(Run(stages, documents));
                });
            var hotels = new Mock<IMongoCollection<BsonDocument>>();
            hotels.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => Cursor(new() { new() { { "_id", 5 }, { "Name", "Sea View" } }, new() { { "_id", 7 }, { "Name", "Alpine Lodge" } } }));

            var database = new Mock<IMongoDatabase>();
            database.Setup(d => d.GetCollection<BsonDocument>(It.IsAny<string>(), null)).Returns(data.Object);
            database.Setup(d => d.GetCollection<BsonDocument>(MongoCollections.PropertyCollection, null)).Returns(hotels.Object);
            return database.Object;
        }

        /// <summary>A database with these collections, by name. Any other name fails the test. Filters and pipelines are really applied.</summary>
        /// <param name="asked">Gets the collection and the pipeline of every aggregation.</param>
        /// <param name="found">Gets the collection, the filter and the options of every find.</param>
        public static IMongoDatabase DatabaseOf(Dictionary<string, BsonDocument[]> collections, Action<string, List<BsonDocument>>? asked = null,
            Action<string, BsonDocument, FindOptions<BsonDocument, BsonDocument>>? found = null)
        {
            var registry = MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry;
            var database = new Mock<IMongoDatabase>(MockBehavior.Strict);
            foreach (var (name, documents) in collections)
            {
                var data = new Mock<IMongoCollection<BsonDocument>>();
                data.Setup(c => c.AggregateAsync(It.IsAny<PipelineDefinition<BsonDocument, BsonDocument>>(), It.IsAny<AggregateOptions>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync((PipelineDefinition<BsonDocument, BsonDocument> p, AggregateOptions _, CancellationToken _) =>
                    {
                        var stages = p.Render(registry.GetSerializer<BsonDocument>(), registry).Documents.ToList();
                        asked?.Invoke(name, stages);
                        return Cursor(Run(stages, documents, from => collections[from]));
                    });
                data.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync((FilterDefinition<BsonDocument> f, FindOptions<BsonDocument, BsonDocument> options, CancellationToken _) =>
                    {
                        var filter = f.Render(registry.GetSerializer<BsonDocument>(), registry);
                        found?.Invoke(name, filter, options);
                        return Cursor(documents.Where(d => Matches(filter, d)).ToList());
                    });
                database.Setup(d => d.GetCollection<BsonDocument>(name, null)).Returns(data.Object);
            }
            return database.Object;
        }

        private static IAsyncCursor<BsonDocument> Cursor(List<BsonDocument> documents)
        {
            var read = false;
            var cursor = new Mock<IAsyncCursor<BsonDocument>>();
            cursor.Setup(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => !read && (read = true));
            cursor.Setup(c => c.Current).Returns(documents);
            return cursor.Object;
        }

        private static BsonValue Total(BsonDocument accumulator, List<BsonDocument> rows)
        {
            var (name, of) = (accumulator.GetElement(0).Name, accumulator.GetElement(0).Value);
            var numbers = rows.Select(r => ExpressionEvaluator.Eval(of, r)).Where(v => v is { IsNumeric: true }).Select(v => v!.ToDouble()).ToList();
            if (name == "$sum") return numbers.Sum();
            if (numbers.Count == 0) return BsonNull.Value;
            return name switch { "$avg" => numbers.Average(), "$min" => numbers.Min(), "$max" => numbers.Max(), _ => throw new NotSupportedException(name) };
        }

        private static IEnumerable<BsonDocument> Sorted(IEnumerable<BsonDocument> documents, BsonDocument by)
        {
            IOrderedEnumerable<BsonDocument> sorted = documents.OrderBy(_ => 0);
            foreach (var key in by)
                sorted = key.Value.AsInt32 > 0 ? sorted.ThenBy(d => d.GetValue(key.Name, BsonNull.Value)) : sorted.ThenByDescending(d => d.GetValue(key.Name, BsonNull.Value));
            return sorted;
        }

        private static bool Matches(BsonDocument match, BsonDocument d) => match.All(e =>
        {
            if (e.Name == "$and") return e.Value.AsBsonArray.All(x => Matches(x.AsBsonDocument, d));
            if (e.Name == "$or") return e.Value.AsBsonArray.Any(x => Matches(x.AsBsonDocument, d));
            if (e.Name == "$expr") return ExpressionEvaluator.Eval(e.Value, d) is { IsBoolean: true, AsBoolean: true };
            var value = d.GetValue(e.Name, BsonNull.Value);
            // As in MongoDB, a list matches when one of its values does
            var values = value is BsonArray list ? list.ToList() : new List<BsonValue> { value };
            if (e.Value is BsonRegularExpression pattern) return values.Any(v => v.IsString && pattern.ToRegex().IsMatch(v.AsString));
            if (e.Value is not BsonDocument tests) return values.Any(v => v.CompareTo(e.Value) == 0);
            return tests.All(test => test.Name switch
            {
                "$in" => test.Value.AsBsonArray.Any(x => values.Any(v => x.CompareTo(v) == 0)),
                "$nin" => test.Value.AsBsonArray.All(x => values.All(v => x.CompareTo(v) != 0)),
                "$exists" => d.Contains(e.Name) == test.Value.AsBoolean,
                "$eq" => values.Any(v => v.CompareTo(test.Value) == 0),
                "$ne" => test.Value.CompareTo(value) != 0,
                "$gte" => !value.IsBsonNull && value.CompareTo(test.Value) >= 0,
                "$lt" => !value.IsBsonNull && value.CompareTo(test.Value) < 0,
                "$gt" => !value.IsBsonNull && value.CompareTo(test.Value) > 0,
                _ => throw new NotSupportedException(test.Name)
            });
        });
    }
}
