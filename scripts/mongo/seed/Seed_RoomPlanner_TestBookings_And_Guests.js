// ============================================================================
// SEED TEST DATA FOR THE ROOM PLANNER  (configurable)
// (Dashboard > Room Planner tab, "Room Occupancy Calendar")
// ----------------------------------------------------------------------------
// PURPOSE
//   Fills an empty / sparse Room Planner with realistic bookings so you can
//   test the page: bar colours, guest names, tooltips, drag/resize, month
//   navigation and responsive layout.
//
// WHAT IT DOES
//   1. Deletes dummy data from a previous run (only rows tagged with CONFIG.tag).
//   2. Finds the active rooms of the chosen propert(ies) in the `Room` collection.
//   3. Inserts dummy guests into `Guests`.
//   4. Inserts back-to-back bookings for every room into `Bookings` across the
//      month range you choose, skipping dates already taken by REAL bookings.
//   5. Optionally adds fixed bookings that cross month boundaries, to test the
//      "continues from previous / into next month" bar edges.
//
// WHAT IT DOES NOT DO
//   Does not touch rooms, properties, users, menus or any real booking/guest.
//   Does not drop any collection.
//
// SAFETY
//   Every inserted document carries  seedTag: CONFIG.tag.
//   Run only against a dev/test database - dummy bookings also show up in the
//   Bookings Report and dashboard counts until removed.
//
// HOW TO CONFIGURE (pick one)
//   A) Edit the defaults in CONFIG below, or
//   B) Override from the command line - only the keys you pass change:
//      mongosh "<conn>/ListingDB" --eval "globalThis.PLANNER_CONFIG={propertyIds:[2], monthsAfter:2, maxNights:10}" --file <this file>
//
// COMMON RECIPES
//   Default (all properties that have rooms, last/this/next month):
//      mongosh "<conn>/ListingDB" --file scripts/mongo/seed/Seed_RoomPlanner_TestBookings_And_Guests.js
//   Busy hotel, 3 months ahead:
//      --eval "globalThis.PLANNER_CONFIG={monthsAfter:3, maxGapDays:1, minNights:2}"
//   Quiet hotel:
//      --eval "globalThis.PLANNER_CONFIG={minGapDays:2, maxGapDays:8}"
//   Preview only (writes nothing):
//      --eval "globalThis.PLANNER_CONFIG={mode:'dryRun'}"
//   Remove all dummy data:
//      --eval "globalThis.PLANNER_CONFIG={mode:'clean'}"
//   Same removal by hand:
//      db.Bookings.deleteMany({ seedTag: "DUMMY_PLANNER" }); db.Guests.deleteMany({ seedTag: "DUMMY_PLANNER" });
// ============================================================================

// ---- CONFIG (defaults; PLANNER_CONFIG overrides any key) --------------------
const DEFAULTS = {
    mode: "seed",             // "seed" = insert data | "dryRun" = print what would happen | "clean" = only remove dummy data
    tag: "DUMMY_PLANNER",     // marker stored on every inserted document (used for cleanup / re-runs)
    cleanFirst: true,         // remove previous dummy data (same tag) before seeding

    propertyIds: null,        // null = every property that has active rooms; or e.g. [1] / [1, 2]
    roomLimit: null,          // null = all rooms; or a number to only seed the first N rooms per property
    roomNumbers: null,        // null = all rooms; or e.g. ["101","102"] to seed only these room numbers

    monthsBefore: 1,          // how many months before the current month get bookings (0 = none)
    monthsAfter: 1,           // how many months after the current month get bookings (0 = none)

    minNights: 1,             // shortest stay
    maxNights: 7,             // longest stay
    minGapDays: 0,            // min empty days between two stays in a room (0 = same-day turnover)
    maxGapDays: 3,            // max empty days between two stays (bigger = quieter hotel)

    // Relative likelihood of each status. Planner colours: confirmed/occupied = red, checkin = blue, checkout = orange.
    statusWeights: { confirmed: 3, checkin: 1, checkout: 1 },

    guestCount: 15,           // dummy guests to create (bookings pick from these)
    guestIdBase: 9000000,     // dummy guest IDs start at base+1 (high range so they never clash with real IDs)

    pricePerNightMin: 3000,   // totalAmount = nights x random price in this range
    pricePerNightMax: 8000,

    skipRealBookings: true,   // don't create dummy stays that overlap existing real bookings of the same room
    boundaryCases: true,      // add fixed bookings crossing month edges on the first room (needs monthsBefore>=1 and monthsAfter>=1)
    randomSeed: 42            // same number = same data every run; null = different data each run
};
const CONFIG = Object.assign({}, DEFAULTS, (typeof globalThis.PLANNER_CONFIG !== "undefined") ? globalThis.PLANNER_CONFIG : {});
print("Config: " + JSON.stringify(CONFIG));

// ---- Helpers ----------------------------------------------------------------
const DAY_MS = 86400000;
// Dates are UTC midnight so day columns line up whatever the browser's timezone.
const now = new Date();
const Y = now.getUTCFullYear(), M = now.getUTCMonth();
const day = (monthOffset, d) => new Date(Date.UTC(Y, M + monthOffset, d));

// Seeded random generator (reproducible) or Math.random when randomSeed is null.
let rs = CONFIG.randomSeed;
const rnd = (rs === null || rs === undefined)
    ? Math.random
    : () => (rs = (rs * 1664525 + 1013904223) % 4294967296) / 4294967296;
const randInt = (lo, hi) => lo + Math.floor(rnd() * (hi - lo + 1));
const pick = arr => arr[Math.floor(rnd() * arr.length)];
const pickWeighted = weights => {
    const entries = Object.entries(weights);
    let r = rnd() * entries.reduce((s, e) => s + e[1], 0);
    for (const [k, w] of entries) { if ((r -= w) < 0) return k; }
    return entries[0][0];
};

if (CONFIG.minNights > CONFIG.maxNights || CONFIG.minGapDays > CONFIG.maxGapDays) {
    print("Invalid config: min values must not exceed max values."); quit(1);
}

// ---- Step 1: clean up previous run ------------------------------------------
const TAG = CONFIG.tag;
if (CONFIG.mode !== "dryRun" && (CONFIG.cleanFirst || CONFIG.mode === "clean")) {
    const b = db.Bookings.deleteMany({ seedTag: TAG }).deletedCount;
    const g = db.Guests.deleteMany({ seedTag: TAG }).deletedCount;
    print(`Removed previous dummy data: ${b} bookings, ${g} guests`);
}
if (CONFIG.mode === "clean") { print("Clean mode: done."); quit(0); }

// ---- Step 2: find rooms, grouped by property ---------------------------------
// The API accepts PascalCase and camelCase field names, so we do too.
const roomFilter = { $and: [{ $or: [{ Active: true }, { isActive: true }] }] };
if (CONFIG.propertyIds) {
    roomFilter.$and.push({ $or: [{ PropertyId: { $in: CONFIG.propertyIds } }, { propertyId: { $in: CONFIG.propertyIds } }] });
}
const roomsByProperty = {};   // propertyId -> [roomNumber, ...]
db.Room.find(roomFilter).forEach(r => {
    const pid = r.PropertyId ?? r.propertyId;
    const rn = String(r.roomNumber ?? r.RoomNumber);
    if (pid === undefined || !rn || rn === "undefined") return;
    if (CONFIG.roomNumbers && !CONFIG.roomNumbers.includes(rn)) return;
    (roomsByProperty[pid] = roomsByProperty[pid] || []).push(rn);
});
Object.keys(roomsByProperty).forEach(pid => {
    roomsByProperty[pid].sort();
    if (CONFIG.roomLimit) roomsByProperty[pid] = roomsByProperty[pid].slice(0, CONFIG.roomLimit);
});
const propertyKeys = Object.keys(roomsByProperty);
if (propertyKeys.length === 0) {
    print("No active rooms found for the chosen filter. Check CONFIG.propertyIds / roomNumbers."); quit(1);
}
propertyKeys.forEach(pid => print(`Property ${pid}: ${roomsByProperty[pid].length} rooms (${roomsByProperty[pid].join(", ")})`));

// ---- Step 3: dummy guests ----------------------------------------------------
// The planner shows guest names via a join Bookings.guestId -> Guests.guestId.
const firstNames = ["Aarav", "Priya", "Rohan", "Emily", "Liam", "Sofia", "Hiroshi", "Fatima", "Lucas", "Ananya", "Noah", "Chloe", "Mohammed", "Isabella", "Daniel", "Meera", "Oliver", "Zara"];
const lastNames = [["Sharma", "India"], ["Nair", "India"], ["Mehta", "India"], ["Carter", "United Kingdom"], ["O'Connor", "Ireland"], ["Rossi", "Italy"], ["Tanaka", "Japan"], ["Al-Mansoori", "UAE"], ["Martin", "France"], ["Iyer", "India"], ["Williams", "United States"], ["Dubois", "France"], ["Khan", "India"], ["Garcia", "Spain"], ["Fernandes", "India"]];
const guests = [];
for (let i = 0; i < CONFIG.guestCount; i++) {
    const fn = firstNames[i % firstNames.length];
    const [ln, nat] = lastNames[(i * 7 + Math.floor(i / firstNames.length)) % lastNames.length];
    guests.push({
        guestId: NumberLong(CONFIG.guestIdBase + i + 1),
        firstName: fn,
        lastName: ln,
        email: `${fn.toLowerCase()}.${ln.toLowerCase().replace(/[^a-z]/g, "")}${i + 1}@example.com`,
        phoneNumber: `+91-98${String(10000000 + i * 137).slice(0, 8)}`,
        nationality: nat,
        createdDate: new Date(),
        lastModified: new Date(),
        isActive: true,
        seedTag: TAG
    });
}

// ---- Step 4: generate bookings ------------------------------------------------
const rangeStart = day(-CONFIG.monthsBefore, 1).getTime();
const rangeEnd = day(CONFIG.monthsAfter + 1, 0).getTime();    // last day of the final month
print(`Date range: ${new Date(rangeStart).toISOString().slice(0, 10)} to ${new Date(rangeEnd).toISOString().slice(0, 10)}`);

// Real (non-dummy) bookings in range, keyed "propertyId|roomNumber", used to avoid overlaps.
const realByRoom = {};
if (CONFIG.skipRealBookings) {
    db.Bookings.find({
        seedTag: { $ne: TAG },
        checkInDate: { $lte: new Date(rangeEnd) },
        checkOutDate: { $gte: new Date(rangeStart) }
    }, { propertyId: 1, roomNumber: 1, checkInDate: 1, checkOutDate: 1 }).forEach(b => {
        const k = `${b.propertyId}|${b.roomNumber}`;
        (realByRoom[k] = realByRoom[k] || []).push([b.checkInDate.getTime(), b.checkOutDate.getTime()]);
    });
}
const overlapsReal = (key, from, to) => (realByRoom[key] || []).some(([a, b]) => from <= b && to >= a);

const docs = [];
let n = 1;
const makeBooking = (pid, roomNumber, guest, checkIn, checkOut, status, id) => ({
    bookingId: id || `DUMMY-${String(n++).padStart(4, "0")}`,
    propertyId: NumberInt(pid),            // Int32, as the planner query expects
    roomNumber: roomNumber,                // the planner matches bars to rows by room number
    guestId: guest.guestId,
    checkInDate: checkIn,
    checkOutDate: checkOut,
    status: status,
    numberOfGuests: randInt(1, 3),
    totalAmount: Math.round((checkOut - checkIn) / DAY_MS) * randInt(CONFIG.pricePerNightMin, CONFIG.pricePerNightMax),
    createdDate: new Date(),
    seedTag: TAG
});

propertyKeys.forEach(pid => {
    const roomNumbers = roomsByProperty[pid];
    const boundaryRoom = (CONFIG.boundaryCases && CONFIG.monthsBefore >= 1 && CONFIG.monthsAfter >= 1) ? roomNumbers[0] : null;

    roomNumbers.forEach(roomNumber => {
        // Fixed month-boundary bookings replace the random ones on the first room:
        //   SPAN-PREV: starts last month, ends this month  -> bar "continues from previous month"
        //   MID:       fully inside this month             -> normal bar
        //   SPAN-NEXT: starts this month, ends next month  -> bar "continues into next month"
        if (roomNumber === boundaryRoom) {
            docs.push(
                makeBooking(pid, roomNumber, guests[0], day(-1, 27), day(0, 3), "confirmed", `DUMMY-P${pid}-SPAN-PREV`),
                makeBooking(pid, roomNumber, guests[1 % guests.length], day(0, 10), day(0, 14), "checkin", `DUMMY-P${pid}-MID`),
                makeBooking(pid, roomNumber, guests[0], day(0, 27), day(1, 4), "confirmed", `DUMMY-P${pid}-SPAN-NEXT`)
            );
            return;
        }

        // Back-to-back stays with random length and gap until the end of the range.
        let cursor = rangeStart + randInt(0, CONFIG.maxGapDays) * DAY_MS;
        while (cursor <= rangeEnd) {
            const nights = randInt(CONFIG.minNights, CONFIG.maxNights);
            const from = cursor, to = cursor + nights * DAY_MS;
            if (!overlapsReal(`${pid}|${roomNumber}`, from, to)) {
                docs.push(makeBooking(pid, roomNumber, pick(guests), new Date(from), new Date(to), pickWeighted(CONFIG.statusWeights)));
            }
            cursor = to + randInt(CONFIG.minGapDays, CONFIG.maxGapDays) * DAY_MS;
        }
    });
});

// ---- Step 5: write (or just report) -------------------------------------------
const byStatus = docs.reduce((acc, d) => (acc[d.status] = (acc[d.status] || 0) + 1, acc), {});
print(`Prepared ${guests.length} guests and ${docs.length} bookings. By status: ${JSON.stringify(byStatus)}`);

if (CONFIG.mode === "dryRun") {
    print("Dry run: nothing was written. Sample booking:");
    printjson(docs[0]);
    quit(0);
}

db.Guests.insertMany(guests);
db.Bookings.insertMany(docs);
print(`Inserted ${guests.length} guests and ${docs.length} bookings.`);
print("Done. Refresh the Room Planner (Refresh button; < > arrows for other months).");
