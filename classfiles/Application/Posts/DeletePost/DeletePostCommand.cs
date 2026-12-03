using MyWarehouse.Application.Common.Dependencies.DataAccess;
using MyWarehouse.Application.Common.Exceptions;
using MyWarehouse.Application.Dependencies.Services;

namespace MyWarehouse.Application.Posts.DeletePost;

public class DeletePostCommand : IRequest<Unit>
{
    public int Id { get; init; }
}

public class DeletePostCommandHandler : IRequestHandler<DeletePostCommand, Unit>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPostFileStore _files;

    public DeletePostCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IPostFileStore files)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _files = files;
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

        return Unit.Value;
    }
}
