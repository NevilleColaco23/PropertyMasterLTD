// Add-RoomsMaster-MenuItem.js
//
// Idempotent. Adds a "Rooms Master" menu (/propertyLanding/rooms-master) inside the "Settings" dropdown and gives it to
// one user with read & write access. It is its own menu (parentMenuId = Settings), so access to it is given separately
// from the rest of Settings: on the Menu Access Mapping screen, "Read only" to look, "Read & write" to add and change
// rooms. The API also checks the user has access to the property.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" --eval "var USER_ID=<your user id>" ListingDB Add-RoomsMaster-MenuItem.js
//
// Usage, the shell inside MongoDB Compass (it has no --eval and no quit()):
//   use ListingDB
//   var USER_ID = <your user id>
//   then paste this whole file and press Enter.

(function () {
  const userId = typeof USER_ID === "undefined" ? null : USER_ID;
  const PATH = "/propertyLanding/rooms-master";
  print(`Database: ${db.getName()}`);

  if (userId === null) {
    print("ERROR: USER_ID is not set. Run  var USER_ID = <your user id>  first (or --eval in a terminal). No changes made.");
    return;
  }
  if (!db.getCollection("Users").findOne({ _id: userId })) {
    print(`ERROR: no user with id ${userId} in the Users collection of database '${db.getName()}'. ` +
          "Check the id, and that you are on the app's database (use ListingDB). No changes made.");
    return;
  }

  const menus = db.getCollection("Menus");
  const permissions = db.getCollection("MenuPermissions");
  const counters = db.getCollection("counters");
  const maxId = (c) => Number((c.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0] || { _id: 0 })._id);
  const orderOf = (m) => Number(m?.order ?? m?.Priority ?? 0);

  // ---- 1. The menu, inside Settings ----
  const parent = menus.findOne({ label: { $regex: /^settings$/i } });
  let menu = menus.findOne({ path: PATH });
  if (menu) {
    print(`The 'Rooms Master' menu already exists (id ${menu._id}).`);
    if (parent && menu.parentMenuId !== parent._id) {
      menus.updateOne({ _id: menu._id }, { $set: { parentMenuId: parent._id, updatedAt: new Date() } });
      print(`Moved it into the '${parent.label}' dropdown.`);
    }
  } else {
    const siblings = parent ? menus.find({ parentMenuId: parent._id }).toArray() : [];
    menu = {
      _id: NumberInt(maxId(menus) + 1),
      label: "Rooms Master",
      path: PATH,
      order: siblings.reduce((m, x) => Math.max(m, orderOf(x)), parent ? orderOf(parent) : 0) + 1,
      hasDropdown: false,
      isVisible: true,
      subItems: [],
      parentMenuId: parent ? parent._id : null,
      createdAt: new Date(),
      updatedAt: new Date()
    };
    menus.insertOne(menu);
    print(parent
      ? `Created the 'Rooms Master' menu (id ${menu._id}) inside '${parent.label}'.`
      : `Created the 'Rooms Master' menu (id ${menu._id}). WARNING: no 'Settings' menu was found, so it shows as its own tab.`);
  }

  // ---- 2. The user's permission ----
  if (!permissions.findOne({ $or: [{ UserId: userId }, { userId: userId }], MenuID: menu._id })) {
    const next = Math.max(maxId(permissions), Number(counters.findOne({ _id: "MenuPermissions" })?.seq ?? 0)) + 1;
    counters.updateOne({ _id: "MenuPermissions" }, { $set: { seq: NumberInt(next) } }, { upsert: true });
    const to = new Date();
    to.setFullYear(to.getFullYear() + 10);
    permissions.insertOne({
      _id: NumberInt(next), UserId: NumberInt(userId), MenuID: menu._id, AccessLevel: "write", isActive: true,
      From: new Date(), To: to, CreatedAt: new Date(), CreatedBy: NumberInt(0), UpdatedAt: null, UpdatedBy: null
    });
    print(`Gave user ${userId} read and write access to Rooms Master.`);
  } else {
    print(`User ${userId} already has a permission for Rooms Master. Left as it is.`);
  }

  // Keep the API's id counter ahead of the permission ids used above. The API reads KeyCounter
  // { EntityName: "MenusPermissions" } (Application/Services/CounterService.cs), not the "counters" collection;
  // if it falls behind, saving a new permission in Menu Access Management fails with a duplicate key.
  const topPermission = permissions.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0];
  const topPermissionId = topPermission && Number.isFinite(Number(topPermission._id)) ? Number(topPermission._id) : 0;
  db.getCollection("KeyCounter").updateOne(
    { EntityName: "MenusPermissions" },
    { $max: { Sequence: NumberInt(topPermissionId) } },
    { upsert: true }
  );

  print("Done. Reload the app and open Settings > Rooms Master.");
})();
