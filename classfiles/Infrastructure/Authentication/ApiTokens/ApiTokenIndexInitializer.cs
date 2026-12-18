using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using PropertyMaster.Application;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

/// <summary>Creates the ApiTokens indexes at start-up, without holding the start-up up.</summary>
[ExcludeFromCodeCoverage]
public class ApiTokenIndexInitializer : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ApiTokenIndexInitializer> _logger;

    public ApiTokenIndexInitializer(IServiceScopeFactory scopes, ILogger<ApiTokenIndexInitializer> logger)
        => (_scopes, _logger) = (scopes, logger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var tokens = scope.ServiceProvider.GetRequiredService<IMongoDatabase>()
                .GetCollection<ApiToken>(MongoCollections.ApiTokensCollection);
            var keys = Builders<ApiToken>.IndexKeys;

            await tokens.Indexes.CreateManyAsync(new[]
            {
                new CreateIndexModel<ApiToken>(keys.Ascending(t => t.TokenId),
                    new CreateIndexOptions { Name = "ux_tokenId", Unique = true }),
                // MongoDB removes the record once the token has expired anyway
                new CreateIndexModel<ApiToken>(keys.Ascending(t => t.ExpiresAt),
                    new CreateIndexOptions { Name = "expiresAt_ttl", ExpireAfter = TimeSpan.Zero }),
                new CreateIndexModel<ApiToken>(keys.Ascending(t => t.UserId),
                    new CreateIndexOptions { Name = "userId" }),
            }, stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Could not create the API token indexes.");
        }
    }
}
