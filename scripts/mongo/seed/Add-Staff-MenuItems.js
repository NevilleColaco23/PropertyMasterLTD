// Add-Staff-MenuItems.js
//
// Idempotent: adds a "Staff" menu with Staff Master, Departments and Positions under it, and gives that menu to one
// user. Sub-items follow their parent's permission, so access to "Staff" is access to all three pages. Give it to other
// users on the Menu Access Mapping screen ("Read only" to view, "Read & write" to change). Staff details are personal
// data, so access is deliberately not copied to everyone.
//
// Missing sub-items are added to an existing Staff menu; ones already there are left alone.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" --eval "var USER_ID=<your user id>" ListingDB Add-Staff-MenuItems.js
//
// Usage, the shell inside MongoDB Compass (it has no --eval and no quit()):
//   use ListingDB
//   var USER_ID = <your user id>
//   then paste this whole file and press Enter.
//
// Everything runs inside one function, so pasting it again in the same shell is fine.

(function () {
  const userId = typeof USER_ID === "undefined" ? null : USER_ID;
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
  const wanted = [
    { subLabel: "Staff Master", subPath: "/propertyLanding/staff-master", subOrder: 1 },
    { subLabel: "Departments", subPath: "/propertyLanding/staff-departments", subOrder: 2 },
    { subLabel: "Positions", subPath: "/propertyLanding/staff-positions", subOrder: 3 },
  ];
  const maxId = (c) => (c.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0] || { _id: 0 })._id;

  let menu = menus.findOne({ "subItems.subPath": wanted[0].subPath }) || menus.findOne({ label: { $regex: /^staff$/i } });

  if (menu) {
    const have = new Set((menu.subItems || []).map(s => s.subPath));
    const add = wanted.filter(w => !have.has(w.subPath));
    if (add.length) {
      menus.updateOne({ _id: menu._id }, { $push: { subItems: { $each: add } }, $set: { hasDropdown: true, updatedAt: new Date() } });
      print(`Added ${add.map(a => a.subLabel).join(", ")} to the '${menu.label}' menu (id ${menu._id}).`);
    } else {
      print(`The '${menu.label}' menu (id ${menu._id}) already has Staff Master, Departments and Positions.`);
    }
  } else {
    // Just after the Guest menu when there is one, otherwise at the end
    const guest = menus.findOne({ label: { $regex: /^guests?$/i } });
    const orderOf = (m) => Number(m?.Priority ?? m?.order ?? 0);
    const maxOrder = menus.find().toArray().reduce((m, x) => Math.max(m, orderOf(x)), 0);
    menu = {
      _id: NumberInt(Number(maxId(menus)) + 1), label: "Staff", path: "/propertyLanding/staff",
      order: guest ? orderOf(guest) + 5 : maxOrder + 1,
      hasDropdown: true, isVisible: true, subItems: wanted, createdAt: new Date(), updatedAt: new Date()
    };
    menus.insertOne(menu);
    print(`Created the 'Staff' menu (id ${menu._id}) with Staff Master, Departments and Positions under it.`);
  }

  if (!permissions.findOne({ UserId: userId, MenuID: menu._id })) {
    const counter = counters.findOne({ _id: "MenuPermissions" });
    const next = Math.max(Number(maxId(permissions)), Number(counter?.seq ?? 0)) + 1;
    counters.updateOne({ _id: "MenuPermissions" }, { $set: { seq: NumberInt(next) } }, { upsert: true });
    const to = new Date();
    to.setFullYear(to.getFullYear() + 10);
    permissions.insertOne({
      _id: NumberInt(next), UserId: NumberInt(userId), MenuID: menu._id, AccessLevel: "write", isActive: true,
      From: new Date(), To: to, CreatedAt: new Date(), CreatedBy: NumberInt(0), UpdatedAt: null, UpdatedBy: null
    });
    print(`Gave user ${userId} read and write access to the Staff menu.`);
  } else {
    print(`User ${userId} already has a permission for the Staff menu. Left as it is.`);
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

  print("Done. If the nav order looks off, run Reorder-Nav-Menus.js.");
})();
