using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Dependencies.Services;

namespace PropertyMaster.Application.Posts.DeletePost;

public class DeletePostCommand : IRequest<Unit>
{
    public int Id { get; init; }
}

public class DeletePostCommandHandler : IRequestHandler<DeletePostCommand, Unit>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPostFileStore _files;
    private readonly PropertyMaster.Application.Notifications.INotificationStore? _notifications;

    public DeletePostCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IPostFileStore files,
        PropertyMaster.Application.Notifications.INotificationStore? notifications = null)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _files = files;
        _notifications = notifications;
    }

    public async Task<Unit> Handle(DeletePostCommand request, CancellationToken cancellationToken)
    {
        var post = await _unitOfWork.Posts!.GetByIdAsync(request.Id);

        // Only the author can delete; anyone else gets "not found", so the existence of other users' posts isn't revealed
        if (post == null || post.UserId != TeamFeedAccess.CurrentUserId(_currentUserService))
        {
            throw new EntityNotFoundException(nameof(Domain.Posts.Post), request.Id);
        }

        _unitOfWork.Posts!.Remove(post);
        await _files.DeleteForPostAsync(post.Id, cancellationToken);

        // Mentions in a deleted post (or its comments) would lead nowhere
        if (_notifications != null)
            await _notifications.DeleteForPostAsync(post.Id, cancellationToken);

        return Unit.Value;
    }
}
