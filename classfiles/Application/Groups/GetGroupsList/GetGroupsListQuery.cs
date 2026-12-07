using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Posts;

namespace PropertyMaster.Application.Groups.GetGroupsList;

/// <summary>The groups of the selected property, with their members.</summary>
public class GetGroupsListQuery : IRequest<List<GroupDto>>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    public int? PropertyId { get; init; }
}

public class GroupMemberDto
{
    public int Id { get; init; }
    public string UserName { get; init; } = string.Empty;
}

public class GroupDto
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    /// <summary>The members who still have access to the property (others are hidden, and can't see the group's posts anyway).</summary>
    public List<GroupMemberDto> Members { get; init; } = new();

    /// <summary>True when the signed-in user is in the group (they can post to it).</summary>
    public bool IsMember { get; init; }
}

public class GetGroupsListQueryHandler : IRequestHandler<GetGroupsListQuery, List<GroupDto>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public GetGroupsListQueryHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<List<GroupDto>> Handle(GetGroupsListQuery request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);

        var groups = await _unitOfWork.Groups!.GetByPropertyAsync(viewer.PropertyId);
        var people = (await TeamFeedAccess.PropertyMembersAsync(_unitOfWork, viewer.PropertyId)).ToDictionary(m => m.Id);

        return groups.Select(g => new GroupDto
        {
            Id = g.Id,
            Name = g.Name,
            Description = g.Description,
            Members = g.MemberUserIds
                .Where(people.ContainsKey)
                .Select(id => new GroupMemberDto { Id = id, UserName = people[id].UserName })
                .OrderBy(m => m.UserName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            IsMember = g.MemberUserIds.Contains(viewer.UserId)
        }).ToList();
    }
}
