using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Authentication.Settings;

namespace APIUnitProject.Tests.AuthTests
{
    internal sealed class InMemoryRefreshTokenStore : IRefreshTokenStore
    {
        public List<RefreshToken> Tokens { get; } = new();

        /// <summary>Runs just after a token is stored, to act as a request arriving at the same moment.</summary>
        public Func<Task>? AfterInsert { get; set; }

        public async Task InsertAsync(RefreshToken token)
        {
            Tokens.Add(token);
            if (AfterInsert is { } hook) { AfterInsert = null; await hook(); }
        }

        public Task<RefreshToken?> FindByHashAsync(string tokenHash)
            => Task.FromResult(Tokens.SingleOrDefault(t => t.TokenHash == tokenHash));

        public Task<bool> TryRevokeAsync(string tokenHash, DateTime revokedAt, string? replacedByHash)
        {
            var token = Tokens.SingleOrDefault(t => t.TokenHash == tokenHash && t.RevokedAt == null);
            if (token == null) return Task.FromResult(false);
            (token.RevokedAt, token.ReplacedByHash) = (revokedAt, replacedByHash);
            return Task.FromResult(true);
        }

        public Task RevokeFamilyAsync(string familyId, DateTime revokedAt) => Revoke(t => t.FamilyId == familyId, revokedAt);
        public Task RevokeAllForUserAsync(string userId, DateTime revokedAt) => Revoke(t => t.UserId == userId, revokedAt);

        private Task Revoke(Func<RefreshToken, bool> which, DateTime at)
        {
            foreach (var t in Tokens.Where(t => t.RevokedAt == null && which(t))) t.RevokedAt = at;
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Time { get; set; } = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Time;
        public void Advance(TimeSpan by) => Time += by;
    }

    internal sealed class RefreshTokenHarness
    {
        public InMemoryRefreshTokenStore Store { get; } = new();
        public FakeClock Clock { get; } = new();
        public Mock<IActivityLogWriter> ActivityLog { get; } = new();
        public RefreshTokenService Service { get; }

        public RefreshTokenHarness() => Service = new RefreshTokenService(Store, new TokenLifetimeSettings(),
            new UserActivityService(ActivityLog.Object), NullLogger<RefreshTokenService>.Instance, Clock);

        public static SignInData User(string id = "7", string stamp = "stamp-1") => new()
        {
            UserId = id,
            SecurityStamp = stamp,
            Username = "owner",
            Email = "owner@example.com",
            Token = new TokenModel("Bearer", "access", DateTime.UtcNow.AddMinutes(15))
        };

        public Task<IssuedRefreshToken> LogIn(string userId = "7") => Service.IssueAsync(User(userId), "1.2.3.4");

        public Task<RefreshedSession?> Rotate(string token, string stamp = "stamp-1")
            => Service.RotateAsync(token, "1.2.3.4", record => Task.FromResult<SignInData?>(User(record.UserId, stamp)));

        public RefreshToken Record(string token) => Store.Tokens.Single(t => t.TokenHash == RefreshTokenService.Hash(token));

        public void VerifySecurityEvents(Times times) => ActivityLog.Verify(w => w.WriteAsync(
            It.Is<UserActivityLog>(a => a.EntityType == "Security" && !a.IsSuccess), It.IsAny<CancellationToken>()), times);
    }
}
