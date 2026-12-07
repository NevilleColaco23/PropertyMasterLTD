using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Domain.Posts;
using PropertyMaster.Application.Services;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;

public class PostsRepositoryMongo : RepositoryBaseMongo<Post, int>, IPostsRepository
{
    public PostsRepositoryMongo(IMongoDatabase database, IMapper mapper, ICounterService counterService)
        : base(database, mapper, MongoCollections.PostsCollection, counterService)
    {
    }

    public async Task<List<Post>> GetFeedAsync(int propertyId, int userId, IReadOnlyCollection<int> groupIds, int limit)
    {
        var f = Builders<Post>.Filter;
        var audience = f.Or(
            f.Eq(p => p.TargetGroupId, null),   // whole property (also matches a missing field)
            f.Eq(p => p.UserId, userId),        // the user's own posts, whatever group they were for
            f.In(p => p.TargetGroupId, groupIds.Select(id => (int?)id)));

        return await Collection
            .Find(f.And(f.Eq(p => p.PropertyId, propertyId), audience))
            .SortByDescending(p => p.CreatedAt)
            .Limit(limit)
            .ToListAsync();
    }
}
