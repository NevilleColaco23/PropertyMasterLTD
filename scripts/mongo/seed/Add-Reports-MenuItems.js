// Add-Reports-MenuItems.js
//
// Idempotent migration script: gives each report its OWN Menus document, so that
// access to it is controlled per user on the Menu Access Mapping screen
// (MenuPermissions rows: UserId + MenuID + AccessLevel), instead of every report
// following the parent "Reports" menu.
//
// What it does:
//   1. Creates one top-level Menus document per report (skipped if the path already exists).
//   2. Gives every user who currently has a MenuPermissions row for the existing
//      "Reports" menu the same access (level, active flag, dates) to each new report,
//      so nobody loses access on day one. Remove or hide a report for a user afterwards
//      on the Menu Access Mapping screen.
//   3. Removes the "/propertyLanding/reports/..." sub-items from the "Reports" menu if an
//      earlier version of this script added them there.
//
// Usage (mongosh):
//   mongosh "<connection string>" PropertyMaster Add-Reports-MenuItems.js
//
// Safe to run more than once.

const menus = db.getCollection("Menus");
const permissions = db.getCollection("MenuPermissions");
const counters = db.getCollection("counters");

const reportsMenu = menus.findOne({ label: "Reports" });
if (!reportsMenu) {
  print("ERROR: Could not find a Menus document with label 'Reports'. No changes made.");
  quit(1);
}

const reports = [
  { label: "Revenue", path: "/propertyLanding/reports/revenue" },
  { label: "Occupancy", path: "/propertyLanding/reports/occupancy" },
  { label: "Arrivals & departures", path: "/propertyLanding/reports/arrivals-departures" },
  { label: "Outstanding payments", path: "/propertyLanding/reports/outstanding-payments" },
  { label: "Cancellations", path: "/propertyLanding/reports/cancellations" },
];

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

  const top = menus.find({}, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray();
  const nextId = (top.length > 0 ? top[0]._id : 0) + 1;
  const now = new Date();

  menus.insertOne({
    _id: nextId,
    label: r.label,
    path: r.path,
    order: baseOrder + i + 1,
    hasDropdown: false,
    isVisible: true,
    subItems: [],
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

    // Same id source as CounterService.GetNextSequenceValue("MenuPermissions"), kept ahead of existing ids
    const top = permissions.find({}, { _id: 1 }).sort({ _id: -1 }).limit(1).toArray();
    const highest = top.length > 0 ? top[0]._id : 0;
    const counter = counters.findOne({ _id: "MenuPermissions" });
    const start = Math.max(highest, counter && typeof counter.seq === "number" ? counter.seq : 0);
    counters.updateOne({ _id: "MenuPermissions" }, { $set: { seq: start + 1 } }, { upsert: true });

    permissions.insertOne({
      _id: start + 1,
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
let removedSubItems = 0;
if (Array.isArray(reportsMenu.subItems)) {
  const kept = reportsMenu.subItems.filter((s) => !(s.subPath || "").startsWith("/propertyLanding/reports/"));
  removedSubItems = reportsMenu.subItems.length - kept.length;
  if (removedSubItems > 0) {
    menus.updateOne({ _id: reportsMenuId }, { $set: { subItems: kept, hasDropdown: kept.length > 0 } });
  }
}

print(`Menus created: ${menusCreated}. Permissions created: ${permissionsCreated} (from ${parentPermissions.length} on 'Reports'). Old sub-items removed: ${removedSubItems}.`);
