// Add-QueryBuilder-MenuItem.js
//
// Idempotent. Sets up the Query Builder page (/propertyLanding/query-builder) for one user:
//   1. Adds a "Query Builder" menu inside the "Reports" dropdown (or leaves it if it is already there).
//   2. Gives USER_ID read permission on that menu. The page is read-only, so "read" is all it needs.
//
// The API also asks for access to the page of each data set (bookings report, Guest Master, Rooms Master), so this
// menu alone shows no data. It is deliberately not copied to everyone who has "Reports": give it to other users on the
// Menu Access Mapping screen. The demo guest login gets every visible menu by itself at its next sign-in, and sees
// the demo property only.
//
// Run it once the page exists in the app; until then the menu leads nowhere.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" --eval "var USER_ID=<your user id>" ListingDB Add-QueryBuilder-MenuItem.js
//
// Usage, the shell inside MongoDB Compass (it has no --eval and no quit()):
//   use ListingDB
//   var USER_ID = <your user id>
//   then paste this whole file and press Enter.
//
// Everything runs inside one function, so pasting it again in the same shell is fine.

(function () {
  const userId = typeof USER_ID === "undefined" ? null : USER_ID;
  const PATH = "/propertyLanding/query-builder";
  const LABEL = "Query Builder";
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
  // Highest finite numeric _id: these collections can also hold ObjectId or NaN ids
  const maxId = (c) => {
    const top = c.find({ _id: { $type: "number", $ne: NaN } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0];
    const id = top ? Number(top._id) : 0;
    return Number.isFinite(id) ? id : 0;
  };

  // ---- 1. The menu, inside Reports ----
  const reportsMenu = menus.findOne({ label: "Reports" });
  if (!reportsMenu) {
    print("ERROR: Could not find a Menus document with label 'Reports'. No changes made.");
    return;
  }

  let menu = menus.findOne({ path: PATH });
  if (menu) {
    print(`The '${LABEL}' menu already exists (id ${menu._id}). Left as it is.`);
  } else {
    const orderOf = (m) => Number(m.order ?? m.Priority ?? 0) || 0;
    const siblings = menus.find({ parentMenuId: reportsMenu._id }).toArray();
    menu = {
      _id: NumberInt(maxId(menus) + 1),
      label: LABEL,
      path: PATH,
      order: siblings.reduce((m, x) => Math.max(m, orderOf(x)), orderOf(reportsMenu)) + 1,
      hasDropdown: false,
      isVisible: true,
      subItems: [],
      parentMenuId: reportsMenu._id,
      createdAt: new Date(),
      updatedAt: new Date()
    };
    menus.insertOne(menu);
    print(`Created the '${LABEL}' menu (id ${menu._id}) inside 'Reports'.`);
  }

  // ---- 2. The user's permission on it ----
  // MenuPermissions has mixed legacy casing; read both, write the PascalCase schema the app queries
  if (!permissions.findOne({ $or: [{ UserId: userId, MenuID: menu._id }, { userId: userId, menuId: menu._id }] })) {
    const seq = Number(counters.findOne({ _id: "MenuPermissions" })?.seq ?? 0);
    const next = Math.max(maxId(permissions), Number.isFinite(seq) ? seq : 0) + 1;
    counters.updateOne({ _id: "MenuPermissions" }, { $set: { seq: NumberInt(next) } }, { upsert: true });
    const to = new Date();
    to.setFullYear(to.getFullYear() + 10);
    permissions.insertOne({
      _id: NumberInt(next), UserId: NumberInt(userId), MenuID: menu._id, AccessLevel: "read", isActive: true,
      From: new Date(), To: to, CreatedAt: new Date(), CreatedBy: NumberInt(0), UpdatedAt: null, UpdatedBy: null
    });
    print(`Gave user ${userId} read access to the ${LABEL} menu.`);
  } else {
    print(`User ${userId} already has a permission for the ${LABEL} menu. Left as it is.`);
  }

  // Keep the API's id counter ahead of the permission ids used above. The API reads KeyCounter
  // { EntityName: "MenusPermissions" } (Application/Services/CounterService.cs), not the "counters" collection;
  // if it falls behind, saving a new permission in Menu Access Management fails with a duplicate key.
  db.getCollection("KeyCounter").updateOne(
    { EntityName: "MenusPermissions" },
    { $max: { Sequence: NumberInt(maxId(permissions)) } },
    { upsert: true }
  );

  print("Done.");
})();
