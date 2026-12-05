using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Domain.Common.Audit;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IAuditLogRepository : IRepository<AuditLog, int>
    {
    }
}
