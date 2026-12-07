using MongoDB.Bson.Serialization.Attributes;
using PropertyMaster.Domain.Common;

namespace PropertyMaster.Domain.Posts;

public enum PostType
{
    General = 0,
    Important = 1,
    Announcement = 2,
    Question = 3
}

public class PostAttachment
{
    /// <summary>Id of the file in the PostFiles collection; it is served only through the API, to people who can see the post.</summary>
    public string FileId { get; set; } = string.Empty;

    /// <summary>Legacy: free-form link from before uploads existed. Never shown.</summary>
    public string Url { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long Size { get; set; }
}

public class Acknowledgement
{
    public int UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public DateTime AcknowledgedAt { get; set; }
}

public class PostComment
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public string? AuthorAlias { get; set; }
    public string Text { get; set; } = string.Empty;
    public List<string> Mentions { get; set; } = new();
    public List<PostAttachment> Attachments { get; set; } = new();
    public List<Acknowledgement> Acknowledgements { get; set; } = new();
    public DateTime CreatedAt { get; set; }
}

public class Post : IEntity<int>
{
    [BsonId]
    public int Id { get; set; }

    public int UserId { get; set; }
    public string AuthorName { get; set; } = string.Empty;

    /// <summary>
    /// The alias the author chose to post under (see Users.Alias), used to @mention them.
    /// </summary>
    public string? AuthorAlias { get; set; }

    public string Text { get; set; } = string.Empty;
    public PostType PostType { get; set; } = PostType.General;

    /// <summary>
    /// Aliases of other users @mentioned in this post's text.
    /// </summary>
    public List<string> Mentions { get; set; } = new();

    public List<PostAttachment> Attachments { get; set; } = new();

    /// <summary>
    /// The property the post was made in (the property selected in the app). Only people with access to this
    /// property can see the post. Posts from before this field existed have 0 and are shown to nobody.
    /// </summary>
    public int PropertyId { get; set; }

    /// <summary>
    /// If set, the post is only for the members of this Group (a group of the same property, which the author
    /// belongs to). If null, everyone with access to the property sees it.
    /// </summary>
    public int? TargetGroupId { get; set; }

    /// <summary>
    /// Legacy: the property IDs the author had access to when posting (the old, too-broad visibility rule).
    /// No longer written or used; kept so old documents still read and the fix script can use it.
    /// </summary>
    public List<int> PosterPropertyIds { get; set; } = new();

    public List<Acknowledgement> Acknowledgements { get; set; } = new();
    public List<PostComment> Comments { get; set; } = new();

    // Audit fields
    public DateTime CreatedAt { get; set; }
    public int CreatedBy { get; set; }

    public Post()
    {
    }

    public Post(int userId, string authorName, string text)
    {
        UserId = userId;
        AuthorName = authorName;
        Text = text;
    }
}
