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

const DAY_MS = 86400000;
const CANCELLED = ["cancelled", "Cancelled", "canceled", "Canceled"];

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
