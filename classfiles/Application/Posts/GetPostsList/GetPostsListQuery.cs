using PropertyMaster.Application.StaffMaster;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Domain.Posts;

namespace PropertyMaster.Application.Posts.GetPostsList;

public class GetPostsListQuery : IRequest<List<PostDto>>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    public int? PropertyId { get; init; }

    public int Limit { get; init; } = 100;
}

public class AttachmentDto
{
    /// <summary>Fetch with GET posts/{postId}/files/{fileId}.</summary>
    public string FileId { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long Size { get; init; }
}

public class AcknowledgementDto
{
    public int UserId { get; init; }
    public string UserName { get; init; } = string.Empty;
    public DateTime AcknowledgedAt { get; init; }
}

public class CommentDto
{
    public int Id { get; init; }
    public int UserId { get; init; }
    public string AuthorName { get; init; } = string.Empty;
    public string? AuthorAlias { get; init; }
    /// <summary>The author's real name and position from their linked staff record, if any.</summary>
    public string? AuthorFullName { get; init; }
    public string? AuthorPosition { get; init; }
    public string Text { get; init; } = string.Empty;
    public List<string> Mentions { get; init; } = new();
    public List<AcknowledgementDto> Acknowledgements { get; init; } = new();
    public DateTime CreatedAt { get; init; }
}

public class PostDto
{
    public int Id { get; init; }
    public int UserId { get; init; }
    public string AuthorName { get; init; } = string.Empty;
    public string? AuthorAlias { get; init; }
    /// <summary>The author's real name and position from their linked staff record, if any.</summary>
    public string? AuthorFullName { get; init; }
    public string? AuthorPosition { get; init; }
    public string Text { get; init; } = string.Empty;
    public PostType PostType { get; init; }
    public List<string> Mentions { get; init; } = new();
    public List<AttachmentDto> Attachments { get; init; } = new();

    /// <summary>Null when the post is for the whole property.</summary>
    public int? TargetGroupId { get; init; }
    public string? TargetGroupName { get; init; }

    /// <summary>True for the signed-in user's own posts (they may delete them).</summary>
    public bool IsMine { get; init; }

    public List<AcknowledgementDto> Acknowledgements { get; init; } = new();
    public List<CommentDto> Comments { get; init; } = new();
    public DateTime CreatedAt { get; init; }
}

public class GetPostsListQueryHandler : IRequestHandler<GetPostsListQuery, List<PostDto>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IStaffDirectory? _staff;

    public GetPostsListQueryHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IStaffDirectory? staff = null)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _staff = staff;
    }

    public async Task<List<PostDto>> Handle(GetPostsListQuery request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);

        var posts = await _unitOfWork.Posts!.GetFeedAsync(viewer.PropertyId, viewer.UserId, viewer.GroupIds, Math.Clamp(request.Limit, 1, 500));
        var groupNames = (await _unitOfWork.Groups!.GetByPropertyAsync(viewer.PropertyId)).ToDictionary(g => g.Id, g => g.Name);

        // The database already filters; this repeats the same rule so a repository change can never leak a post
        posts = posts.Where(viewer.CanSee).ToList();

        // Real names and positions of the authors who are linked to a staff record
        var staff = _staff == null
            ? new Dictionary<int, StaffProfile>()
            : await _staff.ForUsersAsync(posts.Select(p => p.UserId).Concat(posts.SelectMany(p => p.Comments).Select(c => c.UserId)), cancellationToken);
        string? NameOf(int userId) => staff.TryGetValue(userId, out var s) && !string.IsNullOrWhiteSpace(s.FullName) ? s.FullName : null;
        string? PositionOf(int userId) => staff.TryGetValue(userId, out var s) && !string.IsNullOrWhiteSpace(s.Position) ? s.Position : null;

        return posts.Select(p => new PostDto
        {
            Id = p.Id,
            UserId = p.UserId,
            AuthorName = p.AuthorName,
            AuthorAlias = p.AuthorAlias,
            AuthorFullName = NameOf(p.UserId),
            AuthorPosition = PositionOf(p.UserId),
            Text = p.Text,
            PostType = p.PostType,
            Mentions = p.Mentions,
            Attachments = p.Attachments
                .Where(a => !string.IsNullOrEmpty(a.FileId))
                .Select(a => new AttachmentDto { FileId = a.FileId, FileName = a.FileName, ContentType = a.ContentType, Size = a.Size })
                .ToList(),
            TargetGroupId = p.TargetGroupId,
            TargetGroupName = p.TargetGroupId is int gid ? groupNames.GetValueOrDefault(gid, "Deleted group") : null,
            IsMine = p.UserId == viewer.UserId,
            Acknowledgements = p.Acknowledgements.Select(a => new AcknowledgementDto { UserId = a.UserId, UserName = a.UserName, AcknowledgedAt = a.AcknowledgedAt }).ToList(),
            Comments = p.Comments.Select(c => new CommentDto
            {
                Id = c.Id,
                UserId = c.UserId,
                AuthorName = c.AuthorName,
                AuthorAlias = c.AuthorAlias,
                AuthorFullName = NameOf(c.UserId),
                AuthorPosition = PositionOf(c.UserId),
                Text = c.Text,
                Mentions = c.Mentions,
                Acknowledgements = c.Acknowledgements.Select(a => new AcknowledgementDto { UserId = a.UserId, UserName = a.UserName, AcknowledgedAt = a.AcknowledgedAt }).ToList(),
                CreatedAt = c.CreatedAt
            }).ToList(),
            CreatedAt = p.CreatedAt
        }).ToList();
    }
}
