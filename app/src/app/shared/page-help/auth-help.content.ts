import { HelpGuideData } from '../help-guide-dialog/help-guide-dialog.component';

/**
 * Help texts of the pages before sign-in. Anyone can read them, so keep internal details out.
 * KEEP THIS UP TO DATE: when one of these pages changes, update its text here.
 */

export const CREATE_USER_HELP: HelpGuideData = {
  title: 'Create New User help',
  subtitle: 'How to fill in the form, and what happens next.',
  searchExample: 'property code',
  sections: [
    {
      id: 'fields', title: 'What to fill in', icon: 'edit_note',
      table: {
        headers: ['Field', 'What it needs'],
        rows: [
          ['User name', '3 to 30 characters.'],
          ['Email', 'Your own address. The activation link is sent to it, and you log in with it.'],
          ['Password', 'At least 8 characters, typed twice.'],
          ['Property code(s)', 'Optional. Up to 5, separated by commas.'],
          ['Phone number', '7 to 20 characters: digits, spaces, dashes and brackets, with an optional + in front.']
        ]
      },
      note: 'Create user can be pressed once every required field is filled in correctly.'
    },
    {
      id: 'codes', title: 'Property codes', icon: 'vpn_key',
      bullets: [
        'You get a property code from the property you work for.',
        'An administrator has to approve the access. You see the property after that.',
        'No code? Leave it blank. An administrator can add you to a property later.'
      ]
    },
    {
      id: 'next', title: 'After you press Create user', icon: 'mail',
      steps: ['The page shows which property codes were recognised.', 'Open the email we send you and follow the link in it.', 'Log in with your email and password.']
    }
  ]
};

export const RESET_PASSWORD_HELP: HelpGuideData = {
  title: 'Reset password help',
  subtitle: 'How to choose a new password when you forgot the old one.',
  searchExample: 'spam',
  sections: [
    {
      id: 'steps', title: 'How to reset your password', icon: 'lock_reset',
      steps: ['Enter the email address you log in with and press Send link.', 'Open the email and follow the link in it. It works once, for one hour.', 'Type the new password twice and press Save password.'],
      note: 'The new password needs at least 8 characters, with a number.'
    },
    {
      id: 'after', title: 'What else changes', icon: 'info',
      bullets: ['A lock after too many failed sign-ins is removed.', 'You are signed out on your other devices, within 15 minutes.', 'Your API tokens stop working.', 'Two-step login stays on: you still need a code from your app, or a recovery code, to log in.']
    },
    {
      id: 'missing', title: 'If no email arrives', icon: 'mail',
      bullets: ['Look in the spam folder.', 'Check that you entered the address you log in with.', 'Only a few emails are sent to one address per hour, so wait a while before you try again.', 'If you never activated your account, use the link in the activation email first.', 'An administrator may have deactivated your login. Ask them to activate it.']
    }
  ]
};

export const ACTIVATE_ACCOUNT_HELP: HelpGuideData = {
  title: 'Activate Account help',
  subtitle: 'What to do when the activation link does not work.',
  searchExample: '24 hours',
  sections: [
    {
      id: 'link', title: 'How activation works', icon: 'mark_email_read',
      summary: 'Opening the link from the activation email activates your account. The link works for 24 hours.'
    },
    {
      id: 'failed', title: 'If activation failed', icon: 'refresh',
      steps: ['Press Resend email.', 'Enter the email address you signed up with and press Send link.', 'Open the newest email and use the link in it.'],
      note: 'Already activated? Then go back to login and log in.'
    },
    {
      id: 'missing', title: 'If no email arrives', icon: 'mail',
      bullets: ['Look in the spam folder.', 'Check that you entered the address you signed up with.', 'Only a few emails are sent to one address per hour, so wait a while before you try again.']
    }
  ]
};
