using System.Text.Json.Serialization;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Posts;
using PropertyMaster.Domain.Groups;

namespace PropertyMaster.Application.Groups.CreateGroup;

/// <summary>Creates a group in the selected property. The same team in another property is created there separately.</summary>
public class CreateGroupCommand : IRequest<int>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    [JsonIgnore]
    public int? PropertyId { get; set; }

    public string Name { get; init; } = null!;
    public string Description { get; init; } = string.Empty;
}

public class CreateGroupCommandValidator : AbstractValidator<CreateGroupCommand>
{
    public CreateGroupCommandValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(250);
    }
}

public class CreateGroupCommandHandler : IRequestHandler<CreateGroupCommand, int>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public CreateGroupCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<int> Handle(CreateGroupCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);

        var group = new Group(request.Name.Trim(), (request.Description ?? string.Empty).Trim())
        {
            PropertyId = viewer.PropertyId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = viewer.UserId
        };

        var added = await _unitOfWork.Groups!.Add(group, cancellationToken);

        return added.Id;
    }
}
