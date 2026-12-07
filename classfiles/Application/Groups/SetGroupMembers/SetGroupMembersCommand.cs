using System.Text.Json.Serialization;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Posts;

namespace PropertyMaster.Application.Groups.SetGroupMembers;

/// <summary>Replaces a group's members. Every member must have access to the group's property.</summary>
public class SetGroupMembersCommand : IRequest<bool>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    [JsonIgnore]
    public int? PropertyId { get; set; }

    public int GroupId { get; init; }
    public List<int> UserIds { get; init; } = new();
}

public class SetGroupMembersCommandHandler : IRequestHandler<SetGroupMembersCommand, bool>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public SetGroupMembersCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<bool> Handle(SetGroupMembersCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var group = await _unitOfWork.Groups!.GetByIdAsync(request.GroupId);

        if (group is null || group.PropertyId != viewer.PropertyId)
        {
            return false;
        }

        var propertyMemberIds = (await TeamFeedAccess.PropertyMembersAsync(_unitOfWork, viewer.PropertyId)).Select(m => m.Id).ToHashSet();
        var userIds = request.UserIds.Distinct().ToList();
        if (userIds.Any(id => !propertyMemberIds.Contains(id)))
        {
            throw new InputValidationException(("UserIds", "Only people with access to this property can be added to its groups."));
        }

        group.MemberUserIds = userIds;
        await _unitOfWork.Groups!.Update(group, cancellationToken);

        return true;
    }
}
