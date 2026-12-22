// Add-AssistantDocuments-MenuItem.js
//
// Idempotent. Sets up the Assistant Documents screen for one user:
//   1. Adds an "Assistant Documents" menu (/propertyLanding/assistant-documents) inside the "Admin Reports" dropdown.
//   2. Gives USER_ID read & write permission on that menu.
//
// The screen only shows the menu. What the user may do is decided by the API on every call: "write" on the Property
// Master page (or a system admin), the property in their own property list, never the demo guest. So the user also needs
// that Property Master permission (Menu Access Mapping) unless they are a system admin. Nothing else is seeded.
//
// No mongosh? The same two documents can be added by hand in Atlas (Data Explorer), see "Assistant Documents screen" in docs/assistant.md.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" --eval "var USER_ID=<your user id>" ListingDB Add-AssistantDocuments-MenuItem.js
//
// Usage, the shell inside MongoDB Compass (it has no --eval and no quit()):
//   use ListingDB
//   var USER_ID = <your user id>
//   then paste this whole file and press Enter.

(function () {
  const userId = typeof USER_ID === "undefined" ? null : USER_ID;
  const PATH = "/propertyLanding/assistant-documents";
  print(`Database: ${db.getName()}`);

  if (userId === null) {
    print("ERROR: USER_ID is not set. Run  var USER_ID = <your user id>  first (or --eval in a terminal). No changes made.");
    return;
  }
  const user = db.getCollection("Users").findOne({ _id: userId });
  if (!user) {
    print(`ERROR: no user with id ${userId} in the Users collection of database '${db.getName()}'. ` +
          "Check the id, and that you are on the app's database (use ListingDB). No changes made.");
    return;
  }

  const menus = db.getCollection("Menus");
  const permissions = db.getCollection("MenuPermissions");
  const counters = db.getCollection("counters");
  const maxId = (c) => Number((c.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0] || { _id: 0 })._id);

  // ---- 1. The menu, inside Admin Reports ----
  const parent = menus.findOne({ label: { $regex: /^admin reports$/i } });
  let menu = menus.findOne({ path: PATH });
  if (menu) {
    print(`The 'Assistant Documents' menu already exists (id ${menu._id}).`);
  } else {
    const orderOf = (m) => Number(m?.order ?? m?.Priority ?? 0);
    const siblings = parent ? menus.find({ parentMenuId: parent._id }).toArray() : [];
    menu = {
      _id: NumberInt(maxId(menus) + 1),
      label: "Assistant Documents",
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
      ? `Created the 'Assistant Documents' menu (id ${menu._id}) inside '${parent.label}'.`
      : `Created the 'Assistant Documents' menu (id ${menu._id}). WARNING: no 'Admin Reports' menu was found, so it shows as its own tab.`);
  }

  // ---- 2. The user's permission on it ----
  if (!permissions.findOne({ $or: [{ UserId: userId }, { userId: userId }], MenuID: menu._id })) {
    const next = Math.max(maxId(permissions), Number(counters.findOne({ _id: "MenuPermissions" })?.seq ?? 0)) + 1;
    counters.updateOne({ _id: "MenuPermissions" }, { $set: { seq: NumberInt(next) } }, { upsert: true });
    const to = new Date();
    to.setFullYear(to.getFullYear() + 10);
    permissions.insertOne({
      _id: NumberInt(next), UserId: NumberInt(userId), MenuID: menu._id, AccessLevel: "write", isActive: true,
      From: new Date(), To: to, CreatedAt: new Date(), CreatedBy: NumberInt(0), UpdatedAt: null, UpdatedBy: null
    });
    print(`Gave user ${userId} read and write access to the Assistant Documents menu.`);
  } else {
    print(`User ${userId} already has a permission for the Assistant Documents menu. Left as it is.`);
  }

  // Keep the API's id counter ahead of the permission ids used above (see Add-UserAccountMaster-MenuItem.js).
  const topPermission = permissions.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0];
  const topPermissionId = topPermission && Number.isFinite(Number(topPermission._id)) ? Number(topPermission._id) : 0;
  db.getCollection("KeyCounter").updateOne(
    { EntityName: "MenusPermissions" },
    { $max: { Sequence: NumberInt(topPermissionId) } },
    { upsert: true }
  );

  print("Done. Reload the app (sign out and in if the menu does not appear) and open Admin Reports > Assistant Documents.");
})();
