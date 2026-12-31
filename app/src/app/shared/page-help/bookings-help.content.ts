import { HelpSection } from '../../dashboard/dashboard-help/dashboard-help.content';
import { HelpGuideData } from '../help-guide-dialog/help-guide-dialog.component';

/**
 * Help texts of the booking pages and the reports.
 * KEEP THIS UP TO DATE: when a button, filter or step on one of these pages changes, update its text here.
 */

export const BOOKINGS_REPORT_HELP: HelpGuideData = {
  title: 'Bookings Report help',
  subtitle: 'How to find bookings, check guests in and out, and export the list.',
  searchExample: 'check in',
  sections: [
    {
      id: 'overview', title: 'What this page is', icon: 'list_alt',
      summary: 'Every booking of the properties you have selected, in one list. You can search and filter it, act on a single booking, or download the list.'
    },
    {
      id: 'find', title: 'How to find a booking', icon: 'search',
      bullets: [
        'The buttons above the list show all bookings, only those arriving today (or overdue) and still waiting for check-in, only those that need confirmation, or only checked in, checked out or cancelled ones.',
        'Search bookings narrows the list as you type.',
        'Booking date from / to filters by the date the booking was made, not by the stay dates. Clear dates removes it.',
        'Click a column heading to sort by it.',
        'Click a Booking ID to see the booking details, or a Guest ID to open that guest in Guest Master.'
      ],
      note: 'If you came here from a dashboard widget, a filter may already be on. It is shown above the list, and the X next to it clears it.'
    },
    {
      id: 'actions', title: 'What each row button does', icon: 'touch_app',
      table: {
        headers: ['Button', 'What it does', 'When you see it'],
        rows: [
          ['View details', 'Opens the booking details.', 'Always'],
          ['Check in', 'Opens the check-in form.', 'The guest has not checked in, and the booking is not cancelled'],
          ['Check out', 'Opens the check-out form.', 'The guest is checked in'],
          ['Undo', 'Takes back the last check-in or check-out. It asks first.', 'The guest is checked in or checked out'],
          ['Edit booking', 'Opens the booking to change the guest details, price and payment, or to confirm it.', 'Always'],
          ['Cancel booking', 'Asks for a reason, then cancels the booking and frees the room. This cannot be undone.', 'The guest has not checked in, and the booking is not already cancelled']
        ]
      },
      note: 'Bookings are never deleted. A cancelled one stays in the list with its reason and history.'
    },
    {
      id: 'access', title: 'I only see View details', icon: 'visibility',
      summary: 'Changing bookings needs write access to the Bookings Report. With read access you can search, open and export bookings, but New Booking and the other row buttons are not shown. An administrator sets this in Menu Access Mapping.'
    },
    {
      id: 'columns', title: 'Choose columns and export', icon: 'view_column',
      bullets: [
        'Columns lets you hide columns and change their order. Reset brings back the standard set.',
        'Export CSV downloads every booking that matches your filters, not only the page you see, with the columns you have on screen.'
      ]
    },
    {
      id: 'new', title: 'How to add a booking', icon: 'add_circle',
      steps: ['Press New Booking.', 'Go through the steps: stay, room, guest and payment.', 'Press Save booking.']
    }
  ]
};

export const NEW_BOOKING_HELP: HelpGuideData = {
  title: 'New Booking help',
  subtitle: 'How to go through the steps, and what happens to an unfinished booking.',
  searchExample: 'draft',
  sections: [
    {
      id: 'steps', title: 'How to make a booking', icon: 'event_available',
      steps: [
        'Stay: pick the check-in and check-out dates (or a quick length) and the number of adults and children.',
        'Room: click a free room. Hover over a room to see its status.',
        'Guest: type at least 2 characters of the name, phone or email and pick the guest from the list.',
        'Payment: check the rate, total and tax, then choose the payment status and booking source. Requests and notes are optional.',
        'Press Save booking, on the last step or in the summary.'
      ],
      note: 'If something is missing when you save, the page takes you to the step that needs it.'
    },
    {
      id: 'access', title: 'The form is not shown', icon: 'visibility',
      summary: 'Changing bookings needs write access to the Bookings Report. With read access this page shows a message instead of the form. An administrator sets this in Menu Access Mapping.'
    },
    {
      id: 'guest', title: 'Guest details', icon: 'badge',
      summary: 'When you pick a guest, their details are filled in from Guest Master. Highlighted fields are not on their record yet. Whatever you enter is saved to the guest.',
      note: 'The guest has to exist first. If they are not in the list, add them in Guest Master.'
    },
    {
      id: 'price', title: 'How the price works', icon: 'payments',
      bullets: [
        'The rate per night comes from the room, and the total is the rate times the number of nights.',
        'You can type your own total. The wand button puts the suggested total back.',
        'Tax is entered by hand and is added to the total price.'
      ]
    },
    {
      id: 'draft', title: 'Drafts', icon: 'history',
      bullets: [
        'Your progress is saved as a draft in this browser while you type.',
        'If you leave, the page offers to resume the draft next time.',
        'Start over clears the form and deletes the draft.',
        'Signing out deletes your drafts from this browser. If your session only expires, they are kept.'
      ]
    },
    {
      id: 'documents', title: 'Documents', icon: 'upload_file',
      summary: 'Files added on the Documents step are saved to the guest when you save the booking. You find them in Guest Master, on the guest\'s Documents tab.',
      bullets: [
        'PDF, JPEG, PNG and WebP work, up to 5 MB each. Choose the document type before you add the file.',
        'The page shows whether each file was saved. If one was not, press Try again before you leave the page.',
        'You need edit access to Guest Master. Without it the booking is saved, but the files are not.',
        'Files are not kept in a draft, so add them again when you resume one.'
      ],
      note: 'The demo guest cannot upload documents, so this step is not shown in the demo.'
    },
    {
      id: 'after', title: 'After saving', icon: 'check_circle',
      bullets: [
        'Download PDF gives you the booking as a file.',
        'Email booking to sends it to the address you enter. The demo guest cannot send email.',
        'Mark as confirmed, in the summary, decides whether the booking is saved as confirmed or still needs confirmation.'
      ]
    }
  ]
};

export const EDIT_BOOKING_HELP: HelpGuideData = {
  title: 'Edit Booking help',
  subtitle: 'How to complete, confirm or change a booking.',
  searchExample: 'confirm',
  sections: [
    {
      id: 'confirm', title: 'How to confirm a booking', icon: 'task_alt',
      steps: [
        'Fill in what the checklist on the side still shows as open: guest name, phone or email, total price, payment status and booking source.',
        'Press Confirm booking. The button works once everything on the checklist is ticked.'
      ],
      note: 'Not ready yet? Save without confirming keeps what you entered and leaves the booking unconfirmed.'
    },
    {
      id: 'access', title: 'The fields are locked', icon: 'visibility',
      summary: 'Changing bookings needs write access to the Bookings Report. With read access you can see the details, but not save changes. An administrator sets this in Menu Access Mapping.'
    },
    {
      id: 'change', title: 'How to change a confirmed booking', icon: 'edit',
      steps: ['Change the guest details, price, payment, number of guests or special requests.', 'Press Save changes.']
    },
    {
      id: 'stay', title: 'Changing the room or dates', icon: 'swap_horiz',
      summary: 'The room and dates cannot be changed on this page. On the Room Planner, drag the booking to another room, or drag its ends to change the dates.'
    }
  ]
};

/** More sections of the Query Builder help, only for system admins: nobody else is told about this data. */
export const QUERY_BUILDER_ADMIN_HELP: HelpSection[] = [
  {
    id: 'admin-data', title: 'Users, menu access and activity', icon: 'admin_panel_settings',
    summary: 'Only system admins have this data. Whoever loses that right can no longer run, open or export these queries, also not saved ones.',
    bullets: [
      'It covers the whole system. The hotels you have selected do not narrow it, and a note above the results says so. To see one hotel, add a condition on the hotel. You can choose every hotel there, also deleted ones.',
      'Users: the accounts people log in with, not the staff. Hotels are those the account may use now. A user with two hotels is counted in both when you group by hotel.',
      'Menu access: one row for each permission. Permissions of deleted users or menus are left out. Counts today means the same as in the User Access Report: the permission is switched on and today is within its dates. For system admins the dates do not matter.',
      'Activity always has a period of at most 90 days. If you choose none, "in the last 7 days" is added as a condition, which you can change. The period applies to every row, also with Match any.',
      'Activity has no hotel when somebody signed in, or worked with more than one hotel selected. A condition on the hotel leaves those rows out.',
      'A sign-in is the action Create in the module Account. To find failed ones, use the condition: message is "Failed sign-in".',
      'What was typed in a failed sign-in is never shown, because it can be a password in the wrong box. The user is there only when the account exists.',
      'The Message column is not shown until you choose it. It can name guests, and it cannot be grouped.'
    ],
    note: 'Passwords, keys, codes, IP addresses, browsers and technical error texts are never available. The names of users and menus are not sent to the AI service, unless you type one in your sentence.'
  },
  {
    id: 'admin-days', title: 'Times and days of activity', icon: 'schedule',
    bullets: [
      'The column Time (UTC) shows world time. In Germany that is one hour less than on your clock in winter, and two hours less in summer.',
      'The days are UTC days too, in conditions and in groups. "Today" therefore begins at 1:00 in Germany in winter, and at 2:00 in summer. Just after midnight it still means the day before.',
      'A note above the results says which days were used.'
    ]
  }
];

export const QUERY_BUILDER_HELP: HelpGuideData = {
  title: 'Query Builder help',
  subtitle: 'How to ask your own question and read the answer.',
  searchExample: 'condition',
  sections: [
    {
      id: 'sentence', title: 'Ask in your own words', icon: 'chat',
      steps: [
        'Type what you want to see, in English or German, or click an example.',
        'Press Show, or Enter. The AI turns your sentence into choices, and the list appears.',
        'Check the line "Understood as". It says exactly what the list shows. If it is not what you meant, say it differently or press Change by hand.'
      ],
      bullets: [
        'Cancelled bookings and removed room blocks are left out unless you mention them or ask for a status. "Understood as" then says "status is not Cancelled" or "status is Active". To see them too, write "including cancelled" or "including removed", or remove that condition by hand.',
        'You can ask for only the first ones: "only show me 2 bookings of this month", "the 5 highest unpaid balances", "the last 10 bookings" or "top 3 sources by revenue". Without an order you get the newest records first.',
        'If a part could not be used, the page names it and waits. Show anyway leaves that part out, so the list can be longer than you expect, or have other rows.',
        'If you name a hotel that is not in your selection, you can add it with one button. This changes the selection for the whole app.',
        'Each sentence counts as one of your assistant messages for today, together with the chat. Sorting, changing the page and choices by hand do not count.',
        'If the assistant is not available or your messages are used up, you can still make all choices by hand.'
      ],
      note: 'Your sentence is sent to the AI service, with the names of the fields and of your hotels, and of up to 50 departments and 50 positions if you can use the staff data. Bookings, guests, staff and results are not sent. Please do not type personal details.'
    },
    {
      id: 'steps', title: 'Make the choices by hand', icon: 'manage_search',
      steps: [
        'Press Change by hand to open the choices.',
        'Under Show, choose what you want a list of. You see only what you have access to.',
        'Add the conditions the rows must meet, or remove them all to see everything.',
        'Choose the columns and the order. For figures in place of a list, see "Group and total" below.',
        'To see only the first rows or groups of that order, enter a number from 1 to 1,000 in Show only the first. Clear the box and press Run to see all of them again.',
        'Press Run, or Enter in a value box.'
      ],
      note: 'The line "Understood as" says in plain words what the results show.'
    },
    {
      id: 'groups', title: 'Group and total', icon: 'bar_chart',
      steps: [
        'Under Show, switch from List to Group and total.',
        'Choose one or two fields to group by. A date can be grouped by day, week (from Monday) or month.',
        'Choose up to 5 totals: the count, or the sum, average, minimum or maximum of a number or an amount.',
        'Press Run. With one group field you can switch between Table and Chart.'
      ],
      bullets: [
        'You can also ask in your own words, for example "Revenue per month". That is the total price by check-in date, as in the Revenue report.',
        'Different currencies are never added up: amounts have one row for each currency, and are sorted within it. Room rates have no currency, so they are shown for each hotel separately.',
        'When cancelled bookings or removed room blocks are in the totals, a note says so. Leave them out adds the condition for you.',
        'Staff grouped by property: a person who works in more than one of your hotels is counted in each of them. A note says so, and no shares of the total are shown.',
        'The chart shows one total and one currency at a time, and at most the 20 highest bars. The table has all groups.',
        'With Show only the first, amounts are never ranked across currencies: "the first 3" are the first 3 for each currency, and for room rates the first 3 for each hotel. Shares of the total are not shown then, because the other groups are missing.',
        'You see at most 1,000 groups. If there are more, a note tells you.',
        '"(blank)" is the group of rows without a value.'
      ]
    },
    {
      id: 'free-rooms', title: 'Find free rooms', icon: 'hotel',
      steps: [
        'Type for example "Which rooms are free tonight?" or "Free double rooms from 3 to 6 January". By hand: show Rooms and add a condition on Availability.',
        'Choose whether the room is free or not free, and the nights: tonight, the next nights, or from a day to a day.',
        'Check "Understood as". It says which nights are meant, for example "free from 3 Jan to 6 Jan (3 nights)".'
      ],
      bullets: [
        'The second day is the day of check-out. A room is free again on the day its guest checks out.',
        'A room is free only when it is free on every one of the nights: no booking that is not cancelled, and no room block. Rooms that are switched off or deleted are never listed.',
        'Not free lists the rooms that are booked or blocked on at least one of the nights. The column Reason says which. It never shows a guest.',
        'Without a period, free rooms means tonight. Tonight begins on the date of your own device. In a saved query it is always the night of the day you open it.',
        'You can choose up to 366 nights, also in the past. A query can have one condition on Availability.'
      ],
      note: 'This needs access to Rooms Master and to the Bookings Report.'
    },
    {
      id: 'data', title: 'What you can ask for', icon: 'dataset',
      bullets: [
        'Bookings, with guests, dates, prices, payment and status.',
        'Guests, Rooms and Properties. Properties shows your own hotels with the number of active rooms.',
        'Staff: name, contact details, department, position, shift, hire date and hotels. You see only people who work in your hotels, and only your hotels in their list.',
        'Room blocks: the periods in which a room cannot be booked, with the reason. End is the day the room is free again. The list starts with active blocks. Remove that condition to see removed ones too.',
        'Email, phone and address, and free text such as special requests and remarks, are not shown until you choose those columns. They cannot be grouped. The free text also needs access to Guest Master.',
        'Identity documents, birth details, passwords and private posts are never available here.'
      ],
      note: 'The demo login sees the demo property only, without contact details and free text.'
    },
    {
      id: 'conditions', title: 'Conditions', icon: 'filter_alt',
      bullets: [
        'Choose a field, how to compare it, and a value. Another field clears the comparison and the value.',
        'With two or more conditions, Match all needs every one to be true, and Match any needs at least one.',
        'Last and next N days count today as one of the days.',
        'Capital letters make no difference.',
        'A message under a condition says what is wrong with it.'
      ]
    },
    {
      id: 'results', title: 'Work with the results', icon: 'table_view',
      bullets: [
        'Columns lets you choose the columns and their order. Press Run to see the change.',
        'Click a column heading to sort by it, and click it again to turn the order around.',
        'Changing the page or the order repeats the last query. Other changes wait until you press Run, and a note tells you so.',
        'Amounts in a list show the currency of their own booking.',
        'With Show only the first, the page says for example "2 of 57 bookings", and Export CSV has the same rows. Another order can bring other rows, because the first ones are taken after sorting. Rows without a value come last.',
        'When you sort such a list by an amount, you get the first ones for each currency, one currency after the other.',
        'Clear empties the text box, puts back the choices the page starts with and removes the results.'
      ]
    },
    {
      id: 'look', title: 'Choose a look', icon: 'palette',
      bullets: [
        'Look, at the top right, changes the colours and the picture above the results. Your question and the results stay. The choice is remembered on this device.',
        'Hotel windows shows your hotel with a window for each room. The rooms on the current page of the results are lit. Click a lit window to see its rows, or a row to see its window.',
        '3D hotel is the hotel at night. The rooms of the results glow and slide out, and groups become towers. Drag sideways to turn it, tap a glowing room to see its rows, or click a row to fly to its room.',
        'AI orb shows results of any number of hotels as a ring: up to 24 rows, by day when their check-ins cover 14 days or fewer. Groups with a count or a sum are shares of the ring. Tap a mark or a share to see it in the middle and in the table, or click a row.',
        'Points of light shows results of any number of hotels as points that fly into a chart. The rows of the page are placed by check-in and by their first amount. Groups with a count are blocks of points, other groups are one point each. Tap a point to see it at the top and in the table, or click a row.',
        'Key cards shows results of any number of hotels as hotel key cards: the first 12 rows or groups of the page. Swipe sideways or tap a card to bring it to the front, or click a row. The row of the card in front is marked.',
        'The two hotel pictures need one selected hotel with at most 80 rooms, access to Rooms Master and the Room column. For other results the AI orb is shown instead. The table always has everything.',
        'If your device is set to show less movement, nothing moves.'
      ]
    },
    {
      id: 'saved', title: 'Save a query', icon: 'bookmarks',
      steps: [
        'Press Save as and give the query a name. Only you can see it.',
        'Press Saved queries to open, rename or delete one. Opening it also shows the list.',
        'After a change by hand, Save changes the opened query and Save as makes a new one. A new question or Clear closes the opened query, so it is not replaced.'
      ],
      bullets: [
        'You can save up to 50 queries.',
        'The hotel selection is not saved. The query always covers the hotels that are selected when you open it.',
        'Choices such as "next 7 days" move with the day. A question in your own words can also give fixed dates: check "Understood as" before you save.',
        'If you can no longer use a part of a saved query, it opens without that part and the page says which one.'
      ],
      note: 'The demo login cannot save queries.'
    },
    {
      id: 'export', title: 'Export to CSV', icon: 'download',
      bullets: [
        'Export CSV downloads all rows of the results, not only the page you see, with the same columns and order.',
        'The file has at most 10,000 rows, or 1,000 groups. If there are more, the page tells you. Add conditions to make smaller files.',
        'Amounts are plain numbers, so the file also has a Currency column when there is one.',
        'A file with email, phone, address or guest notes is mentioned in the activity log, without the details themselves. Phone numbers that start with + get an apostrophe in front, so a spreadsheet does not change them.',
        'If your choices have changed, press Run first. An export counts as one query for the limit per minute.'
      ]
    },
    {
      id: 'missing', title: 'Something is missing', icon: 'help_center',
      bullets: [
        'The query covers the properties you have selected. Use Change Properties in the top bar to switch.',
        'Bookings, guests, rooms, staff and properties each need access to their own page. Room blocks need access to Bookings. An administrator sets this in Menu Access Mapping.',
        'If a query takes too long, add a condition. After many queries in a minute you have to wait a moment.'
      ]
    }
  ]
};

/** The parts that work the same on every report. */
const REPORT_COMMON: HelpGuideData['sections'] = [
  {
    id: 'period', title: 'Choose the period', icon: 'date_range',
    bullets: [
      'Use a button such as This month or Last 30 days, or set your own From and To dates.',
      'The figures at the top also show the change from the previous period of the same length.',
      'The report covers the properties you have selected. Use Change Properties in the top bar to switch.'
    ]
  },
  {
    id: 'table', title: 'Work with the table', icon: 'table_view',
    bullets: [
      'Search this report keeps only the rows that contain your text. The totals follow the search.',
      'Click a column heading to sort, and click it again to turn the order around.',
      'Columns lets you hide or reorder columns. Your choice is remembered for each report in this browser.',
      'Export CSV downloads the rows and columns you are looking at.'
    ]
  }
];

function reportHelp(name: string, subtitle: string, summary: string, rows: string[][], note?: string): HelpGuideData {
  return {
    title: `${name} help`,
    subtitle,
    searchExample: 'export',
    sections: [
      { id: 'overview', title: 'What this report shows', icon: 'insights', summary, table: { headers: ['Figure', 'Meaning'], rows }, note },
      ...REPORT_COMMON
    ]
  };
}

const REPORT_HELP: Record<string, HelpGuideData> = {
  'revenue': reportHelp('Revenue report', 'What was booked, what was received and what is still owed.',
    'Revenue, tax and payments by the check-in date of the stay. Cancelled bookings are left out.',
    [
      ['Revenue', 'The total of the bookings that check in during the period.'],
      ['Tax', 'The tax on those bookings.'],
      ['Received', 'What has been paid so far.'],
      ['Outstanding', 'What is still to be paid.']
    ],
    'Group by shows one row per day, week or month.'),
  'occupancy': reportHelp('Occupancy report', 'How full the rooms are, night by night.',
    'The rooms occupied each night compared with the rooms you have. Cancelled bookings are left out.',
    [
      ['Average occupancy', 'The share of your rooms that was occupied, over all nights of the period.'],
      ['Room nights sold', 'One room for one night counts as one.'],
      ['Average daily rate', 'The average price of an occupied room per night.'],
      ['Rooms', 'How many rooms the report counts.']
    ],
    'The day a guest leaves is not counted as an occupied night. The report covers at most 366 days at a time.'),
  'arrivals-departures': reportHelp('Arrivals & departures report', 'Who is coming and who is leaving.',
    'The guests due to check in or out in the period, by date, with what they still owe. Cancelled bookings are left out.',
    [
      ['Arrivals', 'Bookings that check in during the period.'],
      ['Departures', 'Bookings that check out during the period.'],
      ['Guests arriving', 'The number of people on the arriving bookings.'],
      ['Balance due', 'What is still to be paid on the booking.']
    ],
    'A booking that arrives and leaves in the period has two rows, so its balance is in the total twice.'),
  'outstanding-payments': reportHelp('Outstanding payments report', 'Which bookings are not fully paid.',
    'The bookings that check in during the period and still have something to pay, largest balance first.',
    [
      ['Total owed', 'The sum of all open balances.'],
      ['Bookings with a balance', 'How many bookings are not fully paid.'],
      ['Largest balance', 'The highest amount owed on one booking.']
    ]),
  'cancellations': reportHelp('Cancellations report', 'What was cancelled, why, and what it cost.',
    'The bookings cancelled during the period, with the reason given.',
    [
      ['Cancellations', 'How many bookings were cancelled.'],
      ['Value lost', 'The total price of the cancelled bookings.'],
      ['Nights freed', 'How many nights became free again.']
    ])
};

const GENERAL_REPORT_HELP: HelpGuideData = {
  title: 'Report help',
  subtitle: 'How to choose a period and work with the table.',
  searchExample: 'export',
  sections: REPORT_COMMON
};

/** The help of one report, by its key in the URL (reports/:reportKey). */
export function reportHelpFor(reportKey: string): HelpGuideData {
  return REPORT_HELP[reportKey] ?? GENERAL_REPORT_HELP;
}
