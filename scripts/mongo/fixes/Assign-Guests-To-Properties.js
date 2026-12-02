// Assign-Guests-To-Properties.js
//
// Every guest now belongs to exactly ONE property: the propertyId on the guest document (Guests collection).
// The app only shows a guest for, and only lets it be booked at, that property. This script gives every
// existing guest a propertyId:
//
//   - A guest whose bookings (and existing propertyId, if any) are all at one property gets that property.
//   - A guest used by 2+ properties is split: the original keeps its existing propertyId, or else the property
//     with most of its bookings; every other property gets its own COPY of the guest (a new guestId, a
//     copiedFromGuestId pointing at the original) and that property's bookings are pointed at the copy.
//     Photos and identity documents are not copied: they stay with the original guest, so one hotel's uploads
//     are never shown to another hotel.
//   - A guest with no bookings and no propertyId (an orphan) is given ORPHAN_PROPERTY_ID.
//
// By default it only REPORTS what it would do. Nothing changes until you set APPLY = true, and APPLY also needs
// ORPHAN_PROPERTY_ID when there are orphans (the property they should go to).
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, the shell inside MongoDB Compass:
//   use ListingDB
//   then paste this whole file and press Enter                        (report only)
//   var ORPHAN_PROPERTY_ID = 1          // the property orphan guests go to
//   var APPLY = true
//   then paste this whole file again and press Enter                  (makes the changes)
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" ListingDB Assign-Guests-To-Properties.js
//   mongosh "<connection string>" --eval "var APPLY=true; var ORPHAN_PROPERTY_ID=1" ListingDB Assign-Guests-To-Properties.js
//
// Everything runs inside one function, so pasting it again in the same shell is fine. Safe to run more than once:
// guests that already have their single property are left alone.

(function () {
  const apply = typeof APPLY !== "undefined" && APPLY === true;
  const orphanProperty = typeof ORPHAN_PROPERTY_ID === "undefined" ? null : ORPHAN_PROPERTY_ID;
  print(`Database: ${db.getName()}  ${apply ? "(APPLY: making changes)" : "(REPORT ONLY: nothing is changed; set  var APPLY = true  to apply)"}`);

  const guests = db.getCollection("Guests");
  const bookings = db.getCollection("Bookings");
  const properties = db.getCollection("Property");

  // Ids may be stored as int, double or Long (mongosh returns Long as an object with toNumber())
  const num = (v) => (v !== null && v !== undefined && typeof v.toNumber === "function") ? v.toNumber() : Number(v);
  const isNum = (v) => v !== null && v !== undefined && typeof v !== "string" && typeof v !== "boolean" && Number.isFinite(num(v));

  // Bookings per guest per property: { guestId: { propertyId: count } }
  const usage = {};
  bookings.aggregate([
    { $match: { guestId: { $exists: true }, propertyId: { $exists: true } } },
    { $group: { _id: { g: "$guestId", p: "$propertyId" }, n: { $sum: 1 } } },
  ]).forEach((r) => {
    if (!isNum(r._id.g) || !isNum(r._id.p)) return;
    const g = String(num(r._id.g));
    (usage[g] = usage[g] || {})[num(r._id.p)] = r.n;
  });

  const all = guests.find({ guestId: { $exists: true } }).toArray();
  const plan = { keep: 0, set: [], split: [], orphans: [] };

  all.forEach((guest) => {
    const gid = num(guest.guestId);
    const counts = usage[String(gid)] || {};
    const own = isNum(guest.propertyId) ? num(guest.propertyId) : null;
    const used = new Set(Object.keys(counts).map(Number));
    if (own !== null) used.add(own);

    if (used.size === 0) { plan.orphans.push(guest); return; }

    // Home property: its existing one, else where most of its bookings are (lowest id on a tie)
    const home = own !== null ? own
      : [...used].sort((a, b) => (counts[b] || 0) - (counts[a] || 0) || a - b)[0];
    const others = [...used].filter((p) => p !== home);

    if (others.length === 0) {
      if (own === home) plan.keep++; else plan.set.push({ guest, home });
    } else {
      plan.split.push({ guest, home, others });
    }
  });

  const name = (g) => `${g.firstName || ""} ${g.lastName || ""}`.trim() || "(no name)";
  print(`Guests: ${all.length}. Already on their one property: ${plan.keep}. ` +
        `To set: ${plan.set.length}. Used by several properties (to copy): ${plan.split.length}. Orphans: ${plan.orphans.length}.`);
  plan.split.forEach((s) => print(`  Guest ${s.guest.guestId} ${name(s.guest)}: stays at property ${s.home}; copied for ${s.others.join(", ")}`));
  if (plan.orphans.length) {
    print(`  Orphans (no bookings, no property): ${plan.orphans.slice(0, 20).map((g) => `${g.guestId} ${name(g)}`).join("; ")}` +
          (plan.orphans.length > 20 ? ` … and ${plan.orphans.length - 20} more` : ""));
  }

  if (!apply) return;

  if (plan.orphans.length > 0) {
    if (orphanProperty === null) {
      print("ERROR: there are orphan guests. Set  var ORPHAN_PROPERTY_ID = <property id>  first. No changes made.");
      return;
    }
    if (!properties.findOne({ _id: orphanProperty })) {
      print(`ERROR: no property with id ${orphanProperty} in the Property collection. No changes made.`);
      return;
    }
  }

  const now = new Date();

  // 1. Guests used by one property
  plan.set.forEach(({ guest, home }) =>
    guests.updateOne({ _id: guest._id }, { $set: { propertyId: NumberInt(home), lastModified: now } }));

  // 2. Guests used by several properties: the original keeps one, each other property gets a copy
  let nextGuestId = all.reduce((m, g) => (isNum(g.guestId) ? Math.max(m, num(g.guestId)) : m), 0);
  let copies = 0, bookingsMoved = 0;
  plan.split.forEach(({ guest, home, others }) => {
    guests.updateOne({ _id: guest._id }, { $set: { propertyId: NumberInt(home), lastModified: now } });
    others.forEach((p) => {
      const copy = Object.assign({}, guest);
      delete copy._id;
      delete copy.photoFileId;              // the photo file belongs to the original guest
      copy.guestId = NumberLong(++nextGuestId);
      copy.propertyId = NumberInt(p);
      copy.copiedFromGuestId = guest.guestId;
      copy.lastModified = now;
      guests.insertOne(copy);
      copies++;
      const moved = bookings.updateMany({ guestId: guest.guestId, propertyId: p }, { $set: { guestId: copy.guestId } });
      bookingsMoved += moved.modifiedCount;
      print(`  Copied guest ${guest.guestId} ${name(guest)} for property ${p} as guest ${copy.guestId} (${moved.modifiedCount} booking(s) moved).`);
    });
  });

  // 3. Orphans
  plan.orphans.forEach((guest) =>
    guests.updateOne({ _id: guest._id }, { $set: { propertyId: NumberInt(orphanProperty), lastModified: now } }));

  guests.createIndex({ propertyId: 1, guestId: 1 });

  const left = guests.countDocuments({ guestId: { $exists: true }, propertyId: { $exists: false } });
  print(`Done. Set: ${plan.set.length}. Copies made: ${copies} (bookings moved: ${bookingsMoved}). ` +
        `Orphans assigned to property ${orphanProperty}: ${plan.orphans.length}. Guests still without a property: ${left}.`);
})();
