import { HelpSection } from '../dashboard-help/dashboard-help.content';
import { HelpGuideData } from '../../shared/help-guide-dialog/help-guide-dialog.component';

/**
 * The text of the Room Planner help (the Room Planner tab of the dashboard page). It is data, like the Dashboard help,
 * and uses the same HelpSection shape.
 *
 * KEEP THIS UP TO DATE: when a Room Planner control, a booking colour, or a click / drag / right-click action is added or
 * changed (dashboard1 component, booking-context-menu, booking-details-dialog), update the matching section here.
 */
export const ROOM_PLANNER_HELP_SECTIONS: HelpSection[] = [
  {
    id: 'overview',
    title: 'What the Room Planner is',
    icon: 'calendar_month',
    summary:
      'The Room Planner is a calendar of every room in one property, one month at a time. Each row is a room and each column ' +
      'is a day. Bookings and maintenance blocks show as coloured bars across the days they cover, so you can see at a glance ' +
      'which rooms are taken, which are free, and who is arriving or leaving.',
    bullets: [
      'It is the Room Planner tab, next to Dashboard and Team Feed. Quick actions above the tabs also open it.',
      'Today is highlighted, and weekends are shaded.',
      'The four boxes under the calendar show Total Rooms, Booked or staying today, Available Today and the Occupancy Rate for today.'
    ]
  },
  {
    id: 'controls',
    title: 'What each control does',
    icon: 'touch_app',
    summary: 'The controls above the calendar.',
    table: {
      headers: ['Control', 'What it does'],
      rows: [
        ['Property', 'Chooses which property the calendar shows. It only appears when you have access to more than one property.'],
        ['Left arrow / right arrow', 'Goes to the previous or next month.'],
        ['Today (calendar icon)', 'Jumps back to the current month.'],
        ['Refresh', 'Loads the latest bookings again. Use it if someone else may have changed a booking.'],
        ['Help', 'Opens this guide.']
      ]
    }
  },
  {
    id: 'colours',
    title: 'What the colours mean',
    icon: 'palette',
    table: {
      headers: ['Bar', 'Meaning'],
      rows: [
        ['Booked', 'Reserved. The guest has not arrived yet.'],
        ['Checked in', 'The guest has arrived and is staying.'],
        ['Checked out', 'The guest has left.'],
        ['Unconfirmed', 'A booking that has not been confirmed yet (for example a quick booking). It still holds the room.'],
        ['Maintenance', 'The room is blocked, for example for repairs. It cannot be booked while it is blocked.']
      ]
    },
    bullets: ['The legend above the calendar shows the same names. Point at one, or move to it with the Tab key, to see what it means.'],
    note: 'A bar that runs off the edge of the month continues in the next or previous month. Use the arrows to follow it.'
  },
  {
    id: 'new-booking',
    title: 'How to create a booking',
    icon: 'add_circle',
    steps: [
      'Click an empty day in the room you want. A window with the room details opens.',
      'Press Create Booking. The quick booking form opens with that room and day filled in.',
      'Fill in the guest and the dates, and save. The booking appears on the calendar.'
    ],
    note: 'You can also use New Booking in Quick actions above the tabs, which does not need a room to be picked first.'
  },
  {
    id: 'open-booking',
    title: 'How to open a booking',
    icon: 'visibility',
    steps: [
      'Click the booking bar. A window shows the room, the guest and the stay dates. The line under its title says what the status means and what to do next.',
      'From that window you can check the guest in or out, undo that, cancel the booking before the guest has checked in (you are asked for a reason), or press Edit booking to open the whole booking. A booking that is not confirmed yet shows Confirm booking instead.',
      'Click the guest\'s name at the top of the window to open that guest in Guest Master, with their details already open.'
    ],
    note: 'Hover over a bar to see the guest and dates. Long names are shortened on the bar, but the full name is in the tooltip.'
  },
  {
    id: 'right-click',
    title: 'The right-click menu',
    icon: 'mouse',
    summary: 'Right-click a booking bar to act on it without opening the whole booking.',
    table: {
      headers: ['Option', 'What it does', 'When you see it'],
      rows: [
        ['View Details', 'Opens the booking and guest details.', 'Always'],
        ['Check in', 'Opens the check-in form for the guest.', 'The guest has not checked in yet'],
        ['Check out', 'Opens the check-out form for the guest.', 'The guest has checked in'],
        ['Undo check-in', 'Takes the booking back to before check-in. It asks first.', 'The guest has checked in'],
        ['Undo check-out', 'Takes the booking back to checked in. It asks first, and it is refused if another checked-in guest overlaps the stay.', 'The guest has checked out'],
        ['Cancel Booking', 'Cancels the booking. You are asked for a reason first.', 'Always'],
        ['Extend Stay, Shorten Stay, Move to Another Room', 'Shows a tip: do it by dragging the bar (see below).', 'Always']
      ]
    },
    note: 'Edit Booking and Upgrade Room are in the menu but are not available yet. To change a booking now, click its bar and press Edit booking.'
  },
  {
    id: 'move',
    title: 'How to move a booking to another room',
    icon: 'swap_horiz',
    steps: [
      'Press and hold on the booking bar, then drag it onto the row of another room.',
      'Let go. If that room is free for all of the booking\'s dates you are asked to confirm the move.',
      'Press Move. The booking is now in the new room.'
    ],
    bullets: [
      'The dates stay the same, only the room changes.',
      'If the room is already taken on any of those days, you get a warning and nothing moves.',
      'Dropping the bar back on its own row does nothing.',
      'Maintenance blocks cannot be dragged.'
    ]
  },
  {
    id: 'resize',
    title: 'How to extend or shorten a stay',
    icon: 'width_normal',
    steps: [
      'Point at the left or right end of a booking bar. A resize handle appears.',
      'Drag the right end to change the check-out day, or the left end to change the check-in day.',
      'Let go and confirm the change when asked.'
    ],
    bullets: [
      'Dragging outwards makes the stay longer, dragging inwards makes it shorter.',
      'You cannot resize into days that another booking already uses. You get a warning instead.',
      'A bar that continues into another month can only be resized from the end you can see.'
    ]
  },
  {
    id: 'maintenance',
    title: 'How to block a room for maintenance',
    icon: 'build',
    steps: [
      'Click an empty day in the room. In the window that opens, press Block room.',
      'Enter the From date, the "Back in service on" date and, if you like, a reason, then press Block room again to confirm.',
      'The room shows a Maintenance bar and cannot be booked from the first date until the day it is back in service.',
      'To lift the block, click the Maintenance bar and press Remove block (it asks to confirm).'
    ],
    note: 'Right-clicking a Maintenance bar opens the same details window, since it has no booking actions.'
  },
  {
    id: 'tips',
    title: 'Problems and tips',
    icon: 'help_outline',
    table: {
      headers: ['What you see', 'What to do'],
      rows: [
        ['The calendar is empty with "No rooms available"', 'The property has no rooms yet. Add the property and its rooms first.'],
        ['I cannot see a property in the drop-down', 'You only see properties you have access to. Ask an administrator.'],
        ['A booking I expect is missing', 'Check the month and the property, then press Refresh.'],
        ['I cannot move or resize a booking', 'The new room or dates clash with another booking or a maintenance block. Pick free days.'],
        ['I cannot drag a bar', 'Maintenance blocks cannot be dragged. Open them to remove the block.'],
        ['I can only view bookings', 'Creating, moving, checking in, cancelling and blocking rooms need write access to the Bookings Report. An administrator sets this in Menu Access Mapping.'],
        ['The calendar is wider than my screen', 'Scroll sideways. A second scroll bar above the calendar saves you scrolling down to reach it.']
      ]
    }
  }
];

/** What the shared help window shows for the Room Planner. */
export const ROOM_PLANNER_HELP: HelpGuideData = {
  title: 'Room Planner help',
  subtitle: 'How to read the calendar, and how to create, move, check in and cancel bookings or block a room.',
  searchExample: 'move booking',
  sections: ROOM_PLANNER_HELP_SECTIONS
};
