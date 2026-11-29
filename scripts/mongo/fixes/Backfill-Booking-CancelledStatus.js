// ============================================================================
// BACKFILL: give already-cancelled bookings a real status
// ----------------------------------------------------------------------------
// Before this change, cancelling a booking only set isConfirmed=false and pushed a
// "[CANCELLED] <reason>" line onto specialRequests, so cancelled bookings looked like
// "unconfirmed" ones. Cancelling now sets status="cancelled" (plus cancelledAt, cancelledBy,
// cancellationReason). This script converts the old cancellations to the new shape.
//
// It only touches bookings that have a "[CANCELLED]" note in specialRequests and no status
// of "cancelled" yet. The note is left in specialRequests (harmless) so nothing is lost.
//
// Run:      mongosh "<conn>/ListingDB" --file scripts/mongo/fixes/Backfill-Booking-CancelledStatus.js
// Preview:  mongosh "<conn>/ListingDB" --eval "globalThis.DRY_RUN=true" --file scripts/mongo/fixes/Backfill-Booking-CancelledStatus.js
// Safe to re-run.
// ============================================================================

const dryRun = (typeof globalThis.DRY_RUN !== "undefined") && globalThis.DRY_RUN;
const NOTE = /^\[CANCELLED\]\s*/;

const filter = {
    specialRequests: { $elemMatch: { $regex: "^\\[CANCELLED\\]" } },
    status: { $ne: "cancelled" }
};

const total = db.Bookings.countDocuments(filter);
print(`Bookings to convert: ${total}${dryRun ? " (dry run, nothing written)" : ""}`);

let converted = 0;
db.Bookings.find(filter).forEach(b => {
    const note = (b.specialRequests || []).find(s => typeof s === "string" && NOTE.test(s));
    const reason = note ? note.replace(NOTE, "").trim() : null;
    const set = { status: "cancelled", cancelledAt: b.lastModified || new Date() };
    if (reason) set.cancellationReason = reason;
    if (!dryRun) db.Bookings.updateOne({ _id: b._id }, { $set: set });
    converted++;
});

print(`${dryRun ? "Would convert" : "Converted"} ${converted} bookings.`);
