// Add-Reports-MenuItems.js
//
// Idempotent migration script: gives each report its OWN Menus document, so that
// access to it is controlled per user on the Menu Access Mapping screen
// (MenuPermissions rows: UserId + MenuID + AccessLevel), instead of every report
// following the parent "Reports" menu.
//
// What it does:
//   1. Creates one Menus document per report (skipped if the path already exists).
//   2. Gives every user who currently has a MenuPermissions row for the existing
//      "Reports" menu the same access (level, active flag, dates) to each new report,
//      so nobody loses access on day one. Remove or hide a report for a user afterwards
//      on the Menu Access Mapping screen.
//   3. Removes the "/propertyLanding/reports/..." sub-items from the "Reports" menu if an
//      earlier version of this script added them there.
//   4. Sets parentMenuId on each report menu to the "Reports" menu, so the nav bar shows the
//      reports inside the Reports dropdown (the API nests them; see MenuNesting.cs) instead of
//      as separate top-level tabs. If "Reports" was a plain link (e.g. to the bookings report),
//      that link becomes the first entry of the dropdown.
//
// It also repairs what an earlier version of this script could leave behind: a MenuPermissions
// row with _id NaN and a NaN (or non-int) MenuPermissions counter.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" ListingDB Add-Reports-MenuItems.js
//
// Usage, the shell inside MongoDB Compass:
//   use ListingDB
//   then paste this whole file and press Enter.
//
// Everything runs inside one function, so pasting it again in the same shell is fine.

(function () {
  print(`Database: ${db.getName()}`);

  const menus = db.getCollection("Menus");
  const permissions = db.getCollection("MenuPermissions");
  const counters = db.getCollection("counters");

  const reportsMenu = menus.findOne({ label: "Reports" });
  if (!reportsMenu) {
    print("ERROR: Could not find a Menus document with label 'Reports'. No changes made.");
    return;
  }

  const reports = [
    { label: "Revenue", path: "/propertyLanding/reports/revenue" },
    { label: "Occupancy", path: "/propertyLanding/reports/occupancy" },
    { label: "Arrivals & departures", path: "/propertyLanding/reports/arrivals-departures" },
    { label: "Outstanding payments", path: "/propertyLanding/reports/outstanding-payments" },
    { label: "Cancellations", path: "/propertyLanding/reports/cancellations" },
  ];

  // Highest finite numeric _id. Collections can also hold non-numeric _ids (e.g. ObjectId), which sort
  // above numbers; using those gave NaN ids in an earlier version of this script.
  const maxNumericId = (c) => {
    const top = c.find({ _id: { $type: "number", $ne: NaN } }, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray();
    const id = top.length > 0 ? Number(top[0]._id) : 0;
    return Number.isFinite(id) ? id : 0;
  };

  // The legacy "counters" id source, kept ahead of existing ids. The API itself reads KeyCounter "MenusPermissions",
  // which is synced at the end of this script.
  // The counter is written as NumberInt because the app reads it with AsInt32: a double or NaN there
  // makes every new permission the app creates fail.
  const counterSeq = () => {
    const counter = counters.findOne({ _id: "MenuPermissions" });
    const seq = counter ? Number(counter.seq) : 0;
    return Number.isFinite(seq) ? seq : 0;
  };
  const nextPermissionId = () => {
    const next = Math.max(maxNumericId(permissions), counterSeq()) + 1;
    counters.updateOne({ _id: "MenuPermissions" }, { $set: { seq: NumberInt(next) } }, { upsert: true });
    return NumberInt(next);
  };

  // ---- 0. Repair rows with _id NaN and the counter ----
  let repaired = 0;
  permissions.find({ _id: NaN }).toArray().forEach((bad) => {
    const fixed = Object.assign({}, bad, { _id: nextPermissionId() });
    permissions.insertOne(fixed); // insert the copy first, so the row is never lost
    permissions.deleteOne({ _id: NaN });
    repaired++;
    print(`Repaired a MenuPermissions row with _id NaN (UserId ${bad.UserId ?? bad.userId}, MenuID ${bad.MenuID ?? bad.menuId}): new _id ${fixed._id}.`);
  });
  const fixedSeq = Math.max(maxNumericId(permissions), counterSeq());
  counters.updateOne({ _id: "MenuPermissions" }, { $set: { seq: NumberInt(fixedSeq) } }, { upsert: true });
  print(`MenuPermissions counter set to ${fixedSeq} (stored as an int).`);

  // ---- 1. Menus documents ----
  const baseOrder = reportsMenu.order ?? reportsMenu.Priority ?? 0;
  const menuIds = {};
  let menusCreated = 0;

  reports.forEach((r, i) => {
    const existing = menus.findOne({ path: r.path });
    if (existing) {
      menuIds[r.path] = existing._id;
      print(`Menu '${r.label}' already exists (id ${existing._id}). Skipped.`);
      return;
    }

    const nextId = NumberInt(maxNumericId(menus) + 1);
    const now = new Date();
    menus.insertOne({
      _id: nextId,
      label: r.label,
      path: r.path,
      order: baseOrder + i + 1,
      hasDropdown: false,
      isVisible: true,
      subItems: [],
      parentMenuId: reportsMenu._id,
      createdAt: now,
      updatedAt: now,
    });
    menuIds[r.path] = nextId;
    menusCreated++;
    print(`Created menu '${r.label}' (id ${nextId}).`);
  });

  // ---- 2. Permissions copied from the "Reports" menu ----
  // MenuPermissions has mixed legacy casing; read both, write the PascalCase schema the app queries.
  const reportsMenuId = reportsMenu._id;
  const parentPermissions = permissions
    .find({ $or: [{ MenuID: reportsMenuId }, { menuId: reportsMenuId }] })
    .toArray();

  const get = (doc, a, b) => (doc[a] !== undefined ? doc[a] : doc[b]);

  let permissionsCreated = 0;
  parentPermissions.forEach((p) => {
    const userId = get(p, "UserId", "userId");

    reports.forEach((r) => {
      const menuId = menuIds[r.path];
      const already = permissions.findOne({ $or: [{ UserId: userId, MenuID: menuId }, { userId: userId, menuId: menuId }] });
      if (already) return;

      permissions.insertOne({
        _id: nextPermissionId(),
        UserId: userId,
        MenuID: menuId,
        AccessLevel: get(p, "AccessLevel", "accessLevel"),
        isActive: get(p, "isActive", "IsActive") ?? true,
        From: get(p, "From", "from"),
        To: get(p, "To", "to"),
        CreatedAt: new Date(),
        CreatedBy: get(p, "CreatedBy", "createdBy") ?? 0,
        UpdatedAt: null,
        UpdatedBy: null,
      });
      permissionsCreated++;
    });
  });

  // ---- 3. Clean up sub-items from the earlier version of this script ----
  let kept = Array.isArray(reportsMenu.subItems) ? reportsMenu.subItems : [];
  const before = kept.length;
  kept = kept.filter((s) => !(s.subPath || "").startsWith("/propertyLanding/reports/"));
  const removedSubItems = before - kept.length;

  // ---- 4. Nest the report menus under "Reports" ----
  // A "Reports" menu that is a plain link keeps that link as the first entry of its dropdown.
  if (kept.length === 0 && reportsMenu.path) {
    kept = [{ subLabel: "Bookings report", subPath: reportsMenu.path, subOrder: 0 }];
    print(`'Reports' was a link to '${reportsMenu.path}'. It is now the first entry ('Bookings report') of the Reports dropdown.`);
  }
  menus.updateOne({ _id: reportsMenuId }, { $set: { subItems: kept, hasDropdown: true, updatedAt: new Date() } });

  const nested = menus.updateMany(
    { _id: { $in: Object.values(menuIds) } },
    { $set: { parentMenuId: reportsMenuId, updatedAt: new Date() } }
  );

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

  print(`Done. NaN rows repaired: ${repaired}. Menus created: ${menusCreated}. ` +
        `Permissions created: ${permissionsCreated} (from ${parentPermissions.length} on 'Reports'). ` +
        `Old sub-items removed: ${removedSubItems}. Report menus nested under 'Reports': ${nested.matchedCount}.`);
})();
