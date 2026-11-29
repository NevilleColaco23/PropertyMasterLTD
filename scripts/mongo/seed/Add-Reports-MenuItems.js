// Add-Reports-MenuItems.js
//
// Idempotent migration script: adds the Revenue, Occupancy, Arrivals & departures,
// Outstanding payments and Cancellations reports as sub-items of the "Reports"
// entry in the navigation Menus collection.
//
// Sub-items are shown to whoever can see the parent "Reports" menu, so no
// MenuPermissions documents are needed.
//
// Usage (mongosh):
//   mongosh "<connection string>" PropertyMaster Add-Reports-MenuItems.js
//
// Safe to run more than once: items that are already present are skipped.

const menus = db.getCollection("Menus");

const reportsMenu = menus.findOne({ label: "Reports" });
if (!reportsMenu) {
  print("ERROR: Could not find a Menus document with label 'Reports'. No changes made.");
  quit(1);
}

const newItems = [
  { subLabel: "Revenue", subPath: "/propertyLanding/reports/revenue" },
  { subLabel: "Occupancy", subPath: "/propertyLanding/reports/occupancy" },
  { subLabel: "Arrivals & departures", subPath: "/propertyLanding/reports/arrivals-departures" },
  { subLabel: "Outstanding payments", subPath: "/propertyLanding/reports/outstanding-payments" },
  { subLabel: "Cancellations", subPath: "/propertyLanding/reports/cancellations" },
];

const subItems = reportsMenu.subItems || [];

// A "Reports" menu that was a plain link to the bookings report becomes a dropdown whose
// first entry is that same report, so it stays reachable.
if (subItems.length === 0 && reportsMenu.path) {
  subItems.push({ subLabel: "Bookings report", subPath: reportsMenu.path, subOrder: 1 });
  print(`Moved the existing '${reportsMenu.path}' link into the dropdown as 'Bookings report'.`);
}

let nextOrder = subItems.reduce((max, s) => Math.max(max, s.subOrder ?? 0), 0) + 1;
let added = 0;

for (const item of newItems) {
  if (subItems.some(s => s.subPath === item.subPath || s.subLabel === item.subLabel)) {
    print(`'${item.subLabel}' is already in the Reports menu. Skipped.`);
    continue;
  }
  subItems.push({ ...item, subOrder: nextOrder++ });
  added++;
}

if (added === 0 && subItems.length === (reportsMenu.subItems || []).length) {
  print("No changes made.");
  quit(0);
}

const result = menus.updateOne(
  { _id: reportsMenu._id },
  { $set: { subItems: subItems, hasDropdown: true } }
);

print(`Added ${added} report(s). Matched: ${result.matchedCount}, Modified: ${result.modifiedCount}`);
