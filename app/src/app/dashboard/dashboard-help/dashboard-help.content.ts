import { WidgetLibraryItem } from '../../models/dashboard.models';

/**
 * The text of the Dashboard help. It is data (not markup) so it is easy to keep up to date and to test:
 * add or change a section or a widget description here.
 *
 * KEEP THIS UP TO DATE: when a new widget (or dashboard template) is added, add its entry to WIDGET_GUIDE below; when a new
 * button or dashboard feature is added, add it to the "What each button does" table or to a section. A backend test
 * (WidgetHelpGuideTests) fails if a widget in scripts/mongo/seed/Seed-WidgetLibrary.js has no entry here.
 */

export interface HelpTable {
  headers: string[];
  rows: string[][];
}

export interface HelpSection {
  id: string;
  title: string;
  icon: string;
  summary?: string;
  steps?: string[];
  bullets?: string[];
  table?: HelpTable;
  note?: string;
}

/** What we know about a widget beyond its one-line library description. */
export interface WidgetGuideEntry {
  /** The widget's id in the widget library */
  id: string;
  name: string;
  /** The kind of widget (kpi-card, list, chart, calendar, ...) */
  type: string;
  category: string;
  icon: string;
  purpose: string;
  howTo: string[];
}

export type WidgetStatus = 'on-dashboard' | 'available' | 'not-in-library';

/** One widget as shown in the help: the guide text joined with what is live in the widget library. */
export interface WidgetGuideItem {
  id: string;
  name: string;
  type: string;
  category: string;
  icon: string;
  purpose: string;
  howTo: string[];
  /** Default size in grid squares, when the widget is in the library */
  size: string;
  status: WidgetStatus;
}

export const HELP_SECTIONS: HelpSection[] = [
  {
    id: 'overview',
    title: 'What the dashboard is',
    icon: 'dashboard',
    summary:
      'The Dashboard tab is your home page: a grid of widgets that show live numbers, charts and lists about your ' +
      'properties. You can keep several dashboards (for example one for the front desk and one for management) and ' +
      'switch between them. Dashboards belong to the user who saved them, so what you set up here is yours.',
    bullets: [
      'Widgets show data for the properties you have selected in the property selection.',
      'The Dashboard tab sits next to Room Planner and Team Feed at the top of the page.',
      'Quick actions above the tabs stay at the top of the screen as you scroll, and take you straight to New Booking, the Room Planner, the Bookings Report and the Team Feed.',
      'Nothing changes on the dashboard until you press Customize, so you cannot move or remove a widget by accident.'
    ]
  },
  {
    id: 'controls',
    title: 'What each button does',
    icon: 'touch_app',
    summary: 'The buttons in the header of the Dashboard tab. Some only appear in certain situations, as noted.',
    table: {
      headers: ['Button', 'What it does', 'When you see it'],
      rows: [
        ['Dashboard (drop-down)', 'Switches between your saved dashboards. The first entry, "Create New Dashboard", starts a new layout.', 'Always'],
        ['Customize / Exit Edit', 'Turns edit mode on or off. Edit mode is where you move, resize, add and remove widgets.', 'Always'],
        ['Save', 'Saves your changes to the dashboard you are editing. A new dashboard that has no name yet asks for one. A dot on the button means there are unsaved changes.', 'Edit mode. Greyed out until you change something'],
        ['Save As', 'Saves what you see as a new dashboard under a name you choose (and optionally as your default). The original stays as it was.', 'Edit mode, and also when a saved dashboard is selected'],
        ['Cancel', 'Leaves edit mode and throws away changes you have not saved. It asks first if there are any.', 'Edit mode'],
        ['Revert', 'Puts the dashboard back to how it was when you last saved or started editing. You stay in edit mode. It asks first.', 'Edit mode. Enabled after you change something'],
        ['Add Widget', 'Opens the widget picker so you can add a widget.', 'Edit mode'],
        ['Star', 'Makes this dashboard your default, the one that opens first.', 'A saved dashboard that is not already the default is selected, and you are not editing'],
        ['Bin', 'Deletes the selected dashboard. It asks first.', 'You are not editing and have more than one dashboard. You cannot delete your only dashboard'],
        ['Standard / Transparent', 'Changes the theme of the whole app, for you only. It is also on your profile page.', 'Next to the quick actions, when you are not editing'],
        ['Background', 'Chooses the picture behind the pages: one of the app\'s own, or a photo you upload. Only you see it.', 'The Transparent theme is on, and you are not editing'],
        ['Tiled dashboard', 'Shows the widgets as flat Windows-style tiles. Your widgets and their places stay the same.', 'The Transparent theme is on, and you are not editing'],
        ['Help', 'Opens this guide.', 'Always']
      ]
    }
  },
  {
    id: 'modify',
    title: 'How to modify a dashboard',
    icon: 'edit',
    steps: [
      'Choose the dashboard you want to change in the Dashboard drop-down.',
      'Press Customize. A grid appears, and every widget gets a close (X) button and a grip icon at its top.',
      'To move a widget, drag it by the grip icon. Other widgets shift out of the way, and gaps close up on their own.',
      'To resize a widget, drag any edge or corner of it. The dashboard is 12 columns wide, so a widget can be at most 12 columns wide.',
      'To add a widget press Add Widget, and to remove one press the X on it (both are explained below).',
      'Press Save to keep your changes. Use Save As instead to keep them as a separate, new dashboard.',
      'Press Exit Edit when you are done. If you have unsaved changes it asks what to do with them.'
    ],
    note:
      'Nothing is kept until you press Save. Cancel, and leaving edit mode, discard unsaved changes (after asking). ' +
      'Revert goes back to the last saved version without leaving edit mode.'
  },
  {
    id: 'new-dashboard',
    title: 'How to add a new dashboard',
    icon: 'add_circle',
    summary: 'There are two ways, depending on whether you want to start fresh or build on one you already have.',
    steps: [
      'Starting fresh: open the Dashboard drop-down and choose "Create New Dashboard". You get a starter set of widgets.',
      'Press Customize and arrange the widgets the way you want. Add and remove widgets as needed.',
      'Press Save. Because the dashboard is new it asks for a name. Tick "make default" if you want it to open first.',
      'Building on an existing one: select that dashboard, press Save As (it is also in edit mode), enter a new name and save. You get a copy to change, and the original is untouched.'
    ],
    note: 'The first dashboard you ever save becomes your default automatically.'
  },
  {
    id: 'add-widget',
    title: 'How to add a widget',
    icon: 'widgets',
    steps: [
      'Press Customize, then Add Widget.',
      'In the picker, search by name, description or category, or use the category chips (All, KPI, Analytics, Bookings, Staff, Activity...). Each chip shows how many widgets it has.',
      'Click the widget you want. It is placed in the next free space at its normal size.',
      'Drag it by the grip icon to where you want it, and resize it from its edges if needed.',
      'Press Save to keep it.'
    ],
    bullets: [
      'Widgets are listed in alphabetical order. One that is already on the dashboard has an "Added" tag and cannot be added twice.',
      'The picker lists the widgets in the widget library. If one you expect is missing, see "Widget missing from the picker" below.'
    ]
  },
  {
    id: 'remove-widget',
    title: 'How to remove a widget',
    icon: 'delete_outline',
    steps: [
      'Press Customize.',
      'Press the X at the top of the widget.',
      'Press Save. The widget is gone from that dashboard.'
    ],
    note: 'Removing a widget only takes it off the dashboard. No data is deleted, and you can add it back at any time.'
  },
  {
    id: 'default',
    title: 'Your default dashboard',
    icon: 'star',
    summary:
      'The default dashboard is the one that opens when you come to the Dashboard tab. It is marked with a star and a ' +
      '"Default" label in the drop-down. To change it, select another dashboard (not in edit mode) and press the star button.'
  },
  {
    id: 'widgets',
    title: 'The widgets and what they are for',
    icon: 'apps',
    summary:
      'Every widget you can use is listed here, with what it is for and how to use it. The list comes from your widget ' +
      'library, so a widget added by an administrator shows up here by itself.'
  },
  {
    id: 'other-tabs',
    title: 'The other tabs',
    icon: 'tab',
    bullets: [
      'Room Planner: a calendar of every room. Click an empty day to see the room, create a booking or block it for maintenance. Click or right-click a booking to open it, check a guest in or out, undo that, or cancel it. The Room Planner has its own Help button with the full guide.',
      'Team Feed: posts and updates from your team. A number on the tab shows how many posts you have not seen yet.',
      'Bookings Report: the full list of bookings, with filters for Arriving today, Needs confirmation, Checked in, Checked out and Cancelled. Open it from Quick actions or from a widget\'s More details.'
    ]
  },
  {
    id: 'tips',
    title: 'Problems and tips',
    icon: 'help_outline',
    table: {
      headers: ['What you see', 'What to do'],
      rows: [
        ['The page stays on "Loading dashboard..."', 'Reload the page. If it keeps happening, tell your administrator.'],
        ['I cannot see the dashboards I made before', 'Dashboards belong to the user who saved them. Check that you are signed in as the same user.'],
        ['My changes disappeared', 'Changes are only kept when you press Save. Cancel and Exit Edit throw away unsaved changes.'],
        ['A widget shows "Loading data..." for a long time, or an error', 'Use the refresh icon on the widget, or "Try again" if it is shown.'],
        ['I cannot delete a dashboard', 'You must always keep at least one. Create another dashboard first, then delete the one you do not need.'],
        ['Widget missing from the picker', 'The picker lists the widgets in the widget library. Ask an administrator to add it (see "For administrators").'],
        ['A number differs from a report', 'Widgets use the properties you have selected. Check the property selection first.'],
        ['A staff widget says "You need access to Staff"', 'Staff widgets show staff only to people who can open Staff Master. Ask an administrator to give you the Staff menu in Menu Access Management.'],
        ['Someone is under "No shift"', 'Their shift is empty in Staff Master. Open Staff Master (the arrow icon on the widget), edit them and pick a shift.']
      ]
    }
  },
  {
    id: 'admin',
    title: 'For administrators',
    icon: 'admin_panel_settings',
    summary: 'Which widgets exist is decided by the WidgetLibrary collection in the database, not by the dashboard page.',
    bullets: [
      'To add the widgets that are defined in the repository (for example Needs Confirmation, Arrivals Today, Departures Today and the Staff widgets), run scripts/mongo/seed/Seed-WidgetLibrary.js against the database. It is safe to run again.',
      'The Staff widgets (Staff by Shift, Team Overview, New Starters) only show staff to users with the Staff menu in Menu Access Management, and only for their own properties, the same as Staff Master.',
      'To add another widget of an existing kind, add an entry to that script and run it again. The script explains the format at the top.',
      'A simple list widget (like In-House Guests or Recent Cancellations) needs no developer: give it WidgetType "data-list", a DataSource that picks the rows, and a Display block that says what each row shows.',
      'A new kind of widget (one that looks or behaves differently) needs a developer to build it. The library entry only describes it.',
      'To hide a widget from the picker, set IsActive to false on its library entry. Dashboards that already contain it keep showing it.'
    ]
  }
];

export const CATEGORY_ORDER = ['KPI', 'Analytics', 'Bookings', 'Staff', 'Activity'];

/** The widgets in the repository, with what each is for. */
export const WIDGET_GUIDE: WidgetGuideEntry[] = [
  {
    id: 'total-properties', name: 'Total Properties', type: 'kpi-card', category: 'KPI', icon: 'apartment',
    purpose: 'The number of active properties, with a trend arrow comparing it to last month.',
    howTo: ['Press the refresh icon on the card to reload the number.', 'The "More details" link is not connected to a report yet.']
  },
  {
    id: 'total-rooms', name: 'Total Rooms', type: 'kpi-card', category: 'KPI', icon: 'hotel',
    purpose: 'The number of active rooms across your properties.',
    howTo: ['Press the refresh icon on the card to reload the number.', 'The "More details" link is not connected to a report yet.']
  },
  {
    id: 'bookings-today', name: 'Bookings Today', type: 'kpi-card', category: 'KPI', icon: 'event_available',
    purpose: 'How many bookings were made today, compared with yesterday.',
    howTo: ['"More details" opens the Bookings Report for today.', 'It counts bookings by the day they were made, not the day the guest arrives.']
  },
  {
    id: 'occupancy-rate', name: 'Occupancy Rate', type: 'kpi-card', category: 'KPI', icon: 'pie_chart',
    purpose: 'The share of your rooms that are occupied tonight, compared with the same day last week.',
    howTo: ['Press the refresh icon on the card to reload the number.', 'Cancelled bookings are not counted.']
  },
  {
    id: 'revenue-chart', name: 'Booking Trends', type: 'chart', category: 'Analytics', icon: 'show_chart',
    purpose: 'Bookings over time as a chart, so you can see whether things are picking up or slowing down.',
    howTo: [
      'Use the period menu on the widget to choose Last 7 Days, Last 30 Days, Last 90 Days (weekly) or Last 6 Months (monthly).',
      '"More details" opens the Bookings Report for the period you are looking at.'
    ]
  },
  {
    id: 'recent-activity', name: 'Recent Bookings / Recent Activity', type: 'list', category: 'Bookings', icon: 'list',
    purpose: 'A short list that switches between the latest bookings and the latest activity in the system.',
    howTo: [
      'Use the arrows in the widget header to switch between Recent Bookings and Recent Activity.',
      '"More details" opens the Bookings Report when you are on Recent Bookings.'
    ]
  },
  {
    id: 'booking-calendar', name: 'Booking Calendar', type: 'calendar', category: 'Bookings', icon: 'calendar_month',
    purpose: 'A month calendar of check-ins, check-outs and occupied rooms, so you can see what is coming up.',
    howTo: ['Click a day to open the Bookings Report for that day.', 'Use the arrows to move between months.']
  },
  {
    id: 'activity-stream', name: 'Activity Stream', type: 'activity-stream', category: 'Activity', icon: 'history',
    purpose: 'Your own recent activity in the system: sign-ins, the records you created, changed or deleted, exports and guest documents you opened.',
    howTo: ['Use the period buttons (for example Today or Yesterday) to show one period. Click the same button again to clear it.', 'It refreshes by itself about once a minute.']
  },
  {
    id: 'activity-log', name: 'My Activity Log', type: 'activity-log', category: 'Activity', icon: 'receipt_long',
    purpose: 'Your own last 50 actions, newest first and grouped by day: bookings made, moved or cancelled, records you changed, exports, guest documents you opened and sign-ins.',
    howTo: [
      'Booking actions name the booking, its guest and room, and list what changed underneath: the old value crossed out, the new one in green.',
      'Click a booking row to open that booking.',
      'Hover over the time to see the full date and time.',
      'A red "Failed" label marks something that was tried but did not go through, for example a check-in with details missing or a room move onto a booked room. The reason is shown underneath.',
      'Only your own actions are shown. Opening lists and pages is not logged, so it does not appear here.',
      'Press the refresh icon to load your latest actions.'
    ]
  },
  {
    id: 'needs-confirmation', name: 'Needs Confirmation', type: 'needs-confirmation', category: 'Bookings', icon: 'pending_actions',
    purpose: 'Bookings saved without being confirmed (for example quick bookings from the Room Planner), soonest arrival first.',
    howTo: [
      'Click a booking to open it, complete the missing details and confirm it.',
      'A red "Overdue" label means the guest should already have arrived.',
      '"View in report" opens the Bookings Report with the Needs confirmation filter.'
    ]
  },
  {
    id: 'arrivals-today', name: 'Arrivals Today', type: 'arrivals-today', category: 'Bookings', icon: 'login',
    purpose: 'Guests due to check in today, plus anyone who should already have arrived and has not.',
    howTo: [
      'Click a guest to open the Check in form, fill in their details and ID, and check them in.',
      'Once checked in, they leave this list.',
      'Early check-in asks you to confirm it, and a stay that has ended cannot be checked in.'
    ]
  },
  {
    id: 'departures-today', name: 'Departures Today', type: 'departures-today', category: 'Bookings', icon: 'logout',
    purpose: 'Guests in the house who are due to leave today, plus anyone still in after their check-out date.',
    howTo: [
      'Click a guest to open the Check out form. It shows the bill and lets you take a payment.',
      'Leaving with a balance due, or before the booked date, asks you to confirm it.',
      'Once checked out, they leave this list.'
    ]
  },
  {
    id: 'in-house-guests', name: 'In-House Guests', type: 'data-list', category: 'Bookings', icon: 'hotel',
    purpose: 'Every guest checked in right now, with their room, how many guests and when they leave. Soonest departure first.',
    howTo: [
      'The label on the right counts down to check-out: Today, Tomorrow, In 3d. A red "Overdue" label means they are past their check-out date.',
      'Click a guest to open the booking.',
      'The arrow icon opens the Bookings Report filtered to checked-in bookings.'
    ]
  },
  {
    id: 'upcoming-arrivals', name: 'Upcoming Arrivals', type: 'data-list', category: 'Bookings', icon: 'flight_land',
    purpose: 'Guests arriving in the next 7 days (after today), soonest first, so rooms and staff can be ready. Arrivals for today are on Arrivals Today.',
    howTo: [
      'Each row shows the room, stay dates and number of nights. "unconfirmed" means the booking still needs confirming.',
      'Click a guest to open the booking.'
    ]
  },
  {
    id: 'recent-cancellations', name: 'Recent Cancellations', type: 'data-list', category: 'Bookings', icon: 'event_busy',
    purpose: 'Bookings cancelled in the last 14 days, newest first, with the stay dates and the cancellation reason when one was given.',
    howTo: [
      'The label shows how long ago it was cancelled.',
      'Click one to open the booking. The arrow icon opens the Bookings Report filtered to cancelled bookings.'
    ]
  },
  {
    id: 'special-requests', name: 'Special Requests', type: 'data-list', category: 'Bookings', icon: 'room_service',
    purpose: 'Guests in the house, or arriving in the next 3 days, who have special requests or room preferences, so nothing is missed.',
    howTo: [
      'Each row lists the requests and any room preference. "in house" means the guest is already checked in.',
      'For guests not yet checked in, the label shows when they arrive.',
      'Click a guest to open the booking and see or change the requests.'
    ]
  },
  {
    id: 'staff-shifts', name: 'Staff by Shift', type: 'staff-shifts', category: 'Staff', icon: 'schedule',
    purpose: 'Your active staff grouped by the shift set in Staff Master (Morning, Afternoon, Evening, Night, On-Call and any other), with the position and department of each person.',
    howTo: [
      'Use the chips at the top to show one shift, for example Night before the night handover. "All" shows every shift.',
      'People with no shift set are listed under "No shift" at the end. Set their shift in Staff Master.',
      'The arrow icon opens Staff Master. Only staff of the selected properties are shown.',
      'Shows the shift each person usually works, not a dated rota: it does not know who is off today.'
    ]
  },
  {
    id: 'staff-overview', name: 'Team Overview', type: 'staff-overview', category: 'Staff', icon: 'groups',
    purpose: 'The size and shape of your team: active and inactive staff, how they are spread across shifts, and headcount per department.',
    howTo: [
      'The coloured bar shows shift coverage. Hover a segment to see the shift and how many people are on it.',
      '"Without a shift" turns amber when someone has no shift set; a warning icon marks the departments they are in.',
      'Inactive staff are counted but not included in the shifts or departments.'
    ]
  },
  {
    id: 'staff-new-starters', name: 'New Starters', type: 'staff-new-starters', category: 'Staff', icon: 'person_add',
    purpose: 'Staff who joined in the last 90 days, or who have a hire date still to come, newest first.',
    howTo: [
      'A green label shows how long ago they started; a blue "Starts in" label means they have not started yet.',
      'Hover the label to see the exact hire date.',
      'It uses the hire date in Staff Master. Someone with no hire date does not appear.'
    ]
  }
];

/** What to say about a library widget we have no written guide for, by the kind of widget it is. */
const TYPE_GUIDE: Record<string, string> = {
  'kpi-card': 'A single key number with a trend, refreshed with the icon on the card.',
  chart: 'A chart. Use its period menu to change the time range.',
  list: 'A short list of recent items.',
  calendar: 'A calendar of upcoming dates.',
  'activity-stream': 'A live stream of recent activity.',
  'activity-log': 'Your own latest actions, grouped by day.',
  'data-list': 'A short list of records. Click a row to open it, and use the refresh icon to update it.'
};

function sizeText(w?: { width: number; height: number }): string {
  return w ? `${w.width} wide x ${w.height} tall` : '';
}

/**
 * Every widget for the help: the ones in the live widget library (with the written guide when there is one), then the
 * documented widgets that are not in the library, flagged so people know to ask for them.
 */
export function buildWidgetGuide(library: WidgetLibraryItem[], addedWidgetIds: string[]): WidgetGuideItem[] {
  const guideById = new Map(WIDGET_GUIDE.map(g => [g.id, g]));
  const added = new Set(addedWidgetIds);
  const items: WidgetGuideItem[] = [];
  const seen = new Set<string>();

  for (const w of library) {
    const guide = guideById.get(w.widgetId);
    seen.add(w.widgetId);
    items.push({
      id: w.widgetId,
      name: w.name || guide?.name || w.widgetId,
      type: w.widgetType,
      category: w.category || guide?.category || 'Other',
      icon: w.icon || guide?.icon || 'widgets',
      purpose: guide?.purpose || w.description || TYPE_GUIDE[w.widgetType] || 'No description yet.',
      howTo: guide?.howTo ?? [],
      size: sizeText(w.defaultSize),
      status: added.has(w.widgetId) ? 'on-dashboard' : 'available'
    });
  }

  for (const g of WIDGET_GUIDE) {
    if (seen.has(g.id)) continue;
    items.push({
      id: g.id, name: g.name, type: g.type, category: g.category, icon: g.icon,
      purpose: g.purpose, howTo: g.howTo, size: '',
      status: added.has(g.id) ? 'on-dashboard' : 'not-in-library'
    });
  }

  const rank = (c: string) => {
    const i = CATEGORY_ORDER.indexOf(c);
    return i === -1 ? CATEGORY_ORDER.length : i;
  };
  return items.sort((a, b) => rank(a.category) - rank(b.category) || a.name.localeCompare(b.name));
}

/** All the words in a section, for searching. */
export function sectionText(s: HelpSection): string {
  return [
    s.title, s.summary ?? '', ...(s.steps ?? []), ...(s.bullets ?? []), s.note ?? '',
    ...(s.table ? [...s.table.headers, ...s.table.rows.flat()] : [])
  ].join(' ');
}

export function widgetText(w: WidgetGuideItem): string {
  return [w.name, w.category, w.type, w.purpose, ...w.howTo].join(' ');
}

/** True when every word typed appears somewhere in the text (case does not matter). An empty search matches everything. */
export function matchesQuery(text: string, query: string): boolean {
  const words = query.toLowerCase().split(/\s+/).filter(w => w.length > 0);
  const haystack = text.toLowerCase();
  return words.every(w => haystack.includes(w));
}
