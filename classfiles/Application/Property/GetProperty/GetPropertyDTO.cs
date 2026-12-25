namespace PropertyMaster.Application.Property.GetProperty;

public class GetPropertyDto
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
}

public class RoomDto
{
    public int Id { get; set; }
    public string CompanyLogoURL { get; set; }
    public string RoomCode { get; set; }
    public string RoomName { get; set; }
    public bool Active { get; set; }
}
