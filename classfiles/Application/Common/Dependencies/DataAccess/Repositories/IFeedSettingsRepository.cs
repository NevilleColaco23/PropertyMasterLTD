using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Domain.SystemSettings;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IFeedSettingsRepository : IRepository<FeedSettings, int>
    {
        Task<FeedSettings?> GetByUserIdAsync(int userId);
        Task<FeedSettings> UpsertAsync(int userId, int maxPostsToShow);
    }
}
