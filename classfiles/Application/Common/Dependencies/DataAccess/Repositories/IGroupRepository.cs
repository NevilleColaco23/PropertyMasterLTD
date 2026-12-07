using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Domain.Groups;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IGroupRepository : IRepository<Group, int>
    {
        Task<List<Group>> GetAllAsync();

        /// <summary>The groups of one property, by name.</summary>
        Task<List<Group>> GetByPropertyAsync(int propertyId);
    }
}
