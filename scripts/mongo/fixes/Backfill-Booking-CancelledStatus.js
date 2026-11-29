// ============================================================================
// BACKFILL: give already-cancelled bookings a real status
// ----------------------------------------------------------------------------
// Before the `status` field existed, cancelling a booking only set isConfirmed=false and pushed a
// "[CANCELLED] <reason>" line onto specialRequests, so cancelled bookings looked like
// "unconfirmed" ones. Cancelling now sets status="cancelled" (plus cancelledAt, cancelledBy,
// cancellationReason). This script converts the old cancellations to the new shape.
//
// It only converts bookings that
//   - have a "[CANCELLED]" note in specialRequests,
//   - are still isConfirmed:false (what the old cancel left behind), and
//   - are not already status "cancelled".
//
// A booking that was cancelled and then re-confirmed on the Edit screen has isConfirmed:true but keeps
// the old note. It is NOT cancelled, so it is skipped and listed so you can check it.
// The note is left in specialRequests (harmless) so nothing is lost.
//
// Run:      mongosh "<conn>/ListingDB" --file scripts/mongo/fixes/Backfill-Booking-CancelledStatus.js
// Preview:  mongosh "<conn>/ListingDB" --eval "globalThis.DRY_RUN=true" --file scripts/mongo/fixes/Backfill-Booking-CancelledStatus.js
// Safe to re-run.
// ============================================================================

const dryRun = (typeof globalThis.DRY_RUN !== "undefined") && globalThis.DRY_RUN;
const NOTE = /^\[CANCELLED\]\s*/;

const withNote = { specialRequests: { $elemMatch: { $regex: "^\\[CANCELLED\\]" } } };
const filter = { ...withNote, isConfirmed: false, status: { $ne: "cancelled" } };

// Cancelled once, then confirmed again: leave alone, but report.
db.Bookings.find({ ...withNote, isConfirmed: true, status: { $ne: "cancelled" } }, { bookingId: 1 })
    .forEach(b => print(`Skipped (re-confirmed after a cancel note): ${b.bookingId}`));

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
