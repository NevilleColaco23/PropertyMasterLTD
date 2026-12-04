// Reorder-Nav-Menus.js
//
// Idempotent: sets the order of the top-level tabs in the nav bar, grouped by how they are used:
// day-to-day work first, then reporting, then administration.
//
//   Home · Front Office · Guest · Staff · Reports · Admin Reports · Admin · (any other tab) · Settings
//
// Only the order changes: no menu is renamed, moved, hidden or given new permissions, and the
// contents of each dropdown stay as they are. Menus nested under a parent (parentMenuId, e.g. each
// report under Reports) are left alone. A top-level tab not in the list keeps its place relative to
// the other unlisted tabs and goes just before Settings; the script prints which ones those are.
//
// The nav bar sorts by Priority if a menu has it, otherwise by order, so the script sets the field
// the menu already uses (order for menus that have neither).
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" ListingDB Reorder-Nav-Menus.js
//   Add  --eval "var DRY_RUN=true"  to only print what would change.
//
// Usage, the shell inside MongoDB Compass:
//   use ListingDB
//   (optional) var DRY_RUN = true
//   then paste this whole file and press Enter.
//
// Everything runs inside one function, so pasting it again in the same shell is fine.

(function () {
  const dryRun = typeof DRY_RUN !== "undefined" && DRY_RUN === true;
  print(`Database: ${db.getName()}${dryRun ? "  (DRY RUN: nothing is changed)" : ""}`);

  const menus = db.getCollection("Menus");

  // Wanted order. Each entry matches a tab label, ignoring case and surrounding spaces.
  const wanted = [
    { order: 10, labels: ["Home"] },
    { order: 20, labels: ["Front Office"] },
    { order: 30, labels: ["Guest", "Guests"] },
    { order: 35, labels: ["Staff"] },
    { order: 40, labels: ["Reports"] },
    { order: 50, labels: ["Admin Reports"] },
    { order: 60, labels: ["Admin"] },
    // 70-89: tabs not in this list, in their current relative order
    { order: 90, labels: ["Settings"] },
  ];

  const norm = (s) => String(s ?? "").trim().toLowerCase();
  const currentOrder = (m) => Number(m.Priority ?? m.order ?? 999);
  const orderField = (m) => (m.Priority !== undefined && m.Priority !== null ? "Priority" : "order");

  // Top-level tabs only: not nested under a parent menu
  const topLevel = menus
    .find({ $or: [{ parentMenuId: { $exists: false } }, { parentMenuId: null }] })
    .toArray()
    .sort((a, b) => currentOrder(a) - currentOrder(b));

  print("--- Before ---");
  topLevel.forEach((m) => print(`  ${String(currentOrder(m)).padStart(4)}  ${m.label}${m.isVisible === false ? "  (hidden)" : ""}`));

  const plan = [];
  let nextUnlisted = 70;
  const unlisted = [];

  topLevel.forEach((m) => {
    const match = wanted.find((w) => w.labels.some((l) => norm(l) === norm(m.label)));
    let newOrder;
    if (match) {
      newOrder = match.order;
    } else {
      newOrder = Math.min(nextUnlisted++, 89);
      unlisted.push(m.label);
    }
    plan.push({ menu: m, newOrder });
  });

  wanted.forEach((w) => {
    if (!topLevel.some((m) => w.labels.some((l) => norm(l) === norm(m.label)))) {
      print(`Note: no top-level menu called '${w.labels.join("' / '")}' was found. Skipped.`);
    }
  });

  let changed = 0;
  plan.forEach(({ menu, newOrder }) => {
    if (currentOrder(menu) === newOrder) return;
    changed++;
    if (!dryRun) {
      menus.updateOne({ _id: menu._id }, { $set: { [orderField(menu)]: NumberInt(newOrder), updatedAt: new Date() } });
    }
  });

  print("--- After ---");
  plan
    .slice()
    .sort((a, b) => a.newOrder - b.newOrder)
    .forEach(({ menu, newOrder }) => print(`  ${String(newOrder).padStart(4)}  ${menu.label}${menu.isVisible === false ? "  (hidden)" : ""}`));

  if (unlisted.length > 0) {
    print(`Tabs not in the list, placed just before Settings: ${unlisted.join(", ")}`);
  }
  print(`${dryRun ? "Would change" : "Changed"} the order of ${changed} menu(s).${dryRun ? " Run again without DRY_RUN to apply." : ""}`);
})();
