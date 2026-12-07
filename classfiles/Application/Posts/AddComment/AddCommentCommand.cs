using System.Text.Json.Serialization;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Notifications;
using PropertyMaster.Domain.Posts;

namespace PropertyMaster.Application.Posts.AddComment;

public class AddCommentCommand : IRequest<int>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    [JsonIgnore]
    public int? PropertyId { get; set; }

    public int PostId { get; init; }
    public string Text { get; init; } = null!;
}

public class AddCommentCommandValidator : AbstractValidator<AddCommentCommand>
{
    public const int TextMaxLength = 500;

    public AddCommentCommandValidator()
    {
        RuleFor(x => x.Text).NotEmpty().MaximumLength(TextMaxLength);
    }
}

public class AddCommentCommandHandler : IRequestHandler<AddCommentCommand, int>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly INotificationStore? _notifications;

    public AddCommentCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, INotificationStore? notifications = null)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _notifications = notifications;
    }

    public async Task<int> Handle(AddCommentCommand request, CancellationToken cancellationToken)
    {
        // Only people who can see the post can comment on it
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var post = await TeamFeedAccess.RequireVisiblePostAsync(_unitOfWork, viewer, request.PostId);

        var trimmedText = request.Text.Trim();
        var audience = await TeamFeedAccess.AudienceAsync(_unitOfWork, post.PropertyId, post.TargetGroupId);

        var comment = new PostComment
        {
            Id = post.Comments.Count > 0 ? post.Comments.Max(c => c.Id) + 1 : 1,
            UserId = viewer.UserId,
            AuthorName = viewer.UserName,
            AuthorAlias = viewer.Alias,
            Text = trimmedText,
            Mentions = TeamFeedAccess.ResolveMentions(trimmedText, audience),
            CreatedAt = DateTime.UtcNow
        };

        post.Comments.Add(comment);
        await _unitOfWork.Posts!.Update(post, cancellationToken);

        // Tell the people mentioned (never the commenter); the store never throws, so the comment stands either way
        if (_notifications != null)
        {
            var recipients = TeamFeedAccess.MentionedUserIds(comment.Mentions, audience, viewer.UserId);
            if (recipients.Count > 0)
                await _notifications.AddMentionsAsync(recipients, post.PropertyId, post.Id, comment.Id,
                    viewer.UserId, viewer.UserName, trimmedText, cancellationToken);
        }

        return comment.Id;
    }
}
