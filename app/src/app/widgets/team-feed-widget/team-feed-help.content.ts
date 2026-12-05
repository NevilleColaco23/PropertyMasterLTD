import { HelpSection } from '../../dashboard/dashboard-help/dashboard-help.content';
import { HelpGuideData } from '../../shared/help-guide-dialog/help-guide-dialog.component';

/**
 * The text of the Team Feed help (the Team Feed tab, and the feed on the profile page). It is data, like the other help guides.
 *
 * KEEP THIS UP TO DATE: when a Team Feed control or behaviour is added or changed (team-feed-widget component, posts service,
 * the Posts and Groups commands in the API), update the matching section here.
 */
export const TEAM_FEED_HELP_SECTIONS: HelpSection[] = [
  {
    id: 'overview',
    title: 'What the Team Feed is',
    icon: 'forum',
    summary:
      'The Team Feed is your property\'s own social feed. Share an update with photos or a PDF, choose whether everyone at the ' +
      'property or only your group sees it, and colleagues can acknowledge it or reply with a comment.',
    bullets: [
      'It is the Team Feed tab, next to Dashboard and Room Planner, and it is also on your profile page.',
      'The feed belongs to the property you have selected. Posts made at one property are never shown at another.',
      'People who are linked to a staff record in Staff Master appear by their real name, with their position under it. ' +
        'Everyone else appears by their username. Hover over a real name to see the username.',
      'Newest posts are at the top. The feed updates itself about every 15 seconds, so you do not need to reload the page.'
    ]
  },
  {
    id: 'audience',
    title: 'Who sees a post',
    icon: 'visibility',
    table: {
      headers: ['Chosen in the post box', 'Who sees it'],
      rows: [
        ['Everyone at this property', 'Everyone with access to the property you are working in. The post shows "Everyone".'],
        ['A group (for example "Front Desk only")', 'Only the members of that group at this property, and you. The post shows a lock and the group name.']
      ]
    },
    note: 'You can only post to groups you are a member of. Groups belong to one property and are set up in Group Master. ' +
      'Only people who can see a post can comment on it or acknowledge it.'
  },
  {
    id: 'controls',
    title: 'What each control does',
    icon: 'touch_app',
    table: {
      headers: ['Control', 'What it does'],
      rows: [
        ['Share an update box', 'Where you write a new post, up to 1000 characters.'],
        ['Everyone at this property (or a group name)', 'Chooses who sees the post. See "Who sees a post".'],
        ['General / Important / Announcement / Question', 'The kind of post. Important and Announcement posts get a coloured badge and edge so they stand out.'],
        ['Photo button', 'Adds photos (JPEG, PNG, WebP) or PDF files, up to 4 per post.'],
        ['Post', 'Publishes the post. It is greyed out until you write something or add a file, and while files are uploading.'],
        ['Acknowledge', 'Shows the author and others that you have read the post. Hover over the thumbs-up count to see who acknowledged.'],
        ['Comment', 'Opens or closes the comments under a post, with a box to reply.'],
        ['Three dots on your own post', 'Delete the post.'],
        ['Three dots (top right)', 'Feed settings: how many posts the feed shows.'],
        ['Help', 'Opens this guide.']
      ]
    }
  },
  {
    id: 'post',
    title: 'How to share an update',
    icon: 'edit_note',
    steps: [
      'Click the "Share an update..." box and type your message.',
      'Choose who should see it: "Everyone at this property" or one of your groups.',
      'Optionally pick the kind of post (for example Important), and add photos or a PDF with the photo button.',
      'To tag a colleague, type @ and the start of their name, then pick them from the list (see "Mentioning a colleague").',
      'Press Post. Your update appears at the top of the feed.'
    ],
    note: 'If a post cannot be shared, the reason is shown under the post box and your text is kept.'
  },
  {
    id: 'media',
    title: 'Photos and PDFs',
    icon: 'add_photo_alternate',
    bullets: [
      'Up to 4 photos or PDF files per post. Each file can be up to 3 MB.',
      'Photos are made smaller on your device before they are uploaded, so phone photos upload quickly.',
      'A small preview appears in the post box while each file uploads. Press the cross on a preview to remove it.',
      'In the feed, click a photo to see it full size (press Esc or click outside it to close). Click a PDF to open it in a new tab.',
      'Photos and files can only be opened by people who can see the post.'
    ]
  },
  {
    id: 'comment',
    title: 'How to comment and acknowledge',
    icon: 'chat_bubble_outline',
    steps: [
      'Under a post, press Acknowledge to say you have seen it, or Comment to open the replies.',
      'Type in the "Write a comment..." box (up to 500 characters).',
      'Press the send arrow or Enter.',
      'You can also acknowledge a single comment with the thumbs-up under it.'
    ],
    note: 'Acknowledge cannot be undone, so use it when you have actually read the post.'
  },
  {
    id: 'mentions',
    title: 'Mentioning a colleague',
    icon: 'alternate_email',
    steps: [
      'In a post or a comment, type @ followed by the first letters of their username, or of their first or last name.',
      'A list of up to six people appears, with each person\'s username and position. Click the one you mean.',
      'Their username is put into your text as @username, and it is highlighted in the post.',
      'When you post it, they get a notification: the bell at the top of the page shows a red count. Clicking the ' +
        'notification opens the Team Feed at your post or comment, switching to its property if they are working in another one.'
    ],
    note: 'Only people who will see the post are suggested: everyone at this property, or, for a group post, the group\'s members.'
  },
  {
    id: 'new',
    title: 'New posts and the number on the tab',
    icon: 'notifications',
    bullets: [
      'A number on the Team Feed tab shows how many posts you have not seen yet.',
      'When you open the tab, those posts are marked "New" for a few seconds, then counted as seen and the number clears.',
      'Hover over how long ago a post or comment was made (for example "5 min ago") to see the exact date and time.'
    ]
  },
  {
    id: 'settings',
    title: 'How many posts are shown',
    icon: 'tune',
    steps: [
      'Press the three dots at the top right of the feed.',
      'Press "Posts shown". The number turns into a box.',
      'Enter a number from 1 to 500 and press the tick to save, or the cross to cancel.'
    ],
    note: 'The setting is saved for you and applies each time you open the feed. The default is 50. Older posts are not shown.'
  },
  {
    id: 'tips',
    title: 'Problems and tips',
    icon: 'help_outline',
    table: {
      headers: ['What you see', 'What to do'],
      rows: [
        ['"No posts yet"', 'Nothing has been posted at this property yet (or for your groups). Share the first update.'],
        ['The Post button is greyed out', 'Write something or add a file first, and wait for uploads to finish. A message that is only spaces counts as empty.'],
        ['My group is not in the list', 'You are not a member of a group at this property. Ask whoever manages groups to add you in Group Master.'],
        ['I cannot see a colleague\'s post', 'It was posted at another property, or for a group you are not in.'],
        ['@ shows no names', 'Keep typing the first letters of the name. Only people who will see the post are listed.'],
        ['A photo shows a red mark', 'It could not be uploaded (only JPEG, PNG, WebP or PDF, up to 3 MB). Hover over it for the reason, remove it and try another file.'],
        ['An old post has gone', 'The feed only shows the latest posts. Raise "Posts shown" in the feed settings.'],
        ['I cannot edit my post', 'Editing is not available. Delete the post and share it again, or add a comment with the correction.']
      ]
    }
  }
];

/** What the shared help window shows for the Team Feed. */
export const TEAM_FEED_HELP: HelpGuideData = {
  title: 'Team Feed help',
  subtitle: 'How to share updates with photos, choose who sees them, comment, acknowledge, mention colleagues and change how many posts you see.',
  searchExample: 'photo',
  sections: TEAM_FEED_HELP_SECTIONS
};
