namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

public interface IApiTokenStore
{
    Task InsertAsync(ApiToken token);
    Task<ApiToken?> FindByTokenIdAsync(string tokenId);
    Task<IReadOnlyList<ApiToken>> ListForUserAsync(string userId);

    /// <summary>How many of the user's tokens are neither revoked nor expired.</summary>
    Task<int> CountActiveAsync(string userId, DateTime now);

    /// <summary>Revokes the user's own token, only if it is not revoked yet. False when there is no such token to revoke.</summary>
    Task<bool> TryRevokeAsync(string userId, string id, DateTime revokedAt);
}
