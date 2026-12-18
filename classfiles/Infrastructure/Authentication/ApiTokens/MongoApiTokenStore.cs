using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

[ExcludeFromCodeCoverage]
public class MongoApiTokenStore : IApiTokenStore
{
    private readonly IMongoCollection<ApiToken> _tokens;

    public MongoApiTokenStore(IMongoDatabase database)
        => _tokens = database.GetCollection<ApiToken>(MongoCollections.ApiTokensCollection);

    private static FilterDefinitionBuilder<ApiToken> Filter => Builders<ApiToken>.Filter;

    public Task InsertAsync(ApiToken token) => _tokens.InsertOneAsync(token);

    public async Task<ApiToken?> FindByTokenIdAsync(string tokenId)
        => await _tokens.Find(Filter.Eq(t => t.TokenId, tokenId)).FirstOrDefaultAsync();

    public async Task<IReadOnlyList<ApiToken>> ListForUserAsync(string userId)
        => await _tokens.Find(Filter.Eq(t => t.UserId, userId)).SortByDescending(t => t.CreatedAt).ToListAsync();

    public async Task<int> CountActiveAsync(string userId, DateTime now)
        => (int)await _tokens.CountDocumentsAsync(
            Filter.Eq(t => t.UserId, userId) & Filter.Eq(t => t.RevokedAt, null) & Filter.Gt(t => t.ExpiresAt, now));

    public async Task<bool> TryRevokeAsync(string userId, string id, DateTime revokedAt)
    {
        if (!ObjectId.TryParse(id, out var objectId)) return false;
        var result = await _tokens.UpdateOneAsync(
            Filter.Eq(t => t.Id, objectId) & Filter.Eq(t => t.UserId, userId) & Filter.Eq(t => t.RevokedAt, null),
            Builders<ApiToken>.Update.Set(t => t.RevokedAt, revokedAt));
        return result.ModifiedCount == 1;
    }
}
