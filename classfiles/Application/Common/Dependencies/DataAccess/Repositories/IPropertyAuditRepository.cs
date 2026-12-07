using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IPropertyAuditRepository : IRepository<Domain.Property.PropertyAudit, int>
    {
    }
}
