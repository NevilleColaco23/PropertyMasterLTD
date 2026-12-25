import { HelpGuideData } from '../help-guide-dialog/help-guide-dialog.component';

/**
 * Help texts of the master pages (properties, rooms, guests, staff, groups), the property selection and My Profile.
 * KEEP THIS UP TO DATE: when a button, field or filter on one of these pages changes, update its text here.
 */

export const PROPERTY_MASTER_HELP: HelpGuideData = {
  title: 'Property Master help',
  subtitle: 'How to add, change, delete and bring back properties.',
  searchExample: 'logo',
  sections: [
    {
      id: 'add', title: 'How to add a property', icon: 'add_business',
      steps: [
        'Press Add Property and enter the name.',
        'If you like, select a company logo (JPG or PNG, up to 2 MB).',
        'Add rooms with a room name and a room code. You can also do this later in Rooms Master.',
        'Leave the property Active and save.'
      ]
    },
    {
      id: 'find', title: 'How to find a property', icon: 'search',
      bullets: [
        'Search by name or ID.',
        'The status list shows active, inactive or deleted properties. Reset puts the filters back.',
        'The boxes at the top count the total, active, inactive and deleted properties.'
      ]
    },
    {
      id: 'actions', title: 'What each row button does', icon: 'touch_app',
      table: {
        headers: ['Button', 'What it does'],
        rows: [
          ['Edit', 'Changes the name, logo, rooms and status.'],
          ['Delete', 'Marks the property as deleted. It asks first.'],
          ['Reinitiate', 'Brings a deleted property back.']
        ]
      },
      note: 'A deleted property cannot be edited. Reinitiate it first.'
    }
  ]
};

export const ROOMS_MASTER_HELP: HelpGuideData = {
  title: 'Rooms Master help',
  subtitle: 'How to add and change the rooms of a property.',
  searchExample: 'inactive',
  sections: [
    {
      id: 'add', title: 'How to add a room', icon: 'add',
      steps: [
        'Choose the property at the top, if you have more than one.',
        'Press New room and fill in the fields.',
        'Press Add room.'
      ]
    },
    {
      id: 'fields', title: 'What each field means', icon: 'edit_note',
      table: {
        headers: ['Field', 'Meaning'],
        rows: [
          ['Room number / code', 'What bookings and the room chart show. It is fixed once the room has bookings.'],
          ['Room name', 'The name of the room, for example Deluxe King.'],
          ['Room type', 'Groups rooms on the room chart.'],
          ['Sleeps', 'How many people fit. New Booking warns when there are more guests.'],
          ['Rate per night', 'Filled in when this room is booked.'],
          ['Active', 'Inactive rooms cannot be booked. Existing bookings stay as they are.']
        ]
      }
    },
    {
      id: 'edit', title: 'How to change or delete a room', icon: 'edit',
      steps: ['Click the room in the list.', 'Change the fields and press Save, or press Delete.'],
      note: 'A room with bookings cannot be deleted. Make it inactive to stop new bookings.'
    },
    {
      id: 'access', title: 'If something is missing', icon: 'help_outline',
      bullets: [
        'No New room or Save button: you can view rooms but not change them. Ask an administrator for write access.',
        'No access message: you need the "Rooms Master" menu in Menu Access Mapping.'
      ]
    }
  ]
};

export const GUEST_MASTER_HELP: HelpGuideData = {
  title: 'Guest Master help',
  subtitle: 'How to manage guest profiles, photos, identity documents and past stays.',
  searchExample: 'passport',
  sections: [
    {
      id: 'find', title: 'How to find a guest', icon: 'person_search',
      bullets: [
        'Search by name, email, phone or nationality.',
        'Needs details shows guests with an incomplete record, and No ID document shows guests without one.',
        'Click a guest to open their profile.'
      ]
    },
    {
      id: 'add', title: 'How to add a guest', icon: 'person_add',
      steps: [
        'Press New guest.',
        'Enter the details. Only the first name is required.',
        'Press Create guest. You can then add the photo and documents.'
      ]
    },
    {
      id: 'edit', title: 'How to complete or change a profile', icon: 'edit',
      steps: ['Open the guest and press Edit.', 'Change the details and press Save changes.'],
      note: 'A profile is complete when it has the email, phone, nationality, date of birth, ID number and address. The Overview tab lists what is missing.'
    },
    {
      id: 'documents', title: 'Photo and documents', icon: 'folder',
      bullets: [
        'To add or change the photo, use the camera button on the picture.',
        'On the Documents tab, choose what to save the file as (for example a passport), then drop files or browse. PDF, JPEG, PNG and WebP work, up to 5 MB each.',
        'Click a document to view or download it.'
      ],
      note: 'The demo guest cannot upload or delete photos or documents.'
    },
    {
      id: 'stays', title: 'Stays', icon: 'hotel',
      summary: 'The Stays tab lists the guest\'s bookings at your properties, with the room, dates and status.'
    }
  ]
};

export const STAFF_MASTER_HELP: HelpGuideData = {
  title: 'Staff Master help',
  subtitle: 'How to manage your team: jobs, shifts, properties and app logins.',
  searchExample: 'login',
  sections: [
    {
      id: 'find', title: 'How to find someone', icon: 'person_search',
      bullets: ['Search by name, email or phone.', 'Filter by active or inactive, by department and by position.', 'Click a person to see their details.']
    },
    {
      id: 'add', title: 'How to add a staff member', icon: 'person_add',
      steps: [
        'Press New staff member and enter at least the first name.',
        'Choose the department, position, shift and hire date.',
        'Under Works at, tick at least one property.',
        'Press Add staff member.'
      ],
      note: 'Is a department or position missing? Add it on the Departments or Positions page, linked at the top.'
    },
    {
      id: 'edit', title: 'How to change someone, or mark them as left', icon: 'edit',
      steps: ['Open the person and press Edit.', 'Change the details. Switch Active off when they no longer work here.', 'Press Save changes.']
    },
    {
      id: 'login', title: 'App login', icon: 'key',
      bullets: [
        'Linking a login makes the Team Feed show the person\'s name and position instead of their username.',
        'This does not create a login. Leave it at No login for staff who do not use the app.',
        'A login can be linked to one person only, and it needs access to a property ticked under Works at.'
      ]
    }
  ]
};

function staffListHelp(title: string, singular: string): HelpGuideData {
  return {
    title: `${title} help`,
    subtitle: `How to manage the ${title.toLowerCase()} you can choose in Staff Master.`,
    searchExample: 'delete',
    sections: [
      {
        id: 'overview', title: 'What this list is for', icon: 'list',
        summary: `Staff Master picks from this list. It is shared by all properties, so a change here shows everywhere. The number on each row is how many staff have that ${singular}, at any property.`
      },
      {
        id: 'add', title: `How to add or change a ${singular}`, icon: 'edit',
        steps: [`Press New ${singular}, or the pencil on a row.`, 'Enter the name and, if you like, a description.', 'Press Add or Save.'],
        note: 'If you do not see these buttons, you can view the list but not change it.'
      },
      {
        id: 'remove', title: `How to remove a ${singular}`, icon: 'delete_outline',
        summary: `A ${singular} that staff still have cannot be deleted. Edit it and switch Active off instead: it is then no longer offered in the staff form.`
      }
    ]
  };
}

export const DEPARTMENTS_HELP = staffListHelp('Departments', 'department');
export const POSITIONS_HELP = staffListHelp('Positions', 'position');

export const GROUP_MASTER_HELP: HelpGuideData = {
  title: 'Group Master help',
  subtitle: 'How to set up groups for Team Feed posts.',
  searchExample: 'members',
  sections: [
    {
      id: 'overview', title: 'What groups are for', icon: 'groups',
      summary: 'A Team Feed post can be shown to one group only, for example the front desk. Groups belong to the property you have selected. The same team at another property is set up there separately.',
      note: 'You need edit access to Group Master to add, change or delete groups. Without it you can only look at them.'
    },
    {
      id: 'add', title: 'How to add a group', icon: 'group_add',
      steps: ['Press New Group.', 'Enter a clear name and, if you like, a description.', 'Press Create group.', 'Add its members in the list.']
    },
    {
      id: 'members', title: 'How to change the members', icon: 'person_add',
      steps: ['Open the Members list on the group\'s row.', 'Tick or untick people.', 'Click outside the list. The members are saved when it closes.'],
      note: 'You can only choose people who have access to this property.'
    },
    {
      id: 'edit', title: 'How to rename or delete a group', icon: 'edit',
      bullets: ['The pencil lets you change the name and description in the row. Press the tick to save.', 'The bin deletes the group. It asks first.']
    }
  ]
};

export const PROPERTY_SELECTION_HELP: HelpGuideData = {
  title: 'Choose your properties help',
  subtitle: 'How to pick the properties you want to work with.',
  searchExample: 'remember',
  sections: [
    {
      id: 'choose', title: 'How to choose', icon: 'checklist',
      steps: ['Click one or more properties. Select all and Clear change the whole list.', 'Press Continue.'],
      note: 'To switch later, use Change Properties in the top bar.'
    },
    {
      id: 'remember', title: 'Remember my choice', icon: 'bookmark',
      summary: 'Tick this to skip this page the next time you sign in on this device. You go straight to the properties you chose.'
    },
    {
      id: 'missing', title: 'If a property is missing', icon: 'help_outline',
      summary: 'You only see properties your account has access to. Ask your administrator to add the property to your account.'
    }
  ]
};

export const PROFILE_HELP: HelpGuideData = {
  title: 'My Profile help',
  subtitle: 'What is on your profile page.',
  searchExample: 'property',
  sections: [
    {
      id: 'overview', title: 'What you see here', icon: 'account_circle',
      bullets: [
        'Your name, email and how you sign in.',
        'The number of posts in the property you are working in.',
        'My properties lists every property you have access to. The one you are working in is marked Current.'
      ]
    },
    {
      id: 'theme', title: 'Theme', icon: 'palette',
      summary: 'Choose how the app looks: Standard, or Transparent, where a picture shows through the pages.',
      bullets: [
        'With Transparent you can also tick Tiled dashboard, which shows the widgets as flat Windows-style tiles.',
        'Press Background to choose another picture, or Use my own photo to upload one (JPEG, PNG or WebP). Only you see it, and a new photo replaces the old one.',
        'The same choices are on the dashboard, next to the quick actions.'
      ],
      note: 'Your choice is saved to your account, so you see it on every device. For the demo guest it is kept in the browser only, without the own photo.'
    },
    {
      id: 'edit', title: 'Edit profile', icon: 'settings',
      summary: 'The gear button changes how your username and email appear.',
      note: 'These changes are not sent to your account yet. Your sign-in details stay the same.'
    },
    {
      id: 'password', title: 'Change password', icon: 'lock_reset',
      steps: ['Press Change password, next to your sign-in method.', 'Type your current password, then the new one twice.', 'Press Change and sign out, and log in with the new password.'],
      note: 'You are signed out on all your devices (within 15 minutes) and your API tokens stop working. After several wrong passwords your account is locked for a few minutes. Not available to the demo guest or if you sign in with Google.'
    },
    {
      id: 'two-step', title: 'Two-step login', icon: 'phonelink_lock',
      summary: 'With two-step login on, you log in with your password and a code from an app on your phone. Someone who knows only your password can\'t get in.',
      steps: [
        'Install an authenticator app on your phone, for example Google Authenticator or Microsoft Authenticator.',
        'Press Switch on, next to Two-step login, and type your password.',
        'Scan the QR code with the app and type the 6-digit code it shows.',
        'Save the recovery codes: copy or download them. They are shown only once.'
      ],
      note: 'Switching it off needs your password and a code. Changing or resetting your password does not switch it off. Not available to the demo guest or if you sign in with Google.'
    },
    {
      id: 'recovery', title: 'If you lose your phone', icon: 'phonelink_erase',
      bullets: [
        'At login, press Use a recovery code and type one of the codes you saved. Each works once.',
        'Then press Switch off here, with your password and another recovery code, and switch it on again with your new phone.',
        'No recovery codes either? Ask a system administrator to switch two-step login off for you.',
        'Running low? Press New codes. The old ones then stop working.'
      ]
    },
    {
      id: 'feed', title: 'Team Feed', icon: 'forum',
      summary: 'The posts on this page are the Team Feed. It has its own Help button, which explains posting, comments and mentions.'
    }
  ]
};
