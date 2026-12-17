using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using PropertyMaster.Application;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication.RefreshTokens;

/// <summary>Creates the RefreshTokens indexes at start-up, without holding the start-up up.</summary>
[ExcludeFromCodeCoverage]
public class RefreshTokenIndexInitializer : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<RefreshTokenIndexInitializer> _logger;

    public RefreshTokenIndexInitializer(IServiceScopeFactory scopes, ILogger<RefreshTokenIndexInitializer> logger)
        => (_scopes, _logger) = (scopes, logger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var tokens = scope.ServiceProvider.GetRequiredService<IMongoDatabase>()
                .GetCollection<RefreshToken>(MongoCollections.RefreshTokensCollection);
            var keys = Builders<RefreshToken>.IndexKeys;

            await tokens.Indexes.CreateManyAsync(new[]
            {
                new CreateIndexModel<RefreshToken>(keys.Ascending(t => t.TokenHash),
                    new CreateIndexOptions { Name = "ux_tokenHash", Unique = true }),
                // MongoDB removes a token once expiresAt has passed
                new CreateIndexModel<RefreshToken>(keys.Ascending(t => t.ExpiresAt),
                    new CreateIndexOptions { Name = "expiresAt_ttl", ExpireAfter = TimeSpan.Zero }),
                new CreateIndexModel<RefreshToken>(keys.Ascending(t => t.FamilyId),
                    new CreateIndexOptions { Name = "familyId" }),
                new CreateIndexModel<RefreshToken>(keys.Ascending(t => t.UserId),
                    new CreateIndexOptions { Name = "userId" }),
            }, stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Could not create the refresh token indexes.");
        }
    }
}
