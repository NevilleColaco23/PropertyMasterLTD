using MyWarehouse.Application.Common.Dependencies.DataAccess;
using MyWarehouse.Application.Dependencies.Services;

namespace MyWarehouse.Application.Posts.GetFeedPeople;

/// <summary>
/// The people of the selected property: who can be @mentioned in its Team Feed and added to its groups.
/// Uses the same rule the server checks mentions and group members with.
/// </summary>
public class GetFeedPeopleQuery : IRequest<List<FeedMember>>
{
    public int? PropertyId { get; init; }
}

public class GetFeedPeopleQueryHandler : IRequestHandler<GetFeedPeopleQuery, List<FeedMember>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public GetFeedPeopleQueryHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<List<FeedMember>> Handle(GetFeedPeopleQuery request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var people = await TeamFeedAccess.PropertyMembersAsync(_unitOfWork, viewer.PropertyId);
        return people.OrderBy(p => p.UserName, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
