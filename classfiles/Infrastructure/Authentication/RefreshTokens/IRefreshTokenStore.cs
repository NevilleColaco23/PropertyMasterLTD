namespace PropertyMaster.Infrastructure.Authentication.RefreshTokens;

public interface IRefreshTokenStore
{
    Task InsertAsync(RefreshToken token);
    Task<RefreshToken?> FindByHashAsync(string tokenHash);

    /// <summary>Revokes the token only if it is not revoked yet, in one step. False when someone else got there first.</summary>
    Task<bool> TryRevokeAsync(string tokenHash, DateTime revokedAt, string? replacedByHash);

    Task RevokeFamilyAsync(string familyId, DateTime revokedAt);
    Task RevokeAllForUserAsync(string userId, DateTime revokedAt);
}
