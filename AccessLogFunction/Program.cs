using AccessLogFunction;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using PropertyMaster.Infrastructure.ActivityLogging;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults()
    .ConfigureServices((context, services) =>
    {
        services.AddSingleton<IMongoClient>(_ =>
        {
            var mongoUri = context.Configuration["MONGODB_URI"];
            if (string.IsNullOrEmpty(mongoUri))
                throw new InvalidOperationException("MONGODB_URI must be set in local.settings.json or the app settings.");
            return new MongoClient(mongoUri);
        });

        // The same setting the API uses (AppSettings:MongoDbDatabaseName, default ListingDB), so both write to the
        // same database whatever database the connection string's path names.
        services.AddSingleton<IMongoDatabase>(sp =>
        {
            var dbName = context.Configuration["AppSettings:MongoDbDatabaseName"];
            return sp.GetRequiredService<IMongoClient>().GetDatabase(string.IsNullOrWhiteSpace(dbName) ? "ListingDB" : dbName);
        });

        // Ids from the same UserActivityLogs counter the API uses
        services.AddSingleton<ICounterService, CounterService>();
        services.AddSingleton<IActivityLogBatchStore, ActivityLogBatchStoreMongo>();
        services.AddSingleton<ActivityLogBatchProcessor>();
        services.AddHostedService<MessageIdIndexCheck>();

        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();
    })
    .Build();

host.Run();
