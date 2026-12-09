// ONE script for the dashboard widget library: registers every widget listed in WIDGETS below.
// Safe to re-run: each widget is upserted on its WidgetId, so existing ones are updated and new ones added.
//
//   mongosh "<connection-string>/ListingDB" --file scripts/mongo/seed/Seed-WidgetLibrary.js
//
// To add a widget: add one entry to WIDGETS (copy the template at the bottom of the list), then re-run this script.
// There is no API method per widget; the app has one universal endpoint,
//   GET Dashboard/widgets/{widgetId}/data
// which runs the widget's "DataSource" stored in the WidgetLibrary.
//
// DataSource:
//   Collection    collection to read
//   Match         filter: which documents count (this is the widget's "check")
//   Sort          order of the rows
//   ItemPipeline  aggregation stages that shape each returned row (run after the limit)
// Tokens usable as string values anywhere in Match / ItemPipeline:
//   "@today"        today's date (UTC midnight)
//   "@propertyIds"  the property ids selected in the app; a condition using it is dropped when none are selected
// Not allowed in a DataSource (the API refuses it): $out, $merge, $function, $accumulator, $where.
//
// WidgetType "data-list" = a list drawn entirely from this entry, no component to write. Add a "Display" block:
//   title     row title, e.g. "{guestName}"
//   lines     lines under the title; each is a list of parts joined with " · ", e.g. [["Room {roomNumber}", "leaves {checkOutDate|date}"]]
//             a part whose field is empty is left out. Formats: |date |datetime |money |number |list
//   badge     pill on the right: { field, kind: "until" (Today / In 3d / Overdue 2d) | "since" (3d ago) | "text" }
//   summary   header subtitle "{total} one|many", e.g. { one: "guest", many: "guests" }
//   empty, emptyIcon   what to show when there are no rows
//   color     badge/icon colour;  rowRoute  page a row opens;  link  { label, route, queryParams } in the header

const DAY_MS = 86400000;
const CANCELLED = ["cancelled", "Cancelled", "canceled", "Canceled"];
const NOT_CANCELLED_OR_DONE = [...CANCELLED, "checkedin", "checkin", "checkedout"];

// Shared pieces for booking lists: the guest's name from the Guests collection
const GUEST_LOOKUP = { $lookup: { from: "Guests", localField: "guestId", foreignField: "guestId", as: "guest" } };
const GUEST_NAME = {
    $trim: {
        input: {
            $concat: [
                { $ifNull: [{ $arrayElemAt: ["$guest.firstName", 0] }, ""] },
                " ",
                { $ifNull: [{ $arrayElemAt: ["$guest.lastName", 0] }, ""] }
            ]
        }
    }
};
const BOOKING_ROW = "/propertyLanding/bookingsReport/edit/{bookingId}";

const WIDGETS = [

    // Bookings saved with isConfirmed:false (quick bookings from the Room Planner) whose stay has not ended and that
    // are not cancelled, soonest check-in first. Row click opens the Edit & confirm screen.
    {
        WidgetId: "needs-confirmation",
        WidgetType: "needs-confirmation",          // must match a widget component the app knows how to draw
        Name: "Needs Confirmation",
        Description: "Bookings saved without being confirmed (e.g. quick bookings), soonest check-in first. Click one to complete and confirm it.",
        Icon: "pending_actions",
        Category: "Bookings",
        DefaultSettings: { limit: 8 },
        DefaultSize: { width: 4, height: 4 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 8 },
        RequiredPermissions: [],
        IsActive: true,
        DataSource: {
            Collection: "Bookings",
            Match: {
                isConfirmed: false,
                checkOutDate: { $gte: "@today" },                       // stays that already ended are history, not a to-do
                status: { $nin: CANCELLED },
                Status: { $nin: CANCELLED },
                propertyId: { $in: "@propertyIds" }
            },
            Sort: { checkInDate: 1 },                                   // most urgent first, overdue on top
            ItemPipeline: [
                { $lookup: { from: "Guests", localField: "guestId", foreignField: "guestId", as: "guest" } },
                {
                    $project: {
                        _id: 0,
                        bookingId: 1,
                        roomNumber: 1,
                        propertyId: 1,
                        checkInDate: 1,
                        checkOutDate: 1,
                        guestName: {
                            $trim: {
                                input: {
                                    $concat: [
                                        { $ifNull: [{ $arrayElemAt: ["$guest.firstName", 0] }, ""] },
                                        " ",
                                        { $ifNull: [{ $arrayElemAt: ["$guest.lastName", 0] }, ""] }
                                    ]
                                }
                            }
                        },
                        nights: { $toInt: { $divide: [{ $subtract: ["$checkOutDate", "$checkInDate"] }, DAY_MS] } },
                        // negative = the guest should already have arrived
                        daysUntilCheckIn: { $toInt: { $divide: [{ $subtract: ["$checkInDate", "@today"] }, DAY_MS] } }
                    }
                }
            ]
        }
    },

    // Guests due to check in: stays that have started (or start today) and not ended, not yet checked in or cancelled.
    // Anyone who should already have arrived but hasn't shows as overdue. Row click opens the Check in form.
    {
        WidgetId: "arrivals-today",
        WidgetType: "arrivals-today",              // must match a widget component the app knows how to draw
        Name: "Arrivals Today",
        Description: "Guests due to check in today (and anyone who should already have arrived). Click one to check them in.",
        Icon: "login",
        Category: "Bookings",
        DefaultSettings: { limit: 8 },
        DefaultSize: { width: 4, height: 4 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 8 },
        RequiredPermissions: [],
        IsActive: true,
        DataSource: {
            Collection: "Bookings",
            Match: {
                checkInDate: { $lte: "@today" },
                checkOutDate: { $gt: "@today" },
                status: { $nin: [...CANCELLED, "checkedin", "checkedout"] },
                Status: { $nin: [...CANCELLED, "checkedin", "checkedout"] },
                propertyId: { $in: "@propertyIds" }
            },
            Sort: { checkInDate: 1 },                                   // longest overdue first
            ItemPipeline: [
                { $lookup: { from: "Guests", localField: "guestId", foreignField: "guestId", as: "guest" } },
                {
                    $project: {
                        _id: 0,
                        bookingId: 1,
                        roomNumber: 1,
                        propertyId: 1,
                        checkInDate: 1,
                        checkOutDate: 1,
                        isConfirmed: 1,
                        guestName: {
                            $trim: {
                                input: {
                                    $concat: [
                                        { $ifNull: [{ $arrayElemAt: ["$guest.firstName", 0] }, ""] },
                                        " ",
                                        { $ifNull: [{ $arrayElemAt: ["$guest.lastName", 0] }, ""] }
                                    ]
                                }
                            }
                        },
                        nights: { $toInt: { $divide: [{ $subtract: ["$checkOutDate", "$checkInDate"] }, DAY_MS] } },
                        // 0 = due today, negative = should already have arrived
                        daysUntilCheckIn: { $toInt: { $divide: [{ $subtract: ["$checkInDate", "@today"] }, DAY_MS] } }
                    }
                }
            ]
        }
    },

    // Guests in the house who are due to leave: check-out is today (or already past) and they haven't been checked out.
    // Overdue means they are still in the house after their booked check-out. Row click opens the Check out form.
    {
        WidgetId: "departures-today",
        WidgetType: "departures-today",            // must match a widget component the app knows how to draw
        Name: "Departures Today",
        Description: "Guests due to check out today (and anyone still in the house past their check-out date). Click one to check them out.",
        Icon: "logout",
        Category: "Bookings",
        DefaultSettings: { limit: 8 },
        DefaultSize: { width: 4, height: 4 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 8 },
        RequiredPermissions: [],
        IsActive: true,
        DataSource: {
            Collection: "Bookings",
            Match: {
                status: { $in: ["checkedin", "checkin"] },              // "checkin" is what seeded data uses
                checkOutDate: { $lte: "@today" },
                propertyId: { $in: "@propertyIds" }
            },
            Sort: { checkOutDate: 1 },                                  // longest overdue first
            ItemPipeline: [
                { $lookup: { from: "Guests", localField: "guestId", foreignField: "guestId", as: "guest" } },
                {
                    $project: {
                        _id: 0,
                        bookingId: 1,
                        roomNumber: 1,
                        propertyId: 1,
                        checkInDate: 1,
                        checkOutDate: 1,
                        guestName: {
                            $trim: {
                                input: {
                                    $concat: [
                                        { $ifNull: [{ $arrayElemAt: ["$guest.firstName", 0] }, ""] },
                                        " ",
                                        { $ifNull: [{ $arrayElemAt: ["$guest.lastName", 0] }, ""] }
                                    ]
                                }
                            }
                        },
                        nights: { $toInt: { $divide: [{ $subtract: ["$checkOutDate", "$checkInDate"] }, DAY_MS] } },
                        // 0 = leaves today, negative = should already have left
                        daysUntilCheckOut: { $toInt: { $divide: [{ $subtract: ["$checkOutDate", "@today"] }, DAY_MS] } }
                    }
                }
            ]
        }
    },

    // ---- Generic list widgets (WidgetType "data-list": the Display block says how rows look) ---------------------

    // Guests checked in right now, soonest departure first. The badge counts down to check-out.
    {
        WidgetId: "in-house-guests",
        WidgetType: "data-list",
        Name: "In-House Guests",
        Description: "Guests checked in right now, with their room and when they leave. Click one to open the booking.",
        Icon: "hotel",
        Category: "Bookings",
        DefaultSettings: { limit: 10 },
        DefaultSize: { width: 4, height: 5 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 10 },
        RequiredPermissions: [],
        IsActive: true,
        DataSource: {
            Collection: "Bookings",
            Match: { status: { $in: ["checkedin", "checkin"] }, propertyId: { $in: "@propertyIds" } },
            Sort: { checkOutDate: 1 },
            ItemPipeline: [
                GUEST_LOOKUP,
                { $project: { _id: 0, bookingId: 1, roomNumber: 1, numberOfGuests: 1, checkInDate: 1, checkOutDate: 1, guestName: GUEST_NAME } }
            ]
        },
        Display: {
            title: "{guestName}",
            lines: [["Room {roomNumber}", "{numberOfGuests} guests", "leaves {checkOutDate|date}"]],
            badge: { field: "checkOutDate", kind: "until" },
            summary: { one: "guest in house", many: "guests in house" },
            empty: "Nobody is checked in.", emptyIcon: "hotel",
            color: "#0f766e",
            rowRoute: BOOKING_ROW,
            link: { label: "Open checked-in bookings", route: "/propertyLanding/bookingsReport", queryParams: { confirmation: "checkedin" } }
        }
    },

    // Bookings arriving after today and within the next 7 days (today's arrivals are on Arrivals Today), soonest first.
    {
        WidgetId: "upcoming-arrivals",
        WidgetType: "data-list",
        Name: "Upcoming Arrivals",
        Description: "Guests arriving in the next 7 days (after today), soonest first, so you can prepare rooms. Click one to open the booking.",
        Icon: "flight_land",
        Category: "Bookings",
        DefaultSettings: { limit: 10 },
        DefaultSize: { width: 4, height: 5 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 10 },
        RequiredPermissions: [],
        IsActive: true,
        DataSource: {
            Collection: "Bookings",
            Match: {
                checkInDate: { $gt: "@today" },
                $expr: { $lte: ["$checkInDate", { $add: ["@today", 7 * DAY_MS] }] },
                status: { $nin: NOT_CANCELLED_OR_DONE },
                Status: { $nin: NOT_CANCELLED_OR_DONE },
                propertyId: { $in: "@propertyIds" }
            },
            Sort: { checkInDate: 1 },
            ItemPipeline: [
                GUEST_LOOKUP,
                {
                    $project: {
                        _id: 0, bookingId: 1, roomNumber: 1, numberOfGuests: 1, checkInDate: 1, checkOutDate: 1, guestName: GUEST_NAME,
                        confirmation: { $cond: [{ $eq: ["$isConfirmed", false] }, "unconfirmed", ""] },
                        nights: { $toInt: { $divide: [{ $subtract: ["$checkOutDate", "$checkInDate"] }, DAY_MS] } }
                    }
                }
            ]
        },
        Display: {
            title: "{guestName}",
            lines: [["Room {roomNumber}", "{checkInDate|date} – {checkOutDate|date}", "{nights} nights", "{confirmation}"]],
            badge: { field: "checkInDate", kind: "until" },
            summary: { one: "arrival this week", many: "arrivals this week" },
            empty: "No arrivals in the next 7 days.", emptyIcon: "event_available",
            color: "#2563eb",
            rowRoute: BOOKING_ROW
        }
    },

    // Bookings cancelled in the last 14 days, most recent first, with the reason when one was given.
    {
        WidgetId: "recent-cancellations",
        WidgetType: "data-list",
        Name: "Recent Cancellations",
        Description: "Bookings cancelled in the last 14 days, newest first, with the stay dates and the reason given.",
        Icon: "event_busy",
        Category: "Bookings",
        DefaultSettings: { limit: 10 },
        DefaultSize: { width: 4, height: 5 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 10 },
        RequiredPermissions: [],
        IsActive: true,
        DataSource: {
            Collection: "Bookings",
            Match: {
                status: { $in: CANCELLED },
                $expr: { $gte: ["$cancelledAt", { $subtract: ["@today", 14 * DAY_MS] }] },
                propertyId: { $in: "@propertyIds" }
            },
            Sort: { cancelledAt: -1 },
            ItemPipeline: [
                GUEST_LOOKUP,
                { $project: { _id: 0, bookingId: 1, roomNumber: 1, checkInDate: 1, checkOutDate: 1, cancelledAt: 1, cancellationReason: 1, guestName: GUEST_NAME } }
            ]
        },
        Display: {
            title: "{guestName}",
            lines: [["Room {roomNumber}", "was {checkInDate|date} – {checkOutDate|date}"], ["{cancellationReason}"]],
            badge: { field: "cancelledAt", kind: "since" },
            summary: { one: "cancellation in 14 days", many: "cancellations in 14 days" },
            empty: "No cancellations in the last 14 days.", emptyIcon: "event_available",
            color: "#b42318",
            rowRoute: BOOKING_ROW,
            link: { label: "Open cancelled bookings", route: "/propertyLanding/bookingsReport", queryParams: { confirmation: "cancelled" } }
        }
    },

    // Guests arriving today or in the next 3 days, or in the house, who asked for something (special requests or room preferences).
    {
        WidgetId: "special-requests",
        WidgetType: "data-list",
        Name: "Special Requests",
        Description: "Guests in the house or arriving in the next 3 days who have special requests or room preferences, so nothing is missed.",
        Icon: "room_service",
        Category: "Bookings",
        DefaultSettings: { limit: 10 },
        DefaultSize: { width: 4, height: 5 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 10 },
        RequiredPermissions: [],
        IsActive: true,
        DataSource: {
            Collection: "Bookings",
            Match: {
                $or: [
                    { "specialRequests.0": { $exists: true } },
                    { roomPreferences: { $nin: [null, ""] } }
                ],
                checkOutDate: { $gt: "@today" },
                $expr: { $lte: ["$checkInDate", { $add: ["@today", 3 * DAY_MS] }] },
                status: { $nin: [...CANCELLED, "checkedout"] },
                Status: { $nin: [...CANCELLED, "checkedout"] },
                propertyId: { $in: "@propertyIds" }
            },
            Sort: { checkInDate: 1 },
            ItemPipeline: [
                GUEST_LOOKUP,
                {
                    $project: {
                        _id: 0, bookingId: 1, roomNumber: 1, specialRequests: 1, roomPreferences: 1, guestName: GUEST_NAME,
                        stay: { $cond: [{ $in: ["$status", ["checkedin", "checkin"]] }, "in house", ""] },
                        // only for guests not checked in yet, so an in-house guest doesn't get an "Overdue" badge
                        arrives: { $cond: [{ $in: ["$status", ["checkedin", "checkin"]] }, null, "$checkInDate"] }
                    }
                }
            ]
        },
        Display: {
            title: "{guestName}",
            lines: [["Room {roomNumber}", "{stay}"], ["{specialRequests|list}"], ["Prefers: {roomPreferences}"]],
            badge: { field: "arrives", kind: "until" },
            summary: { one: "guest with requests", many: "guests with requests" },
            empty: "No special requests for the next 3 days.", emptyIcon: "room_service",
            color: "#9333ea",
            rowRoute: BOOKING_ROW
        }
    },

    // ---- Staff widgets -------------------------------------------------------------------------------------------
    // These have no DataSource: staff names are only for people with Staff access, so they read GET Staff/dashboard,
    // which checks the Staff menu permission and the user's properties (the generic widget endpoint doesn't).
    // All three are drawn by the same component (app/src/app/widgets/staff-widget).

    // Active staff grouped by their shift (Morning, Afternoon, Evening, Night, ... then "No shift"), with name and job.
    {
        WidgetId: "staff-shifts",
        WidgetType: "staff-shifts",
        Name: "Staff by Shift",
        Description: "Active staff grouped by shift (Morning, Night, On-Call...), with their position and department. Filter to one shift.",
        Icon: "schedule",
        Category: "Staff",
        DefaultSettings: {},
        DefaultSize: { width: 4, height: 5 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 10 },
        RequiredPermissions: [],
        IsActive: true
    },

    // Headcount: active / inactive, how the team is spread across shifts, staff per department, and anyone without a shift.
    {
        WidgetId: "staff-overview",
        WidgetType: "staff-overview",
        Name: "Team Overview",
        Description: "Active staff, shift coverage, headcount per department, and how many have no shift set.",
        Icon: "groups",
        Category: "Staff",
        DefaultSettings: {},
        DefaultSize: { width: 4, height: 5 },
        MinSize: { width: 3, height: 4 },
        MaxSize: { width: 12, height: 10 },
        RequiredPermissions: [],
        IsActive: true
    },

    // Active staff hired in the last 90 days, or with a hire date still to come, newest first.
    {
        WidgetId: "staff-new-starters",
        WidgetType: "staff-new-starters",
        Name: "New Starters",
        Description: "Staff who joined in the last 90 days or are about to start, with their job and shift.",
        Icon: "person_add",
        Category: "Staff",
        DefaultSettings: {},
        DefaultSize: { width: 4, height: 4 },
        MinSize: { width: 3, height: 3 },
        MaxSize: { width: 12, height: 8 },
        RequiredPermissions: [],
        IsActive: true
    },

    // The signed-in user's own last 50 actions, newest first, grouped by day. No DataSource: the component reads
    // GET activity/widget?count=50, which only ever returns the caller's own activity (and no IP addresses).
    {
        WidgetId: "activity-log",
        WidgetType: "activity-log",
        Name: "My Activity Log",
        Description: "Your last 50 actions: what you did, when, and whether it worked.",
        Icon: "receipt_long",
        Category: "Activity",
        DefaultSettings: {},
        DefaultSize: { width: 6, height: 6 },
        MinSize: { width: 4, height: 4 },
        MaxSize: { width: 12, height: 12 },
        RequiredPermissions: [],
        IsActive: true
    },

    // ---- TEMPLATE: copy, fill in, add above this comment --------------------------------------------------------
    // After adding a widget here, ALSO describe it in the Dashboard Help: add an entry to WIDGET_GUIDE in
    // app/src/app/dashboard/dashboard-help/dashboard-help.content.ts (a backend test fails until you do).
    // {
    //     WidgetId: "my-widget",                 // unique; the app asks the API for GET Dashboard/widgets/my-widget/data
    //     WidgetType: "my-widget",               // must match a widget component in the app
    //     Name: "My Widget",
    //     Description: "What staff see in the Add Widget picker.",
    //     Icon: "star",                          // a Material icon name
    //     Category: "Bookings",
    //     DefaultSettings: { limit: 8 },
    //     DefaultSize: { width: 4, height: 4 }, MinSize: { width: 3, height: 3 }, MaxSize: { width: 12, height: 8 },
    //     RequiredPermissions: [],
    //     IsActive: true,
    //     DataSource: { Collection: "Bookings", Match: { }, Sort: { }, ItemPipeline: [ ] }
    // },
];

// ---- runner -----------------------------------------------------------------------------------------------------
const REQUIRED = ["WidgetId", "WidgetType", "Name", "Icon", "Category", "DefaultSize", "MinSize", "MaxSize"];
let added = 0, updated = 0;

WIDGETS.forEach(w => {
    const missing = REQUIRED.filter(k => w[k] === undefined || w[k] === null || w[k] === "");
    if (missing.length) { print(`SKIPPED ${w.WidgetId || "(no   WidgetId)"}: missing ${missing.join(", ")}`); return; }
    if (w.DataSource && !w.DataSource.Collection) { print(`SKIPPED ${w.WidgetId}: DataSource.Collection is required`); return; }

    const res = db.WidgetLibrary.updateOne(
        { WidgetId: w.WidgetId },
        { $set: w, $setOnInsert: { CreatedAt: new Date() } },
        { upsert: true }
    );
    if (res.upsertedCount) { added++; print(`+ added    ${w.WidgetId}`); }
    else { updated++; print(`~ updated  ${w.WidgetId}`); }
});

print(`\nWidget library: ${added} added, ${updated} updated (${WIDGETS.length} in this script).`);
