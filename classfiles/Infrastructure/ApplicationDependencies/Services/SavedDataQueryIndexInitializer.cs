using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Application.DataQueries;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.Services;

/// <summary>
/// Creates the index that keeps the names of a user's saved queries unique, without holding the start-up up. Without it
/// everything still works: the names are also compared when saving.
/// </summary>
public class SavedDataQueryIndexInitializer : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SavedDataQueryIndexInitializer> _logger;

    public SavedDataQueryIndexInitializer(IServiceScopeFactory scopes, ILogger<SavedDataQueryIndexInitializer> logger)
        => (_scopes, _logger) = (scopes, logger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IMongoDatabase>()
                .GetCollection<SavedDataQuery>(MongoCollections.SavedDataQueriesCollection)
                .Indexes.CreateOneAsync(MongoSavedDataQueryStore.UniqueName, cancellationToken: stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // Not the error itself: when two names are the same, its text quotes them
            _logger.LogError("Could not create the index of the saved queries ({Code}). Saving still works.", MongoSavedDataQueryStore.CodeOf(ex));
        }
    }
}
