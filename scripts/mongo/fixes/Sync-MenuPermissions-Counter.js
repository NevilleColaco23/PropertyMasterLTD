// Sync-MenuPermissions-Counter.js
//
// Fixes "can't save a new permission" on Settings > Menu Access Management.
//
// The API gives each new MenuPermissions row its _id from the KeyCounter collection, document
// { EntityName: "MenusPermissions" } (Application/Services/CounterService.cs, keyed by the entity class name).
// The seed scripts in scripts/mongo/seed/ used to insert permissions with their own _ids and only moved the
// "counters" collection forward, which the API never reads. The API's counter then fell behind, so the next id it
// handed out already existed, Mongo refused the insert (duplicate key E11000) and the save failed with a 500.
//
// This script moves the API's counter up to the highest numeric _id in MenuPermissions. It never moves it down.
// By default it only REPORTS. Set APPLY = true to change the counter.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, the shell inside MongoDB Compass:
//   use ListingDB
//   then paste this whole file and press Enter                        (report only)
//   var APPLY = true
//   then paste this whole file again and press Enter                  (makes the change)
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" ListingDB Sync-MenuPermissions-Counter.js
//   mongosh "<connection string>" --eval "var APPLY=true" ListingDB Sync-MenuPermissions-Counter.js

(function () {
  const apply = typeof APPLY !== "undefined" && APPLY === true;
  const permissions = db.getCollection("MenuPermissions");
  const keyCounters = db.getCollection("KeyCounter");

  const top = permissions.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0];
  const maxId = top && Number.isFinite(Number(top._id)) ? Number(top._id) : 0;

  const counter = keyCounters.findOne({ EntityName: "MenusPermissions" });
  const seq = counter && Number.isFinite(Number(counter.Sequence)) ? Number(counter.Sequence) : 0;

  print(`Highest MenuPermissions _id: ${maxId}. API counter (KeyCounter "MenusPermissions"): ${counter ? seq : "missing"}.`);

  if (counter && seq >= maxId) {
    print("The counter is already ahead of every existing id. Nothing to do.");
    return;
  }

  if (!apply) {
    print(`The counter is behind: the next permission would get _id ${seq + 1}, which already exists. ` +
          `Run again with APPLY = true to set it to ${maxId}.`);
    return;
  }

  keyCounters.updateOne(
    { EntityName: "MenusPermissions" },
    { $set: { Sequence: NumberInt(maxId) } },
    { upsert: true }
  );
  print(`API counter set to ${maxId}. The next permission saved from the app gets _id ${maxId + 1}.`);
})();
