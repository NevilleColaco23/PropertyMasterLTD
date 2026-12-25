import { HelpGuideData } from '../help-guide-dialog/help-guide-dialog.component';

/**
 * Help texts of the administration pages.
 * KEEP THIS UP TO DATE: when a button, setting or filter on one of these pages changes, update its text here.
 */

export const MENU_ACCESS_HELP: HelpGuideData = {
  title: 'Menu Access help',
  subtitle: 'How to decide which menus a user can open and change.',
  searchExample: 'expired',
  sections: [
    {
      id: 'grant', title: 'How to give access', icon: 'lock_open',
      steps: [
        'Select the user on the left.',
        'Press the plus button on a menu, or Add Permission.',
        'Choose the access level and the start and end of the validity period.',
        'Leave the permission Active and save.'
      ]
    },
    {
      id: 'levels', title: 'Access levels and status', icon: 'security',
      table: {
        headers: ['Shown', 'Meaning'],
        rows: [
          ['Read only', 'The user can view the page.'],
          ['Read & write', 'The user can view the page and change things on it.'],
          ['Inactive', 'The permission is switched off.'],
          ['Expired', 'The end date has passed, so the user no longer has this access. Change the dates to extend it.'],
          ['Not started yet', 'The start date is in the future. The access begins on that date.'],
          ['Not assigned', 'The user has no permission for this menu.']
        ]
      },
      note: 'For system admins the dates are not applied, so they cannot be locked out.'
    },
    {
      id: 'change', title: 'How to change or remove access', icon: 'edit',
      bullets: ['The pencil changes the level, status and dates.', 'The bin removes the access.']
    },
    {
      id: 'find', title: 'How to find a menu', icon: 'search',
      bullets: ['Search by menu name, or filter by access level and status on the left.', 'Clear all removes the filters.'],
      note: 'If a menu does not appear for the user straight away, ask them to sign out and in again.'
    }
  ]
};

export const USER_ACCOUNTS_HELP: HelpGuideData = {
  title: 'User Account Master help',
  subtitle: 'How to manage logins, property access, system admins and the AI assistant.',
  searchExample: 'deactivate',
  sections: [
    {
      id: 'find', title: 'How to find a user', icon: 'person_search',
      bullets: ['Search by username, email, name or property.', 'Filter by active, deactivated, not activated or system admins.', 'Click a user to see and change their account.']
    },
    {
      id: 'account', title: 'Account buttons', icon: 'manage_accounts',
      table: {
        headers: ['Button', 'What it does'],
        rows: [
          ['Unlock login', 'Lets a locked user try again straight away. You only see it while the user is locked. It does not change the password.'],
          ['Deactivate login', 'The user can no longer sign in, and an open session stops within a minute. You can activate the login again.'],
          ['Resend activation email', 'Sends a new activation link. Only for users who have not activated yet.'],
          ['Switch off two-step login', 'For a user who lost their phone and their recovery codes. First make sure that it is really them who asks. They are signed out everywhere and then log in with only their password. You only see it for other users who have it on.'],
          ['Make system admin', 'Lets the user see and change every account and make others system admins. Give this to few people.']
        ]
      },
      note: 'Locked means too many failed sign-ins. It unlocks by itself at the time shown, or press Unlock login.'
    },
    {
      id: 'properties', title: 'How to change property access', icon: 'apartment',
      steps: [
        'Choose a property under Add a property and press Add.',
        'Use the switch to pause access to a property, or the bin to remove it.',
        'Press Save property access. Nothing changes until you save.'
      ],
      note: 'This decides which properties a user can work in. Which pages they can open is set in Menu Access Mapping.'
    },
    {
      id: 'assistant', title: 'AI assistant', icon: 'smart_toy',
      steps: ['Switch the assistant on for the user.', 'If you like, set a last day of access and a number of messages per day.', 'Press Save assistant access.'],
      note: 'It also needs the "AI assistant" switch in Admin Settings.'
    }
  ]
};

export const ADMIN_SETTINGS_HELP: HelpGuideData = {
  title: 'Admin Settings help',
  subtitle: 'What each setting does. Changes apply to the whole app.',
  searchExample: 'email',
  sections: [
    {
      id: 'how', title: 'How to change a setting', icon: 'tune',
      summary: 'A switch saves as soon as you flip it. A number saves when you press Enter or leave the box. There is no Save button.'
    },
    {
      id: 'settings', title: 'What each setting does', icon: 'toggle_on',
      table: {
        headers: ['Setting', 'What happens'],
        rows: [
          ['New sign-ups', 'Off: nobody can create an account. Existing logins keep working.'],
          ['Demo guest login', 'Off: the demo guest login is refused.'],
          ['Send emails', 'Off: emails wait in a queue and are sent when you turn this on again.'],
          ['Activity logging', 'Off: nothing new is recorded about who did what.'],
          ['AI assistant', 'The master switch. Off: nobody can use the assistant. On: each user also needs it in User Account Master.'],
          ['AI assistant for demo guest login', 'Lets demo visitors use the assistant.'],
          ['Demo guest messages per day', 'One total for all demo visitors together.'],
          ['Messages per day for each user', 'The standard limit. A user can have their own in User Account Master.']
        ]
      }
    },
    {
      id: 'backup', title: 'Database backup', icon: 'backup',
      summary: 'Makes one encrypted file with all the data. The Help button on the Database backup card explains it step by step.'
    }
  ]
};

export const DATABASE_BACKUP_HELP: HelpGuideData = {
  title: 'Database backup help',
  subtitle: 'How to save an encrypted copy of all the data.',
  searchExample: 'google drive',
  sections: [
    {
      id: 'make', title: 'Make a backup', icon: 'backup',
      steps: [
        'Choose where to save it: This computer or Google Drive.',
        'Type the password you sign in with.',
        'Press Back up now and keep the page open until it says the backup is saved.'
      ],
      note: 'Make a backup at a quiet time. A booking changed while it runs may be only partly in it.'
    },
    {
      id: 'where', title: 'Where the backup goes', icon: 'folder',
      bullets: [
        'This computer: the file is in your Downloads folder. Its name ends in .pmbackup.',
        'Google Drive: choose an account in the Google window and allow access. The file goes to the folder "PropertyMaster Backups". The app can only see files it made itself.',
        'Old backups are not deleted automatically. Delete the ones you no longer need.'
      ]
    },
    {
      id: 'key', title: 'The backup key', icon: 'key',
      summary: 'The file is encrypted. It can only be opened with the private key file and its passphrase, which were made when backups were set up. Your sign-in password does not open it.',
      note: 'Keep the key file and the passphrase in a safe place, away from the backups. If either one is lost, nobody can open the backups.'
    },
    {
      id: 'restore', title: 'Get data back', icon: 'settings_backup_restore',
      summary: 'There is no restore button, so that nobody replaces the live data by accident. A backup is restored from a computer with the restore script, into a separate test database. The steps are in docs/database-backup.md.'
    },
    {
      id: 'problems', title: 'If something goes wrong', icon: 'help_outline',
      table: {
        headers: ['What you see', 'What to do'],
        rows: [
          ['Backups are not set up yet', 'The backup key is missing. Follow "Set up the key" in docs/database-backup.md.'],
          ['Google Drive says "Not set up yet"', 'The Google client id is missing. Until it is added, save to this computer.'],
          ['The password was not accepted', 'Type the password you sign in with. Several wrong tries lock the account for a few minutes.'],
          ['The browser blocked the Google window', 'Allow popups for this site and try again.'],
          ['The upload to Google Drive failed', 'Press Download the backup instead. The backup itself is finished.'],
          ['Another backup is running', 'Wait a moment and try again.']
        ]
      }
    }
  ]
};

export const ASSISTANT_DOCUMENTS_HELP: HelpGuideData = {
  title: 'Assistant Documents help',
  subtitle: 'How to give the assistant documents it can answer from.',
  searchExample: 'replace',
  sections: [
    {
      id: 'upload', title: 'How to upload a document', icon: 'cloud_upload',
      steps: [
        'Choose the property at the top.',
        'Choose a Markdown (.md) file.',
        'Check the title and choose the language.',
        'Press Upload.'
      ]
    },
    {
      id: 'replace', title: 'How to replace a document', icon: 'sync',
      summary: 'Upload a file with the same name for the same property. The button then says Replace, and the old text is replaced.'
    },
    {
      id: 'write', title: 'Writing documents the assistant can use', icon: 'edit_note',
      bullets: [
        'Split the text with headings, one topic for each heading.',
        'Use the words guests use, for example "Late arrival".',
        'The assistant answers only from what is written here. It says it does not know when the answer is missing.'
      ]
    },
    {
      id: 'manage', title: 'Download and delete', icon: 'folder',
      bullets: ['The download button gives you the document back as a file.', 'The bin deletes it. The assistant then no longer answers from it.']
    }
  ]
};

export const ACCESS_REPORT_HELP: HelpGuideData = {
  title: 'Access Report help',
  subtitle: 'How to see who did what in the app, and whether it worked.',
  searchExample: 'failed',
  sections: [
    {
      id: 'filter', title: 'How to narrow the list', icon: 'filter_alt',
      bullets: [
        'Choose a period, or Custom to set your own dates.',
        'Filter by user, property, module, type and outcome, or search for an action, user, record or IP address.',
        'Clear filters removes them all.'
      ]
    },
    {
      id: 'read', title: 'How to read it', icon: 'policy',
      bullets: [
        'The boxes count the actions, users, changes and failed actions for your filters.',
        'Click the Failed box to see only failed actions. Click it again to see everything.',
        'Click a row for the details, such as the error, what changed and the browser.'
      ]
    },
    {
      id: 'export', title: 'Export', icon: 'download',
      summary: 'Export CSV downloads the activity for the filters you have set.',
      note: 'Nothing new is recorded while Activity logging is off in Admin Settings.'
    }
  ]
};

export const USER_ACCESS_REPORT_HELP: HelpGuideData = {
  title: 'User Access Report help',
  subtitle: 'How to check what each user can open and change.',
  searchExample: 'blocked',
  sections: [
    {
      id: 'views', title: 'The two views', icon: 'visibility',
      bullets: ['By user shows each user with the screens they can use.', 'By screen shows each screen with the users who can use it.', 'The search boxes narrow the users and the screens.']
    },
    {
      id: 'colours', title: 'What the labels mean', icon: 'palette',
      table: {
        headers: ['Label', 'Meaning'],
        rows: [
          ['Can edit', 'The user can open the screen and change things.'],
          ['View only', 'The user can open the screen but not change anything.'],
          ['Hidden or blocked', 'The menu is hidden from the user, or access was given but something blocks it, for example it has expired or not started yet. Hover over the label to see why.'],
          ['Not listed', 'The user has no access.']
        ]
      }
    },
    {
      id: 'change', title: 'How to change access', icon: 'edit',
      summary: 'This page only shows access. Change it in Menu Access Mapping.'
    }
  ]
};
