using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IUsersRepository : IRepository<Domain.Users.Users, int>
    {
    }
}