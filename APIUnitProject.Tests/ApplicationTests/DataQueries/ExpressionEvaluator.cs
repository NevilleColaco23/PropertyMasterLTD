using MongoDB.Bson;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>
    /// Works out the few MongoDB expressions the Query Builder's fields use, so their rules can be compared with
    /// ReportBooking without a database. Not a full MongoDB: an operator it does not know throws. null = missing.
    /// </summary>
    internal static class ExpressionEvaluator
    {
        public static BsonValue? Eval(BsonValue e, BsonDocument doc)
        {
            if (e.IsString && e.AsString.StartsWith('$')) return Path(e.AsString[1..], doc);
            if (e.IsBsonArray) return new BsonArray(e.AsBsonArray.Select(x => Eval(x, doc) ?? BsonNull.Value));
            if (e is not BsonDocument op) return e;

            var (name, arg) = (op.GetElement(0).Name, op.GetElement(0).Value);
            BsonValue? Arg(int i) => Eval(arg.AsBsonArray[i], doc);
            BsonValue? One() => Eval(arg, doc);
            switch (name)
            {
                case "$cond": return Truthy(Arg(0)) ? Arg(1) : Arg(2);
                case "$ifNull": return Arg(0) is { IsBsonNull: false } first ? first : Arg(1);
                case "$and": return arg.AsBsonArray.All(x => Truthy(Eval(x, doc)));
                case "$or": return arg.AsBsonArray.Any(x => Truthy(Eval(x, doc)));
                case "$not": return !Truthy(One());
                // As in MongoDB, a missing or blank value comes before every other one
                case "$gt": return Order(Arg(0), Arg(1)) > 0;
                case "$gte": return Order(Arg(0), Arg(1)) >= 0;
                case "$lte": return Order(Arg(0), Arg(1)) <= 0;
                case "$indexOfArray": return ((BsonArray)Arg(0)!).ToList().FindIndex(x => Same(x, Arg(1)));
                case "$arrayElemAt": return ((BsonArray)Arg(0)!)[Arg(1)!.ToInt32()];
                // "$$entry" asks for a field named "$entry"
                case "$filter": return new BsonArray(((BsonArray)Eval(arg["input"], doc)!).Where(x => Truthy(Eval(arg["cond"], new BsonDocument(doc).Set("$" + arg["as"].AsString, x)))));
                case "$map": return new BsonArray(((BsonArray)Eval(arg["input"], doc)!).Select(x => Eval(arg["in"], new BsonDocument(doc).Set("$" + arg["as"].AsString, x)) ?? BsonNull.Value));
                case "$eq": return Same(Arg(0), Arg(1));
                case "$ne": return !Same(Arg(0), Arg(1));
                case "$in": return ((BsonArray)Arg(1)!).Any(x => Same(Arg(0), x));
                case "$type": return One() switch { null => "missing", { IsValidDateTime: true } => "date", { IsBsonNull: true } => "null", { IsBoolean: true } => "bool", var v => v.BsonType.ToString() };
                case "$isNumber": return One() is { IsNumeric: true };
                case "$toDouble": return One()!.ToDouble();
                case "$toLower": return One() is { IsBsonNull: false } l ? l.AsString.ToLowerInvariant() : "";
                case "$trim": return Eval(arg["input"], doc) is { IsBsonNull: false } t ? t.AsString.Trim() : BsonNull.Value;
                case "$floor": return Math.Floor(One()!.ToDouble());
                case "$add": return Arg(0)! is { IsValidDateTime: true } date ? new BsonDateTime(date.AsBsonDateTime.MillisecondsSinceEpoch + Arg(1)!.ToInt64()) : Arg(0)!.ToDouble() + Arg(1)!.ToDouble();
                case "$multiply": return Arg(0)!.ToDouble() * Arg(1)!.ToDouble();
                case "$year": return One()!.ToUniversalTime().Year;
                case "$month": return One()!.ToUniversalTime().Month;
                case "$dateFromParts": return new DateTime(Eval(arg["year"], doc)!.ToInt32(), Eval(arg["month"], doc)!.ToInt32(), 1, 0, 0, 0, DateTimeKind.Utc);
                case "$literal": return arg;
                case "$isArray": return One() is BsonArray;
                case "$size": return ((BsonArray)One()!).Count;
                case "$concat": return arg.AsBsonArray.Any(x => Eval(x, doc) is null or { IsBsonNull: true }) ? BsonNull.Value : string.Concat(arg.AsBsonArray.Select(x => Eval(x, doc)!.AsString));
                case "$setIntersection": return new BsonArray(((BsonArray)Arg(0)!).Where(x => ((BsonArray)Arg(1)!).Any(y => Same(x, y))).Distinct());
                case "$reduce":
                    var result = Eval(arg["initialValue"], doc);
                    foreach (var item in (BsonArray)Eval(arg["input"], doc)!)
                        // "$$this" asks for a field named "$this"
                        result = Eval(arg["in"], new BsonDocument(doc).Set("$this", item).Set("$value", result!));
                    return result;
                case "$round" when Arg(0) is null or { IsBsonNull: true }: return BsonNull.Value;
                case "$round": return Math.Round(Arg(0)!.ToDouble(), arg[1].AsInt32);
                case "$max": return arg.AsBsonArray.Select(x => Eval(x, doc)).Where(x => x is { IsBsonNull: false }).Max(x => x!.ToDouble());
                case "$divide": return Arg(0)!.ToDouble() / Arg(1)!.ToDouble();
                case "$subtract":
                    var (a, b) = (Arg(0)!, Arg(1)!);
                    return a.IsValidDateTime ? a.AsBsonDateTime.MillisecondsSinceEpoch - b.AsBsonDateTime.MillisecondsSinceEpoch : a.ToDouble() - b.ToDouble();
                case "$switch":
                    foreach (var branch in arg["branches"].AsBsonArray)
                        if (Truthy(Eval(branch["case"], doc))) return Eval(branch["then"], doc);
                    return Eval(arg["default"], doc);
                case "$convert":
                    var input = Eval(arg["input"], doc);
                    if (input is null or { IsBsonNull: true }) return BsonNull.Value;
                    if (input is BsonArray or BsonDocument) return BsonNull.Value;   // onError
                    return arg["to"].AsString == "string" ? input.ToString()! : input.IsNumeric ? input.ToInt64() : BsonNull.Value;
                default: throw new NotSupportedException(name);
            }
        }

        private static BsonValue? Path(string path, BsonDocument doc)
        {
            BsonValue? at = doc;
            foreach (var name in path.Split('.')) at = at is BsonDocument d && d.TryGetValue(name, out var v) ? v : null;
            return at;
        }

        private static bool Truthy(BsonValue? v) => v is { IsBsonNull: false } && (!v.IsBoolean || v.AsBoolean);

        private static int Order(BsonValue? a, BsonValue? b) => (a ?? BsonNull.Value).CompareTo(b ?? BsonNull.Value);

        // As in MongoDB, missing is not equal to null in an expression, and numbers compare across types
        private static bool Same(BsonValue? a, BsonValue? b) => a is null || b is null ? a is null && b is null : a.CompareTo(b) == 0;
    }
}
