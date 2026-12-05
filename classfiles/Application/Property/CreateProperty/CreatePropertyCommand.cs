using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Common.Audit;

namespace PropertyMaster.Application.Property.CreateProperty;

public class CreatePropertyCommand : IRequest<int>
{
    public CreatePropertyCommand(bool isActive)
    {
        IsActive = isActive;
    }

    public int Id { get; init; }
    public string Name { get; init; } = null!;
    public bool IsActive { get; init; }
    public string CompanyLogoURL { get; init; } = string.Empty;
    public List<RoomDto> Rooms { get; init; } = new();
}

public class RoomDto
{
    public int Id { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string RoomCode { get; set; } = string.Empty;
    public bool Active { get; set; }
    public string? CompanyLogoURL { get; set; } // Made nullable - rooms don't require logos
}

public class CreatePropertyCommandHandler : IRequestHandler<CreatePropertyCommand, int>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IAuditService _auditService;

    public CreatePropertyCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IAuditService auditService)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _auditService = auditService;
    }

    public async Task<int> Handle(CreatePropertyCommand request, CancellationToken cancellationToken)
    {
        var currentUserId = int.TryParse(_currentUserService.UserId, out var userId) ? userId : 0;

        // Validation: At least one room is required
        if (request.Rooms == null || !request.Rooms.Any())
        {
            throw new InvalidOperationException("At least one room must be added to the property.");
        }

        // Verify Rooms repository is available
        if (_unitOfWork.Rooms == null)
        {
            throw new InvalidOperationException("Rooms repository is not available in UnitOfWork.");
        }

        // Create the property first to get its ID; its rooms go to the Room collection
        var property = new Domain.Property.Property(
            name: request.Name.Trim(),
            isActive: request.IsActive
        )
        {
            CompanyLogoURL = request.CompanyLogoURL ?? string.Empty,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = currentUserId
        };

        await _unitOfWork.Properties.Add(property, cancellationToken);
        await _unitOfWork.SaveChanges();

        // Now save the rooms to the Room collection
        foreach (var roomDto in request.Rooms)
        {
            var room = new Domain.Property.Room(
                propertyId: property.Id,
                roomCode: roomDto.RoomCode,
                roomName: roomDto.RoomName,
                isActive: roomDto.Active,
                companyLogoURL: roomDto.CompanyLogoURL ?? string.Empty // Handle nullable
            )
            {
                CreatedAt = DateTime.UtcNow,
                CreatedBy = currentUserId
            };

            var addedRoom = await _unitOfWork.Rooms.Add(room, cancellationToken);

            if (addedRoom == null)
            {
                throw new InvalidOperationException($"Failed to add room '{roomDto.RoomName}' to collection.");
            }
        }

        await _unitOfWork.SaveChanges();

        // Log the create operation to audit trail
        await _auditService.LogCreate(
            "Properties",
            property.Id,
            property,
            currentUserId
        );

        return property.Id;
    }
}
