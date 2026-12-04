// Move-Staff-To-Departments-And-Positions.js
//
// Staff Master keeps departments and positions in their own lists (the Departments and Positions collections, shared
// by all properties) and each staff member (the staff collection) points at them by id. Each staff member also has
// propertyIds: the properties they work at (one or more). This script moves the existing staff over:
//
//   - Every distinct "department" text on staff becomes a Department, and every "position" text a Position
//     (trimmed, ignoring case: "housekeeping" and "Housekeeping " are one entry). Entries that already exist are reused.
//   - Each staff member gets departmentId / positionId, and the old "department" / "position" text fields are removed.
//   - Staff without propertyIds get STAFF_PROPERTY_IDS (for example [1] or [1, 2]). Without it they are only listed,
//     and Staff Master does not show them, since it lists staff by property.
//
// By default it only REPORTS what it would do. Nothing changes until you set APPLY = true.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, the shell inside MongoDB Compass:
//   use ListingDB
//   then paste this whole file and press Enter                        (report only)
//   var STAFF_PROPERTY_IDS = [1]        // the properties existing staff work at
//   var APPLY = true
//   then paste this whole file again and press Enter                  (makes the changes)
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" ListingDB Move-Staff-To-Departments-And-Positions.js
//   mongosh "<connection string>" --eval "var APPLY=true; var STAFF_PROPERTY_IDS=[1]" ListingDB Move-Staff-To-Departments-And-Positions.js
//
// Everything runs inside one function, so pasting it again in the same shell is fine. Safe to run more than once:
// staff that were already moved have no department/position text left, and keep their propertyIds.

(function () {
  const apply = typeof APPLY !== "undefined" && APPLY === true;
  const staffProperties = typeof STAFF_PROPERTY_IDS === "undefined" ? null : STAFF_PROPERTY_IDS;
  print(`Database: ${db.getName()}  ${apply ? "(APPLY: making changes)" : "(REPORT ONLY: nothing is changed; set  var APPLY = true  to apply)"}`);

  if (staffProperties !== null && (!Array.isArray(staffProperties) || staffProperties.length === 0 || staffProperties.some(id => !Number.isInteger(id)))) {
    print("ERROR: STAFF_PROPERTY_IDS must be a list of property ids, for example  var STAFF_PROPERTY_IDS = [1]. No changes made.");
    return;
  }
  if (staffProperties) {
    const missing = staffProperties.filter(id => !db.getCollection("Property").findOne({ _id: id }));
    if (missing.length) print(`WARNING: no property document found for id(s) ${missing.join(", ")}. Check the ids before applying.`);
  }

  const staff = db.getCollection("staff");
  const norm = (s) => String(s ?? "").trim().replace(/\s+/g, " ");
  const key = (s) => norm(s).toLowerCase();

  // ---- Departments and positions ----
  function buildList(collectionName, field) {
    const list = db.getCollection(collectionName);
    const byName = {};
    list.find().forEach(d => (byName[key(d.name)] = d._id));
    let nextId = (list.find({ _id: { $type: "number" } }).sort({ _id: -1 }).limit(1).toArray()[0] || { _id: 0 })._id;

    const names = staff.distinct(field).map(norm).filter(n => n.length > 0);
    const added = [];
    names.forEach(name => {
      if (byName[key(name)] !== undefined) return;
      nextId = Number(nextId) + 1;
      byName[key(name)] = NumberInt(nextId);
      added.push(name);
      if (apply) {
        list.insertOne({ _id: NumberInt(nextId), name, description: "", isActive: true, createdAt: new Date(), createdBy: NumberInt(0) });
      }
    });
    print(`\n${collectionName}: ${Object.keys(byName).length} in total, ${added.length} new from staff "${field}"${added.length ? ": " + added.join(", ") : ""}`);
    if (apply && !list.getIndexes().some(i => JSON.stringify(i.key) === JSON.stringify({ name: 1 }))) {
      try { list.createIndex({ name: 1 }); } catch (e) { print(`  (name index not created: ${e.message})`); }
    }
    return byName;
  }

  const departments = buildList("Departments", "department");
  const positions = buildList("Positions", "position");

  // ---- Staff ----
  const withText = staff.find({ $or: [{ department: { $exists: true } }, { position: { $exists: true } }] }).toArray();
  print(`\nStaff with department/position text to move: ${withText.length}`);
  withText.forEach(s => {
    const set = {};
    if (s.department !== undefined && norm(s.department)) set.departmentId = departments[key(s.department)];
    if (s.position !== undefined && norm(s.position)) set.positionId = positions[key(s.position)];
    if (apply) staff.updateOne({ _id: s._id }, { $set: set, $unset: { department: "", position: "" } });
  });

  const noProperty = staff.find({ $or: [{ propertyIds: { $exists: false } }, { propertyIds: { $size: 0 } }, { propertyIds: null }] }).toArray();
  print(`Staff without properties: ${noProperty.length}`);
  if (noProperty.length) {
    if (staffProperties) {
      print(`  -> they will work at propert${staffProperties.length === 1 ? "y" : "ies"} ${staffProperties.join(", ")}`);
      if (apply) staff.updateMany({ _id: { $in: noProperty.map(s => s._id) } }, { $set: { propertyIds: staffProperties.map(id => NumberInt(id)) } });
    } else {
      print("  (not changed: set STAFF_PROPERTY_IDS, or Staff Master won't show them)");
    }
  }

  if (apply) {
    // staffId already has its own (unique) index. An index that exists already, under any options, is left alone.
    const existing = new Set(staff.getIndexes().map(i => JSON.stringify(i.key)));
    [{ propertyIds: 1 }, { departmentId: 1 }, { positionId: 1 }].forEach(key => {
      if (existing.has(JSON.stringify(key))) return;
      try { staff.createIndex(key); } catch (e) { print(`  (index ${JSON.stringify(key)} not created: ${e.message})`); }
    });
  }

  print(`\n${apply ? "Done." : "Nothing was changed. Set  var APPLY = true  and run again to apply."}`);
})();
