using System.Text.Json.Serialization;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Domain.Posts;

namespace PropertyMaster.Application.Posts.AcknowledgeComment;

public class AcknowledgeCommentCommand : IRequest<Unit>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    [JsonIgnore]
    public int? PropertyId { get; set; }

    public int PostId { get; init; }
    public int CommentId { get; init; }
}

public class AcknowledgeCommentCommandHandler : IRequestHandler<AcknowledgeCommentCommand, Unit>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public AcknowledgeCommentCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<Unit> Handle(AcknowledgeCommentCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var post = await TeamFeedAccess.RequireVisiblePostAsync(_unitOfWork, viewer, request.PostId);

        var comment = post.Comments.FirstOrDefault(c => c.Id == request.CommentId)
            ?? throw new EntityNotFoundException(nameof(PostComment), request.CommentId);

        if (!comment.Acknowledgements.Any(a => a.UserId == viewer.UserId))
        {
            comment.Acknowledgements.Add(new Acknowledgement
            {
                UserId = viewer.UserId,
                UserName = viewer.UserName,
                AcknowledgedAt = DateTime.UtcNow
            });

            await _unitOfWork.Posts!.Update(post, cancellationToken);
        }

        return Unit.Value;
    }
}
