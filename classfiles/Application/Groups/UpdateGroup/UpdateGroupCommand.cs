using System.Text.Json.Serialization;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Posts;

namespace PropertyMaster.Application.Groups.UpdateGroup;

public class UpdateGroupCommand : IRequest<bool>
{
    /// <summary>The property selected in the app (set by the controller from the X-Selected-Property header).</summary>
    [JsonIgnore]
    public int? PropertyId { get; set; }

    public int Id { get; init; }
    public string Name { get; init; } = null!;
    public string Description { get; init; } = string.Empty;
}

public class UpdateGroupCommandValidator : AbstractValidator<UpdateGroupCommand>
{
    public UpdateGroupCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(250);
    }
}

public class UpdateGroupCommandHandler : IRequestHandler<UpdateGroupCommand, bool>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public UpdateGroupCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<bool> Handle(UpdateGroupCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var group = await _unitOfWork.Groups!.GetByIdAsync(request.Id);

        // A group of another property is treated as not found
        if (group is null || group.PropertyId != viewer.PropertyId)
        {
            return false;
        }

        group.Name = request.Name.Trim();
        group.Description = (request.Description ?? string.Empty).Trim();

        await _unitOfWork.Groups!.Update(group, cancellationToken);

        return true;
    }
}
