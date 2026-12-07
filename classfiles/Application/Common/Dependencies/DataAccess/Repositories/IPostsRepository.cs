using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Domain.Posts;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IPostsRepository : IRepository<Post, int>
    {
        /// <summary>
        /// The newest posts of a property that a user may see, newest first: posts for the whole property, the user's
        /// own posts, and posts for the given groups (the groups of that property the user is in).
        /// Filtering is done by the database, so the limit counts only posts the user can see.
        /// </summary>
        Task<List<Post>> GetFeedAsync(int propertyId, int userId, IReadOnlyCollection<int> groupIds, int limit);
    }
}
