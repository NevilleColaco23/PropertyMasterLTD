// Create-ActivityLog-MessageId-Index.js
//
// Unique index "ux_MessageId" on UserActivityLogs.MessageId. Every activity log gets a MessageId from the API's
// ActivityLogWriter (it is also the Service Bus MessageId). With this index:
//   - a Service Bus batch that AccessLogFunction processes twice (retry, lock lost) can't store a record twice;
//   - a send that timed out but did arrive, plus the API's fallback direct write, is still one record.
// The index is partial: only documents with a string MessageId are indexed, so existing logs (which have none)
// are untouched and don't need one.
//
// Neither the API nor the Function creates this index; run this script once, BEFORE switching the API to Service
// Bus. AccessLogFunction logs an error at startup if the index is missing. Safe to run more than once.
//
// Run:  mongosh "<connection string>" --file scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js
// Change DB_NAME if your database isn't ListingDB (AppSettings:MongoDbDatabaseName).

const DB_NAME = "ListingDB";
const coll = db.getSiblingDB(DB_NAME).getCollection("UserActivityLogs");

const withId = coll.countDocuments({ MessageId: { $type: "string" } });
print(`Documents that already have a MessageId: ${withId}`);

const dups = coll.aggregate([
  { $match: { MessageId: { $type: "string" } } },
  { $group: { _id: "$MessageId", count: { $sum: 1 } } },
  { $match: { count: { $gt: 1 } } },
  { $limit: 10 }
]).toArray();
if (dups.length > 0) {
  print("Duplicate MessageIds found; index NOT created. Resolve these first:");
  printjson(dups);
  quit(1);
}

const name = coll.createIndex(
  { MessageId: 1 },
  { name: "ux_MessageId", unique: true, partialFilterExpression: { MessageId: { $type: "string" } } }
);
print(`Index ready: ${name}`);
printjson(coll.getIndexes().filter(i => i.name === "ux_MessageId"));
