using Messaging.Shared;
using MyWarehouse.Infrastructure;
using MyWarehouse.Infrastructure.Logging;
using MyWarehouse.WebApi.Messaging_Queue;
using System.Reflection;
using Microsoft.AspNetCore.DataProtection;

namespace MyWarehouse.Infrastructure;

[ExcludeFromCodeCoverage]
public static class Program
{
    public static void Main(string[] args)
    {
        try
        {
            Console.WriteLine("=== PROGRAM.CS STARTING ===");
            Console.WriteLine($"ASPNETCORE_ENVIRONMENT: {Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")}");
            Console.WriteLine($"ASPNETCORE_URLS: {Environment.GetEnvironmentVariable("ASPNETCORE_URLS")}");

            Console.WriteLine("Starting application...");
            var builder = WebApplication.CreateBuilder(args);

            // Bind to the port given in the PORT environment variable (default 5000).
            // History: this was added for Railway, which hosted the API before. Railway is no longer used;
            // the API now runs on Azure App Service (see /terraform), which also supplies PORT.
            var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.ListenAnyIP(int.Parse(port));
            });
            Console.WriteLine($"✅ Configured to listen on port: {port}");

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

            Console.WriteLine("✅ WebApplication.CreateBuilder completed");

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

            Console.WriteLine("✅ Services configured");
            Console.WriteLine("✅ Host configured");

            var startup = new Startup(builder.Configuration, builder.Environment);
            Console.WriteLine("✅ Startup instance created");

            startup.ConfigureServices(builder.Services);
            Console.WriteLine("✅ Startup.ConfigureServices completed");

            var app = builder.Build();
            Console.WriteLine("✅ App built");

            app.MapGet("/", () => "API running!");

            startup.Configure(app);
            Console.WriteLine("✅ Startup.Configure completed");

            app.Lifetime.ApplicationStarted.Register(() =>
            {
                Console.WriteLine("Application started.");
            });

            Console.WriteLine("App built, now running...");
            Console.WriteLine("✅✅✅ APPLICATION FULLY STARTED ✅✅✅");
            Console.WriteLine("Calling app.Run() now...");

            app.Run();

            Console.WriteLine("⚠️ app.Run() returned - this shouldn't happen!");
        }
        catch (Exception ex)
        {
            Console.WriteLine("❌❌❌ FATAL ERROR IN PROGRAM.CS ❌❌❌");
            Console.WriteLine($"Exception Type: {ex.GetType().Name}");
            Console.WriteLine($"Message: {ex.Message}");
            Console.WriteLine($"StackTrace: {ex.StackTrace}");
            if (ex.InnerException != null)
            {
                Console.WriteLine($"Inner Exception: {ex.InnerException.Message}");
            }
            throw;
        }
    }
}
