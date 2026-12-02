import { HelpSection } from '../../dashboard/dashboard-help/dashboard-help.content';
import { HelpGuideData } from '../../shared/help-guide-dialog/help-guide-dialog.component';

/**
 * The text of the Team Feed help (the Team Feed tab). It is data, like the other help guides.
 *
 * KEEP THIS UP TO DATE: when a Team Feed control or behaviour is added or changed (team-feed-widget component, posts service,
 * the Posts commands in the API), update the matching section here.
 */
export const TEAM_FEED_HELP_SECTIONS: HelpSection[] = [
  {
    id: 'overview',
    title: 'What the Team Feed is',
    icon: 'forum',
    summary:
      'The Team Feed is a shared notice board for your team. Post a short update, and your colleagues can acknowledge it ' +
      'or reply with a comment. Use it for things the whole team should see, such as a room that is out of service or a change of plan.',
    bullets: [
      'It is the Team Feed tab, next to Dashboard and Room Planner.',
      'Newest posts are at the top.',
      'The feed updates itself about every 15 seconds, so you do not need to reload the page.',
      'You see your own posts, and posts from people who share at least one of your properties. A post made for a specific group is only seen by that group.'
    ]
  },
  {
    id: 'controls',
    title: 'What each control does',
    icon: 'touch_app',
    table: {
      headers: ['Control', 'What it does'],
      rows: [
        ['Share an update box', 'Where you write a new post. It holds up to 280 characters.'],
        ['Post', 'Publishes what you wrote. It is greyed out until you type something.'],
        ['Acknowledge', 'Lets the author and others see that you have read the post. It turns into "Acknowledged" and the post shows a count of thumbs-up.'],
        ['Comment', 'Opens or closes the comments under a post, with a box to reply.'],
        ['Comments count (for example "3 comments")', 'Also opens the comments.'],
        ['Send arrow', 'Posts your comment. Pressing Enter does the same.'],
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
      'Click the "Share an update with the team..." box and type your message (up to 280 characters).',
      'To tag a colleague, type @ and the start of their name, then pick them from the list (see "Mentioning a colleague").',
      'Press Post. Your update appears at the top of the feed.'
    ],
    note: 'Take care with what you write: everyone with access to your properties can read it. Posts cannot be edited or deleted from this page.'
  },
  {
    id: 'comment',
    title: 'How to comment and acknowledge',
    icon: 'chat_bubble_outline',
    steps: [
      'Under a post, press Acknowledge to say you have seen it, or Comment to open the replies.',
      'Type in the "Write a comment..." box (up to 280 characters).',
      'Press the send arrow or Enter.'
    ],
    note: 'Acknowledge cannot be undone, so use it when you have actually read the post.'
  },
  {
    id: 'mentions',
    title: 'Mentioning a colleague',
    icon: 'alternate_email',
    steps: [
      'In a post or a comment, type @ followed by the first letters of their name or email.',
      'A list of up to six people appears. Click the one you mean.',
      'Their name is put into your text as @name.'
    ],
    note: 'Only people with access to the property you are working in are suggested.'
  },
  {
    id: 'new',
    title: 'New posts and the number on the tab',
    icon: 'notifications',
    bullets: [
      'A number on the Team Feed tab shows how many posts you have not seen yet.',
      'When you open the tab, those posts are marked "New" for a few seconds, then counted as seen and the number clears.',
      'Hover over how long ago a post was made (for example "5 min ago") to see the exact date and time.'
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
    note: 'The setting is saved for you and applies each time you open the feed. The default is 50. Older posts are not shown, and you may see fewer than the number because latest posts you are not allowed to see still count towards it.'
  },
  {
    id: 'tips',
    title: 'Problems and tips',
    icon: 'help_outline',
    table: {
      headers: ['What you see', 'What to do'],
      rows: [
        ['"No posts yet"', 'Nothing has been posted for your properties. Share the first update.'],
        ['The Post button is greyed out', 'Type something first. A message that is only spaces counts as empty.'],
        ['I cannot see a colleague\'s post', 'You only see posts from people who share a property with you, and group posts if you are in that group.'],
        ['@ shows no names', 'Keep typing the first letters of the name. Only people who have access to your current property are listed.'],
        ['An old post has gone', 'The feed only shows the latest posts. Raise "Posts shown" in the feed settings.'],
        ['I cannot edit or delete my post', 'That is not available yet. Add a comment with the correction instead.']
      ]
    }
  }
];

/** What the shared help window shows for the Team Feed. */
export const TEAM_FEED_HELP: HelpGuideData = {
  title: 'Team Feed help',
  subtitle: 'How to share updates with your team, comment, acknowledge, mention colleagues and change how many posts you see.',
  searchExample: 'mention',
  sections: TEAM_FEED_HELP_SECTIONS
};
