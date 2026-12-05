using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Posts;

namespace PropertyMaster.Application.Groups.DeleteGroup;

public class DeleteGroupCommand : IRequest<bool>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    public int? PropertyId { get; init; }

    public int Id { get; init; }
}

public class DeleteGroupCommandHandler : IRequestHandler<DeleteGroupCommand, bool>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public DeleteGroupCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<bool> Handle(DeleteGroupCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var group = await _unitOfWork.Groups!.GetByIdAsync(request.Id);

        if (group is null || group.PropertyId != viewer.PropertyId)
        {
            return false;
        }

        // Posts made for this group stay visible to their authors only
        _unitOfWork.Groups!.Remove(group);

        return true;
    }
}
