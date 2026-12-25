using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Libmongocrypt;
using PropertyMaster.Application.Common.Mapping;
using PropertyMaster.Domain.Users;

namespace PropertyMaster.Application.Users.GetUsersByUserid
{
    public class GetUsersbyUserIdDto : IMapFrom<Domain.Users.Users, GetUsersbyUserIdDto>
    {
        public int Id { get; init; }

        public string UserName { get; protected set; }
        public string NormalizedUserName { get; protected set; }

        public string Email { get; init; }
        public string NormalizedEmail { get; init; }
        public bool EmailConfirmed { get; init; }
        public string PasswordHash { get; init; }
        public string SecurityStamp { get; init; }
        public string ConcurrencyStamp { get; init; }
        public int? PhoneNumber { get; init; }
        public bool PhoneNumberConfirmed { get; init; }
        public bool TwoFactorEnabled { get; init; }
        public string LockoutEnd { get; init; }
        public bool LockoutEnabled { get; init; }
        public int AccessFailedCount { get; init; }
        public int Version { get; init; }
        public DateTime CreatedOn { get; init; }
        public List<PropertyAccessList> PropertyAccessList { get; init; }
        public List<PropertyList> PropertyList { get; init; }


        public GetUsersbyUserIdDto() { } //Error1

        public static GetUsersbyUserIdDto FromEntity(Domain.Users.Users entity) => new()
        {
            Id = entity.Id,
            UserName = entity.UserName,
            NormalizedUserName = entity.NormalizedUserName,
            Email = entity.Email,
            NormalizedEmail = entity.NormalizedEmail,
            EmailConfirmed = entity.EmailConfirmed,
            PasswordHash = entity.PasswordHash,
            SecurityStamp = entity.SecurityStamp,
            ConcurrencyStamp = entity.ConcurrencyStamp,
            // Stored as text; throws when it is not a whole number that fits an int
            PhoneNumber = entity.PhoneNumber == null ? null : int.Parse(entity.PhoneNumber),
            PhoneNumberConfirmed = entity.PhoneNumberConfirmed,
            TwoFactorEnabled = entity.TwoFactorEnabled,
            LockoutEnd = entity.LockoutEnd,
            LockoutEnabled = entity.LockoutEnabled,
            AccessFailedCount = entity.AccessFailedCount,
            Version = entity.Version,
            CreatedOn = entity.CreatedOn,
            PropertyAccessList = entity.PropertyAccessList == null ? new() : new(entity.PropertyAccessList)
            // PropertyList is not on the entity and stays null
        };
    }

    public class PropertyList
    {
        public int Id { get; init; }
        public string Name { get; init; }
        public List<Rooms> Rooms { get; init; }
    }
    public class Rooms
    {
        public string RoomName { get; init; }
        public string RoomCode { get; init; }
        public string Id { get; init; }
        public bool Active { get; init; }
    }
}