using PropertyMaster.Application.Common.Mapping;

namespace PropertyMaster.Application.Property.GetProperty;

public class GetPropertyDto : IMapFrom<Domain.Property.Property, GetPropertyDto>
{
    public int Id { get; init; }
    public string Name { get; init; }
    public bool Active { get; init; }
    public List<RoomDto> Rooms { get; init; }
    public string CompanyLogoURL { get; init; }
    public string PropertyCode { get; init; }
    public DateTime CreatedAt { get; init; }
    public int CreatedBy { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public int? UpdatedBy { get; init; }
    public bool IsDeleted { get; init; }
    public DateTime? DeletedAt { get; init; }
    public int? DeletedBy { get; init; }

    public GetPropertyDto() { }

    public static GetPropertyDto FromEntity(Domain.Property.Property entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Active = entity.Active,
        CompanyLogoURL = entity.CompanyLogoURL,
        PropertyCode = entity.PropertyCode,
        CreatedAt = entity.CreatedAt,
        CreatedBy = entity.CreatedBy,
        UpdatedAt = entity.UpdatedAt,
        UpdatedBy = entity.UpdatedBy,
        IsDeleted = entity.IsDeleted,
        DeletedAt = entity.DeletedAt,
        DeletedBy = entity.DeletedBy
        // Rooms live in the Room collection; the property queries fill them with a $lookup (PropertyRoomsLookup)
    };
}

public class RoomDto
{
    public int Id { get; set; }
    public string CompanyLogoURL { get; set; }
    public string RoomCode { get; set; }
    public string RoomName { get; set; }
    public bool Active { get; set; }
}
