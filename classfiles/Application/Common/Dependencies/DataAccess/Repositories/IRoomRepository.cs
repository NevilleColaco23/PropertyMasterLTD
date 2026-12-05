using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IRoomRepository : IRepository<Domain.Property.Room, int>
    {
        Task<List<Domain.Property.Room>> GetRoomsByPropertyIdAsync(int propertyId);
        Task DeleteRoomsByPropertyIdAsync(int propertyId);
    }
}
