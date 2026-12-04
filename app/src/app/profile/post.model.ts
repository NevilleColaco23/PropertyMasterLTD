export enum PostType {
  General = 0,
  Important = 1,
  Announcement = 2,
  Question = 3
}

/** A photo or PDF of a post. Load it with PostsService.fileUrl (it is only served to people who can see the post). */
export interface Attachment {
  fileId: string;
  fileName: string;
  contentType: string;
  size: number;
}

/** A file uploaded for the post being written (POST posts/files); its id goes in attachmentFileIds. */
export interface UploadedFile {
  id: string;
  fileName: string;
  contentType: string;
  size: number;
}

export interface Acknowledgement {
  userId: number;
  userName: string;
  acknowledgedAt: string;
}

export interface PostComment {
  id: number;
  userId: number;
  authorName: string;
  authorAlias?: string;
  /** The author's real name and position from their linked staff record (Staff Master), if any. */
  authorFullName?: string | null;
  authorPosition?: string | null;
  text: string;
  /** Usernames @mentioned in the text (only people who can see the post). */
  mentions: string[];
  acknowledgements: Acknowledgement[];
  createdAt: string;
}

export interface Post {
  id: number;
  userId: number;
  authorName: string;
  authorAlias?: string;
  /** The author's real name and position from their linked staff record (Staff Master), if any. */
  authorFullName?: string | null;
  authorPosition?: string | null;
  text: string;
  postType: PostType;
  mentions: string[];
  attachments: Attachment[];
  /** Null when the post is for everyone at the property. */
  targetGroupId?: number | null;
  targetGroupName?: string | null;
  /** The signed-in user's own post (they can delete it). */
  isMine: boolean;
  acknowledgements: Acknowledgement[];
  comments: PostComment[];
  createdAt: string;
}

export interface GroupMember {
  id: number;
  userName: string;
}

/** A Team Feed group. Groups belong to one property: the list is always the selected property's groups. */
export interface Group {
  id: number;
  name: string;
  description: string;
  members: GroupMember[];
  /** True when the signed-in user is in the group, so they can post to it. */
  isMember: boolean;
}

/** Someone with access to the selected property: who can be @mentioned and added to its groups. */
export interface FeedPerson {
  id: number;
  userName: string;
  alias?: string | null;
  /** The real name and position from the person's linked staff record (Staff Master), if any. */
  fullName?: string | null;
  position?: string | null;
}
