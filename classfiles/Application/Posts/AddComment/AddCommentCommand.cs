using System.Text.Json.Serialization;
using MyWarehouse.Application.Common.Dependencies.DataAccess;
using MyWarehouse.Application.Dependencies.Services;
using MyWarehouse.Domain.Posts;

namespace MyWarehouse.Application.Posts.AddComment;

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

    public AddCommentCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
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

        return comment.Id;
    }
}
