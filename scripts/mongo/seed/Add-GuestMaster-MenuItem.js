// Add-GuestMaster-MenuItem.js
//
// Idempotent: puts "Guest Master" under a "Guest" menu, gives that menu to one user, and creates the index the
// guest files need. Sub-items follow their parent's permission, so access to "Guest" is access to Guest Master
// (and to any guest page added under it later). Give it to other users on the Menu Access Mapping screen
// ("Read only" to view, "Read & write" to change). Guest Master shows identity documents, so access is
// deliberately not copied to everyone.
//
// If an earlier run created Guest Master as a top-level menu, that same menu document becomes the "Guest"
// dropdown, so everyone who already had access keeps it.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" --eval "var USER_ID=<your user id>" ListingDB Add-GuestMaster-MenuItem.js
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
  const pagePath = "/propertyLanding/guest-master";
  const guestSubItems = [{ subLabel: "Guest Master", subPath: pagePath, subOrder: 1 }];
  const maxId = (c) => (c.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0] || { _id: 0 })._id;

  let menu = menus.findOne({ "subItems.subPath": pagePath });
  const oldTopLevel = menus.findOne({ path: pagePath });
  const otherGuestMenu = menus.findOne({ label: { $regex: /^guests?$/i }, _id: { $ne: oldTopLevel?._id ?? null } });

  if (menu) {
    print(`Guest Master is already under the '${menu.label}' menu (id ${menu._id}).`);
  } else if (otherGuestMenu) {
    // Not guessing whose access should win: the two menus may be given to different people
    print(`ERROR: a separate '${otherGuestMenu.label}' menu already exists (id ${otherGuestMenu._id}). ` +
          "Decide which one should hold Guest Master before running this. No changes made.");
    return;
  } else if (oldTopLevel) {
    menus.updateOne({ _id: oldTopLevel._id }, {
      $set: { label: "Guest", path: "/propertyLanding/guest", hasDropdown: true, subItems: guestSubItems, updatedAt: new Date() }
    });
    menu = menus.findOne({ _id: oldTopLevel._id });
    print(`Turned the Guest Master menu (id ${menu._id}) into a 'Guest' dropdown with Guest Master under it. Existing permissions are kept.`);
  } else {
    const maxOrder = menus.find().toArray().reduce((m, x) => Math.max(m, Number(x.Priority ?? x.order ?? 0)), 0);
    menu = {
      _id: NumberInt(Number(maxId(menus)) + 1), label: "Guest", path: "/propertyLanding/guest", order: maxOrder + 1,
      hasDropdown: true, isVisible: true, subItems: guestSubItems, createdAt: new Date(), updatedAt: new Date()
    };
    menus.insertOne(menu);
    print(`Created the 'Guest' menu (id ${menu._id}) with Guest Master under it.`);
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
    print(`Gave user ${userId} read and write access to the Guest menu.`);
  } else {
    print(`User ${userId} already has a permission for the Guest menu. Left as it is.`);
  }

  db.getCollection("GuestFiles").createIndex({ guestId: 1, kind: 1 });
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

  print("Done.");
})();
