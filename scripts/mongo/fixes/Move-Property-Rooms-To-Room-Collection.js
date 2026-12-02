// Move-Property-Rooms-To-Room-Collection.js
//
// A property's rooms are now stored ONLY in the Room collection (Room.PropertyId = Property._id). The app no
// longer reads or writes the old embedded Property.Rooms array. This script removes that array from every
// Property document, after making sure each room in it exists in the Room collection:
//
//   - A room counts as present when the Room collection has a document with the same PropertyId and RoomCode
//     (deleted or not: a soft-deleted room stays deleted, it is not brought back).
//   - A room that is only in the array is copied into the Room collection with a new id from the same counter
//     the app uses (KeyCounter, EntityName "Room"), so later rooms created by the app don't collide.
//   - The array is removed from a property only after all of its rooms are present.
//
// By default it only REPORTS what it would do. Nothing changes until you set APPLY = true.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, the shell inside MongoDB Compass:
//   use ListingDB
//   then paste this whole file and press Enter            (report only)
//   var APPLY = true
//   then paste this whole file again and press Enter      (makes the changes)
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" ListingDB Move-Property-Rooms-To-Room-Collection.js
//   mongosh "<connection string>" --eval "var APPLY=true" ListingDB Move-Property-Rooms-To-Room-Collection.js
//
// Everything runs inside one function, so pasting it again in the same shell is fine. Safe to run more than once.

(function () {
  const apply = typeof APPLY !== "undefined" && APPLY === true;
  print(`Database: ${db.getName()}  ${apply ? "(APPLY: making changes)" : "(REPORT ONLY: nothing is changed; set  var APPLY = true  to apply)"}`);

  const properties = db.getCollection("Property");
  const rooms = db.getCollection("Room");
  const keyCounter = db.getCollection("KeyCounter");

  // New room ids: above every finite numeric Room _id and the app's counter. The counter is written back as an
  // int, because the app reads it as an int.
  const maxRoomId = () => {
    const top = rooms.find({ _id: { $type: "number", $ne: NaN } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray();
    const id = top.length > 0 ? Number(top[0]._id) : 0;
    return Number.isFinite(id) ? id : 0;
  };
  const nextRoomId = () => {
    const counter = keyCounter.findOne({ EntityName: "Room" });
    const seq = counter ? Number(counter.Sequence) : 0;
    const next = Math.max(maxRoomId(), Number.isFinite(seq) ? seq : 0) + 1;
    keyCounter.updateOne({ EntityName: "Room" }, { $set: { Sequence: NumberInt(next) } }, { upsert: true });
    return NumberInt(next);
  };

  const withArray = properties.find({ Rooms: { $exists: true } }).toArray();
  print(`Properties that still have a Rooms array: ${withArray.length}`);

  let copied = 0, alreadyPresent = 0, skippedNoCode = 0, arraysRemoved = 0;

  withArray.forEach((p) => {
    const embedded = Array.isArray(p.Rooms) ? p.Rooms : [];
    const missing = [];

    embedded.forEach((r) => {
      const code = r && typeof r.RoomCode === "string" ? r.RoomCode.trim() : "";
      if (!code) {
        skippedNoCode++;
        print(`  Property ${p._id} '${p.Name}': a room without a RoomCode in the array was skipped: ${JSON.stringify(r)}`);
        return;
      }
      if (rooms.findOne({ PropertyId: p._id, RoomCode: code })) {
        alreadyPresent++;
      } else {
        missing.push(r);
      }
    });

    print(`Property ${p._id} '${p.Name}': ${embedded.length} room(s) in the array, ${missing.length} not yet in the Room collection` +
          (missing.length ? `: ${missing.map((m) => m.RoomCode).join(", ")}` : ""));

    if (!apply) return;

    missing.forEach((r) => {
      const now = new Date();
      const doc = {
        _id: nextRoomId(),
        PropertyId: p._id,
        CompanyLogoURL: typeof r.CompanyLogoURL === "string" ? r.CompanyLogoURL : "",
        RoomCode: r.RoomCode.trim(),
        RoomName: typeof r.RoomName === "string" && r.RoomName ? r.RoomName : r.RoomCode.trim(),
        Active: typeof r.Active === "boolean" ? r.Active : true,
        CreatedAt: now,
        CreatedBy: NumberInt(0),
        UpdatedAt: null,
        UpdatedBy: null,
        IsDeleted: false,
        DeletedAt: null,
        DeletedBy: null,
      };
      if (p.IsDemo === true) doc.IsDemo = true;
      rooms.insertOne(doc);
      copied++;
      print(`    Copied room '${doc.RoomCode}' into the Room collection (id ${doc._id}).`);
    });

    // Only remove the array once every room in it is in the Room collection
    const stillMissing = embedded.filter((r) => r && typeof r.RoomCode === "string" && r.RoomCode.trim() &&
      !rooms.findOne({ PropertyId: p._id, RoomCode: r.RoomCode.trim() }));
    if (stillMissing.length > 0) {
      print(`    NOT removing the array: ${stillMissing.length} room(s) still missing from the Room collection.`);
      return;
    }
    properties.updateOne({ _id: p._id }, { $unset: { Rooms: "" } });
    arraysRemoved++;
  });

  print(`Done. Rooms already in the Room collection: ${alreadyPresent}. ` +
        `${apply ? "Copied" : "Would copy"}: ${apply ? copied : withArray.reduce((n, p) => n + (Array.isArray(p.Rooms) ? p.Rooms.filter((r) => r && typeof r.RoomCode === "string" && r.RoomCode.trim() && !rooms.findOne({ PropertyId: p._id, RoomCode: r.RoomCode.trim() })).length : 0), 0)}. ` +
        `Skipped (no RoomCode): ${skippedNoCode}. Rooms arrays ${apply ? "removed" : "to remove"}: ${apply ? arraysRemoved : withArray.length}.`);
})();
