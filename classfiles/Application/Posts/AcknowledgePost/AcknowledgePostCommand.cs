using System.Text.Json.Serialization;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Domain.Posts;

namespace PropertyMaster.Application.Posts.AcknowledgePost;

public class AcknowledgePostCommand : IRequest<Unit>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    [JsonIgnore]
    public int? PropertyId { get; set; }

    public int PostId { get; init; }
}

public class AcknowledgePostCommandHandler : IRequestHandler<AcknowledgePostCommand, Unit>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public AcknowledgePostCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<Unit> Handle(AcknowledgePostCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var post = await TeamFeedAccess.RequireVisiblePostAsync(_unitOfWork, viewer, request.PostId);

        if (!post.Acknowledgements.Any(a => a.UserId == viewer.UserId))
        {
            post.Acknowledgements.Add(new Acknowledgement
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
