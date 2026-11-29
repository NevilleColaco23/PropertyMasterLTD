// Adds the "Needs confirmation" widget to the WidgetLibrary so it shows up in the dashboard's Add Widget picker.
// Safe to re-run: it upserts on WidgetId.
//
//   mongosh "<connection-string>/ListingDB" --file scripts/mongo/seed/Add-NeedsConfirmationWidget.js
//
// The widget itself is built into the app (widgetType "needs-confirmation"); this document only makes it selectable.
// It lists bookings saved with isConfirmed:false (quick bookings from the Room Planner), soonest check-in first.

const WIDGET_ID = "needs-confirmation";

const result = db.WidgetLibrary.updateOne(
    { WidgetId: WIDGET_ID },
    {
        $set: {
            WidgetId: WIDGET_ID,
            WidgetType: "needs-confirmation",
            Name: "Needs Confirmation",
            Description: "Bookings saved without being confirmed (e.g. quick bookings), soonest check-in first. Click one to complete and confirm it.",
            Icon: "pending_actions",
            Category: "Bookings",
            DefaultSettings: { limit: 8 },
            DefaultSize: { width: 4, height: 4 },
            MinSize: { width: 3, height: 3 },
            MaxSize: { width: 12, height: 8 },
            RequiredPermissions: [],
            IsActive: true
        },
        $setOnInsert: { CreatedAt: new Date() }
    },
    { upsert: true }
);

print(result.upsertedCount ? "Added the Needs Confirmation widget." : "Needs Confirmation widget already existed; updated it.");
