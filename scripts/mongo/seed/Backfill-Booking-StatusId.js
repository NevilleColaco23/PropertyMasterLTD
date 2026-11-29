// ============================================================================
// BACKFILL: give existing bookings a statusId (and a status name where it is missing)
// ----------------------------------------------------------------------------
// New bookings get both `status` and `statusId` from the API. Bookings made before that have only the name
// (or no status at all). This fills in the id from the name, using the BookingStatuses master data
// (run Seed-BookingStatuses.js first).
//
//   status "confirmed", missing or empty   -> statusId ...021 (and status "confirmed" when it was missing/empty)
//   status "checkedin" / "checkin"         -> statusId ...022
//   status "checkedout" / "checkout"       -> statusId ...023
//   status "cancelled" / "canceled"        -> statusId ...024
//
// The status NAME is never changed when it is already there, even the old seeded spellings. Anything else
// is left alone and listed, so a typo is noticed rather than guessed at.   
//
// Safe to re-run: only bookings whose statusId is missing or different are touched.
//
// Run:      mongosh "<conn>/ListingDB" --file scripts/mongo/seed/Backfill-Booking-StatusId.js
// Preview:  mongosh "<conn>/ListingDB" --eval "globalThis.DRY_RUN=true" --file scripts/mongo/seed/Backfill-Booking-StatusId.js
// ============================================================================

const dryRun = (typeof globalThis.DRY_RUN !== "undefined") && globalThis.DRY_RUN;

const CONFIRMED = NumberLong("50000000000000021");
const CHECKED_IN = NumberLong("50000000000000022");
const CHECKED_OUT = NumberLong("50000000000000023");
const CANCELLED = NumberLong("50000000000000024");

// The master rows must exist, or the ids would point at nothing
const masterCount = db.BookingStatuses.countDocuments({ _id: { $in: [CONFIRMED, CHECKED_IN, CHECKED_OUT, CANCELLED] } });
if (masterCount !== 4) {
    print(`Only ${masterCount} of the 4 booking statuses exist in BookingStatuses. Run Seed-BookingStatuses.js first.`);
    quit(1);
}

print(dryRun ? "DRY RUN: nothing will be written.\n" : "");

function apply(label, filter, set) {
    const n = db.Bookings.countDocuments(filter);
    if (!dryRun && n > 0) db.Bookings.updateMany(filter, { $set: set });
    print(`${(dryRun ? "Would update" : "Updated").padEnd(13)} ${String(n).padStart(6)}  ${label}`);
}

// Names that are already there: only the id is added
apply("checkedin / checkin   -> checked in",  { status: { $in: ["checkedin", "checkin"] },   statusId: { $ne: CHECKED_IN } },  { statusId: CHECKED_IN });
apply("checkedout / checkout -> checked out", { status: { $in: ["checkedout", "checkout"] }, statusId: { $ne: CHECKED_OUT } }, { statusId: CHECKED_OUT });
apply("cancelled / canceled  -> cancelled",   { status: { $in: ["cancelled", "canceled"] },  statusId: { $ne: CANCELLED } },   { statusId: CANCELLED });
apply("confirmed             -> confirmed",   { status: "confirmed",                         statusId: { $ne: CONFIRMED } },   { statusId: CONFIRMED });

// No status at all: it reads as confirmed, so write that down (name and id)
apply("no status             -> confirmed",   { $or: [{ status: { $exists: false } }, { status: null }, { status: "" }] },
      { status: "confirmed", statusId: CONFIRMED });

// Anything else is left alone and listed
const known = ["confirmed", "checkedin", "checkin", "checkedout", "checkout", "cancelled", "canceled"];
const unknown = db.Bookings.aggregate([
    { $match: { status: { $exists: true, $nin: [...known, null, ""] } } },
    { $group: { _id: "$status", count: { $sum: 1 } } }
]).toArray();
if (unknown.length) {
    print("\nLeft alone (status name not recognised):");
    unknown.forEach(u => print(`  ${JSON.stringify(u._id)}  x${u.count}`));
}

const missing = db.Bookings.countDocuments({ statusId: { $exists: false } });
print(`\nBookings still without a statusId: ${missing}`);
