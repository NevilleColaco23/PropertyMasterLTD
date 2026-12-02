// Add-GuestMaster-MenuItem.js
//
// Idempotent: adds the "Guest Master" menu, gives it to one user, and creates the index the guest files need.
// Give it to other users on the Menu Access Mapping screen ("Read only" to view, "Read & write" to change).
// Guest Master shows identity documents, so access is deliberately not copied to everyone.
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
  const path = "/propertyLanding/guest-master";
  const maxId = (c) => (c.find({ _id: { $type: "number" } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray()[0] || { _id: 0 })._id;

  let menu = menus.findOne({ path: path });
  if (!menu) {
    const maxOrder = menus.find().toArray().reduce((m, x) => Math.max(m, Number(x.Priority ?? x.order ?? 0)), 0);
    menu = {
      _id: NumberInt(Number(maxId(menus)) + 1), label: "Guest Master", path: path, order: maxOrder + 1,
      hasDropdown: false, isVisible: true, subItems: [], createdAt: new Date(), updatedAt: new Date()
    };
    menus.insertOne(menu);
    print(`Created the Guest Master menu (id ${menu._id}).`);
  } else {
    print(`The Guest Master menu already exists (id ${menu._id}).`);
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
    print(`Gave user ${userId} read and write access.`);
  } else {
    print(`User ${userId} already has a permission for it. Left as it is.`);
  }

  db.getCollection("GuestFiles").createIndex({ guestId: 1, kind: 1 });
  print("Done.");
})();
