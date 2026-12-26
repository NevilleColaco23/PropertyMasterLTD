using PropertyMaster.Infrastructure.Logging;
using PropertyMaster.Infrastructure.ErrorHandling;
using PropertyMaster.Infrastructure.CORS;
using PropertyMaster.Infrastructure;
using PropertyMaster.Application;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Swagger;
using PropertyMaster.Infrastructure.Versioning;
using MongoDB.Driver;
using MongoDB.Bson.Serialization.Conventions;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.API;
using System.Net.Mail;
using System.Net;
 
namespace PropertyMaster.Infrastructure;

[ExcludeFromCodeCoverage]
public class Startup
{
    protected IConfiguration Configuration { get; }
    protected IWebHostEnvironment Environment { get; }

    public Startup(IConfiguration configuration, IWebHostEnvironment environment)
    {
        Configuration = configuration;
        Environment = environment;
        Config.Init(configuration);     // Initialize our Configuration wrapper class
    }

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton(x => new AppEnvironment.AppEnvironment
        {
            EnvironmentName = Environment.EnvironmentName,
            ApplicationName = Environment.ApplicationName,
            ContentRootPath = Environment.ContentRootPath,
            ContentRootFileProvider = Environment.ContentRootFileProvider,

            IsWebHost = false,
            WebRootPath = Environment.WebRootPath,
            WebRootFileProvider = Environment.WebRootFileProvider
        });

        services.AddMyApi();
        services.AddMyApiAuthDeps();
        services.AddMyLoginRequiredByDefault();
        services.AddMyErrorHandling();
        services.AddMySwagger(Configuration);
        services.AddMyVersioning();
        services.AddMyCorsConfiguration(Configuration);

        services.AddHealthChecks();

        // Register the convention to ignore extra elements
        var conventionPack = new ConventionPack { new IgnoreExtraElementsConvention(true) };
        ConventionRegistry.Register("IgnoreExtraElements", conventionPack, type => true);

        // Register MongoDB clients
        services.AddSingleton<IMongoClient>(sp =>
        {
            var settings = MongoClientSettings.FromConnectionString(Config.MongoDbConnectionString);
            return new MongoClient(settings);
        });

        // Register MongoDB database
        services.AddScoped(sp =>
        {
            var client = sp.GetRequiredService<IMongoClient>();
            var dbName = Configuration["AppSettings:MongoDbDatabaseName"] ?? "ListingDB";
            return client.GetDatabase(dbName);
        });

        // Register Email Queue Service for sending emails via Resend
        services.AddScoped<IEmailQueueService, EmailQueueService>();
        // Emails are sent from inside the API (no Service Bus / EmailWorker): outbox row in MongoDB
        // -> signal -> EmailOutboxProcessor -> Resend REST API, with retries.
        services.AddSingleton<IEmailOutboxSignal, EmailOutboxSignal>();
        services.AddHttpClient<PropertyMaster.WebApi.Email.IOutboxEmailSender, PropertyMaster.WebApi.Email.ResendHttpEmailSender>();
        services.AddHostedService<PropertyMaster.WebApi.Email.EmailOutboxProcessor>();
        // "Forgot password" requests, handled after the API has answered
        services.AddSingleton<PropertyMaster.WebApi.Email.PasswordResetRequests>();
        services.AddSingleton<PropertyMaster.WebApi.Email.IPasswordResetRequests>(sp => sp.GetRequiredService<PropertyMaster.WebApi.Email.PasswordResetRequests>());
        services.AddHostedService(sp => sp.GetRequiredService<PropertyMaster.WebApi.Email.PasswordResetRequests>());
        // Per-IP limit on the anonymous endpoints that send email (sign-up, resend activation)
        PropertyMaster.WebApi.API.AccountEmailRateLimit.AddMyAccountEmailRateLimit(services);
        // Per-IP limit on the sign-in endpoints
        PropertyMaster.WebApi.API.LoginRateLimit.AddMyLoginRateLimit(services, Configuration);
        // Per-user limit on running Query Builder queries
        PropertyMaster.WebApi.API.DataQueryRateLimit.AddMyDataQueryRateLimit(services, Configuration);

        // Register Demo Property Services for new user onboarding
        services.AddScoped<DemoPropertySeeder>();
        services.AddScoped<IDemoPropertyService, DemoPropertyService>();
        // Guest demo: lets [DemoGuestChangesDemoPropertyOnly] find which property a booking / block / guest belongs to
        services.AddScoped<PropertyMaster.WebApi.API.V1.IDemoWriteTargets, PropertyMaster.WebApi.API.V1.MongoDemoWriteTargets>();
        // Which properties a user may read (the bookings report and export): from the database, never from the client
        services.AddScoped<PropertyMaster.WebApi.API.V1.IUserPropertyScope, PropertyMaster.WebApi.API.V1.MongoUserPropertyScope>();
        // Who may use an admin page's API (Menu Access Mapping, Property Master): system admins or the page's menu permission
        services.AddScoped<PropertyMaster.WebApi.API.V1.IPageAccessGuard, PropertyMaster.WebApi.API.V1.PageAccessGuard>();

        // AI assistant: who is calling and which properties they may use (from the token), then the provider, agent, tools and feature filter
        services.AddScoped<PropertyMaster.Application.Assistant.IAssistantCallerContext, PropertyMaster.WebApi.API.V1.HttpAssistantCallerContext>();
        PropertyMaster.Infrastructure.Assistant.AssistantStartup.AddMyAssistant(services, Configuration);

        // Database backup on the Admin Settings page (docs/database-backup.md)
        services.AddSingleton(new PropertyMaster.Application.DatabaseBackups.BackupSettings(
            Configuration["Backup:PublicKey"], Configuration["Backup:GoogleClientId"]));

        services.AddMyInfrastructureDependencies(Configuration, Environment);
        services.AddMyApplicationDependencies();

        // Azure Service Bus configuration and publisher (the only place they are registered). With no
        // ServiceBus:ConnectionString the publisher is off and ActivityLogWriter writes straight to MongoDB.
        services.Configure<Messaging.Shared.ServiceBusOptions>(Configuration.GetSection("ServiceBus"));
        services.AddSingleton<Messaging.Shared.IServiceBusPublisher, PropertyMaster.WebApi.Messaging_Queue.ServiceBusPublisher>();
    }

    public void Configure(IApplicationBuilder app)
    {
        app.UseMySecurityHeaders(Environment); // first, so every answer gets them
        app.UseDefaultFiles(); // this enables serving index.html by default
        // Enable serving static files from wwwroot
        app.UseStaticFiles();

        // TEMPORARY: Disable Serilog request logging in Production (missing DiagnosticContext)
        if (Environment.IsDevelopment())
        {
            app.UseMyRequestLogging();
        }

        // Only use HTTPS redirection in Development - the hosting proxy terminates HTTPS.
        // History: Railway used to be the host; it is no longer used. Azure App Service now does this.
        if (Environment.IsDevelopment())
        {
            app.UseHttpsRedirection();
        }

        app.UseRouting();
        app.UseMyCorsConfiguration();
        app.UseMySwagger(Configuration);
        app.UseMyInfrastructure(Configuration, Environment);
        app.UseRateLimiter(); // after UseRouting, before the endpoints: applies [EnableRateLimiting] policies
        app.UseMyApi();
        // /health is already mapped in UseMyApi(); mapping it twice makes the request ambiguous (HTTP 500).

    }
}
