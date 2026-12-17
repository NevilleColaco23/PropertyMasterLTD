using MongoDB.Driver;
using PropertyMaster.Application;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication.RefreshTokens;

[ExcludeFromCodeCoverage]
public class MongoRefreshTokenStore : IRefreshTokenStore
{
    private readonly IMongoCollection<RefreshToken> _tokens;

    public MongoRefreshTokenStore(IMongoDatabase database)
        => _tokens = database.GetCollection<RefreshToken>(MongoCollections.RefreshTokensCollection);

    private static FilterDefinitionBuilder<RefreshToken> Filter => Builders<RefreshToken>.Filter;

    public Task InsertAsync(RefreshToken token) => _tokens.InsertOneAsync(token);

    public async Task<RefreshToken?> FindByHashAsync(string tokenHash)
        => await _tokens.Find(Filter.Eq(t => t.TokenHash, tokenHash)).FirstOrDefaultAsync();

    public async Task<bool> TryRevokeAsync(string tokenHash, DateTime revokedAt, string? replacedByHash)
    {
        var result = await _tokens.UpdateOneAsync(
            Filter.Eq(t => t.TokenHash, tokenHash) & Filter.Eq(t => t.RevokedAt, null),
            Builders<RefreshToken>.Update.Set(t => t.RevokedAt, revokedAt).Set(t => t.ReplacedByHash, replacedByHash));
        return result.ModifiedCount == 1;
    }

    public Task RevokeFamilyAsync(string familyId, DateTime revokedAt)
        => RevokeWhereAsync(Filter.Eq(t => t.FamilyId, familyId), revokedAt);

    public Task RevokeAllForUserAsync(string userId, DateTime revokedAt)
        => RevokeWhereAsync(Filter.Eq(t => t.UserId, userId), revokedAt);

    private Task RevokeWhereAsync(FilterDefinition<RefreshToken> which, DateTime revokedAt)
        => _tokens.UpdateManyAsync(which & Filter.Eq(t => t.RevokedAt, null),
            Builders<RefreshToken>.Update.Set(t => t.RevokedAt, revokedAt));
}
