using PropertyMaster.Application.DataQueries;
using PropertyMaster.Infrastructure;
using PropertyMaster.Infrastructure.CORS.Settings;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.CORS;

[ExcludeFromCodeCoverage]
internal static class CorsStartup
{
    public static void AddMyCorsConfiguration(this IServiceCollection services, IConfiguration configuration)
    {
        var corsSettings = configuration.GetMyOptions<CorsSettings>();

        if (corsSettings == null || corsSettings.AllowedOrigins == null || corsSettings.AllowedOrigins.Length == 0)
        {
            Console.Error.WriteLine("WARNING: CorsSettings is missing or empty - using the fallback CORS configuration.");
            Console.Error.WriteLine("Check that appsettings.json has a 'CorsSettings' section or environment variables are set.");

            // FALLBACK: localhost only
            var fallbackOrigins = new[]
            {
                "http://localhost:4200",
                "https://localhost:4200"
            };

            Console.Error.WriteLine("Using fallback origins:");
            foreach (var origin in fallbackOrigins)
            {
                Console.Error.WriteLine($"   - {origin}");
            }

            services.AddSingleton(new CorsOriginValidator(fallbackOrigins, null));
            services.AddCors(options =>
            {
                options.AddDefaultPolicy(builder =>
                {
                    builder
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    .AllowCredentials()
                    .WithExposedHeaders(DataQueryExport.LimitedHeader)
                    .WithOrigins(fallbackOrigins);
                });
            });

            return;
        }

        var validator = new CorsOriginValidator(corsSettings.AllowedOrigins, corsSettings.StaticWebAppPreviewPrefix);
        services.AddSingleton(validator); // the auth endpoints check Origin with the same rules

        services.AddCors(options =>
        {
            options.AddDefaultPolicy(builder =>
            {
                builder
                .AllowAnyMethod()
                .AllowAnyHeader()
                .AllowCredentials()
                .WithExposedHeaders(DataQueryExport.LimitedHeader)   // the page is on another host and could not read it otherwise
                .SetIsOriginAllowed(validator.IsAllowed);
            });
        });

    }

    public static void UseMyCorsConfiguration(this IApplicationBuilder app)
    {
        app.UseCors();
    }
}
