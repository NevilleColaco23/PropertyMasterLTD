using Messaging.Shared;
using PropertyMaster.Infrastructure;
using PropertyMaster.Infrastructure.Logging;
using PropertyMaster.WebApi.Messaging_Queue;
using System.Reflection;
using Microsoft.AspNetCore.DataProtection;

namespace PropertyMaster.Infrastructure;

[ExcludeFromCodeCoverage]
public static class Program
{
    public static void Main(string[] args)
    {
        try
        {
            var builder = WebApplication.CreateBuilder(args);

            // Bind to the port given in the PORT environment variable (default 5000).
            // History: this was added for Railway, which hosted the API before. Railway is no longer used;
            // the API now runs on Azure App Service (see /terraform), which also supplies PORT.
            var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.ListenAnyIP(int.Parse(port));
            });

            builder.Services.Configure<ServiceBusOptions>(builder.Configuration.GetSection("ServiceBus"));
            builder.Services.AddSingleton<IServiceBusPublisher, ServiceBusPublisher>();
            builder.Services.AddControllers();

            // Persist DataProtection keys so Identity tokens survive app restarts/deployments
            var keysFolder = Path.Combine(
                Environment.GetEnvironmentVariable("HOME") ?? AppContext.BaseDirectory,
                "data-protection-keys");
            builder.Services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(keysFolder))
                .SetApplicationName("PropertyMaster");

            builder.Host
                .AddMySerilogLogging() // Notice: Logging overrides.
                .ConfigureAppConfiguration((context, config) =>
                {
                    // ConfigureWebHostDefaults only adds secrets if environment is Develop.
                    // This ensures they're always added, for local testing of Production setting.
                    config.AddUserSecrets(Assembly.GetEntryAssembly(), optional: true);

                    // Notice: Infrastructure hook.
                    config.AddMyInfrastructureConfiguration(context);
                });

            var startup = new Startup(builder.Configuration, builder.Environment);

            startup.ConfigureServices(builder.Services);

            var app = builder.Build();

            app.MapGet("/", () => "API running!");

            startup.Configure(app);

            app.Run();
        }
        catch (Exception ex)
        {
            // Logging may not be set up yet, so write the startup failure (with inner exceptions and stack) to stderr
            Console.Error.WriteLine($"Fatal error during startup: {ex}");
            throw;
        }
    }
}
