using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IPropertyRepository : IRepository<Domain.Property.Property, int>
    {
    }
}