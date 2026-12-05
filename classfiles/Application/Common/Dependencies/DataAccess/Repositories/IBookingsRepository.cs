using MongoDB.Bson;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IBookingsRepository : IRepository<PropertyMaster.Domain.Bookings.Bookings, long>
    {
    }
}
