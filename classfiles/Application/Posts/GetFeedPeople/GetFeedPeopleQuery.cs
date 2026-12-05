using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.StaffMaster;

namespace PropertyMaster.Application.Posts.GetFeedPeople;

/// <summary>
/// The people of the selected property: who can be @mentioned in its Team Feed and added to its groups.
/// Uses the same rule the server checks mentions and group members with. People linked to a staff record (Staff Master)
/// also carry their real name and position.
/// </summary>
public class GetFeedPeopleQuery : IRequest<List<FeedMember>>
{
    public int? PropertyId { get; init; }
}

public class GetFeedPeopleQueryHandler : IRequestHandler<GetFeedPeopleQuery, List<FeedMember>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IStaffDirectory? _staff;

    public GetFeedPeopleQueryHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IStaffDirectory? staff = null)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _staff = staff;
    }

    public async Task<List<FeedMember>> Handle(GetFeedPeopleQuery request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var people = await TeamFeedAccess.WithStaffAsync(await TeamFeedAccess.PropertyMembersAsync(_unitOfWork, viewer.PropertyId), _staff, cancellationToken);
        return people.OrderBy(p => p.FullName ?? p.UserName, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
