using MongoDB.Bson;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface ISystemMessagesRepository : IRepository<PropertyMaster.Domain.System_Related.System_Messages.SystemMessages, ObjectId>
    {
    }
}
